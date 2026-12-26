using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Paramètres › Plugins, dans la fenêtre.</summary>
[Collection("ui")]
public class PluginsSettingsTests
{
    readonly WpfHost _host;
    public PluginsSettingsTests(WpfHost host) => _host = host;

    sealed class Shell(Func<string, bool> answer) : ISettingsShell
    {
        public List<string> Messages { get; } = new();
        public string? PickOpenFile(string title, string filter) => null;
        public string? PickSaveFile(string title, string filter, string defaultName) => null;
        public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false)
        {
            Messages.Add(title + "\n" + message);
            return Task.FromResult(answer(title));
        }
    }

    static async Task Press(PluginsSettingsViewModel vm) => await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)vm.Items.Single().ActionCommand!).ExecuteAsync(null);

    [Fact]
    public async Task ThePluginIsAuthorizedOnlyAfterAClearConfirmationThatShowsTheFingerprint()
    {
        using var dir = new TempConfigDir();
        PluginSamples.Copy(dir.Path, "Lampe");
        bool accept = false;
        var shell = new Shell(_ => accept);
        await _host.Run<Task>(async () =>
        {
            var vm = new PluginsSettingsViewModel(shell, new PluginLoadReport(), dir.Path);
            await vm.RefreshAsync();
            Assert.StartsWith("Non autorisé", vm.Items.Single().Detail);

            await Press(vm);                                                                   // refusé dans la boîte
            Assert.False(File.Exists(Path.Combine(dir.Path, PluginTrust.FileName)));
            var hash = PluginTrust.FolderHash(Path.Combine(dir.Path, "Lampe"));
            Assert.Contains(hash, shell.Messages.Single().Replace(" ", ""));
            Assert.Contains("avec tes droits", shell.Messages.Single());

            accept = true;
            await Press(vm);
            Assert.True(PluginTrust.Open(dir.Path).IsTrusted("Lampe", hash));
            Assert.StartsWith("Autorisé. Sera chargé", vm.Items.Single().Detail);
            Assert.Equal("Retirer l'accord", vm.Items.Single().ActionText);

            await Press(vm);
            Assert.False(PluginTrust.Open(dir.Path).IsTrusted("Lampe", hash));
        });
    }

    [Fact]
    public async Task AChangeDuringTheConfirmationIsRefusedAndExplained()
    {
        using var dir = new TempConfigDir();
        var folder = PluginSamples.Copy(dir.Path, "Lampe");
        var shell = new Shell(_ => { File.WriteAllBytes(Path.Combine(folder, "Ajout.dll"), [1]); return true; });
        await _host.Run<Task>(async () =>
        {
            var vm = new PluginsSettingsViewModel(shell, new PluginLoadReport(), dir.Path);
            await vm.RefreshAsync();
            await Press(vm);
            Assert.Contains("a changé pendant la confirmation", vm.ErrorText);
            Assert.StartsWith("Non autorisé", vm.Items.Single().Detail);
        });
        Assert.False(File.Exists(Path.Combine(dir.Path, PluginTrust.FileName)));
    }

    [Fact]
    public async Task ARunningPluginThatIsChangedOrWithdrawnSaysItStaysActive()
    {
        using var dir = new TempConfigDir();
        var folder = PluginSamples.Copy(dir.Path, "Lampe");
        PluginTrust.Authorize(dir.Path, "Lampe", PluginTrust.FolderHash(folder));
        var report = PluginLoader.LoadAll(dir.Path, PluginTrust.Open(dir.Path));
        await _host.Run<Task>(async () =>
        {
            var vm = new PluginsSettingsViewModel(new Shell(_ => true), report, dir.Path);
            await vm.RefreshAsync();
            Assert.StartsWith("Autorisé et chargé.", vm.Items.Single().Detail);
            File.WriteAllBytes(Path.Combine(folder, "Ajout.dll"), [1]);
            await vm.RefreshAsync();
            Assert.StartsWith("Modifié depuis ton accord", vm.Items.Single().Detail);
            Assert.Contains("reste active", vm.Items.Single().Detail);
            await Press(vm);
            Assert.StartsWith("Autorisé. La nouvelle version", vm.Items.Single().Detail);
        });
    }

    [Theory]
    [InlineData("dark")] [InlineData("light")]
    public void ShotOfThePluginsSection(string theme)
    {
        _host.Reset();
        _host.SetTheme(theme);
        var root = Path.Combine(ConfigStore.Dir, PluginLoader.FolderName);
        var win = _host.Run(() => new SettingsWindow(_host.Services));
        try
        {
            var vm = _host.Run(() => ((SettingsViewModel)win.DataContext).Plugins);
            _host.Run(() => win.ShowSection("plugins"));
            WaitFor(() => vm.EmptyText.StartsWith("Aucun", StringComparison.Ordinal) || Loc.Current != "fr");
            _host.Render(win, $"parametres-plugins-vide-{theme}", 1000, 860);

            var hello = PluginSamples.Copy(root, "HelloPlugin");
            File.WriteAllText(Path.Combine(hello, PluginManifest.FileName), """{ "name": "Bonjour (exemple)", "author": "Équipe d'exemple", "version": "1.0", "description": "Compte les salutations." }""");
            var lamp = PluginSamples.Copy(root, "Lampe");
            PluginTrust.Authorize(root, "Lampe", PluginTrust.FolderHash(lamp));
            var changed = PluginSamples.Copy(root, "Meteo");
            PluginTrust.Authorize(root, "Meteo", PluginTrust.FolderHash(changed));
            File.WriteAllBytes(Path.Combine(changed, "Ajout.dll"), [1]);
            PluginSamples.Install(root, "Futur", PluginSamples.Compile("Futur", "99.0.0.0"));
            _host.Run(() => FireAndForget.Run(vm.RefreshAsync(), "test"));
            WaitFor(() => vm.Items.Count == 4);
            _host.Render(win, $"parametres-plugins-{theme}", 1000, 860);
            _host.Run(() =>
            {
                var buttons = WpfHost.Descendants<Wpf.Ui.Controls.Button>((FrameworkElement)win.Content).Where(b => b.DataContext is PluginItemViewModel && b.Visibility == Visibility.Visible).ToList();
                Assert.Equal(3, buttons.Count);                                                  // rien à autoriser pour une version incompatible
                Assert.Contains(buttons, b => AutomationProperties.GetName(b).EndsWith(": HelloPlugin", StringComparison.Ordinal));
                Assert.All(buttons, b => Assert.True(b.ActualHeight >= 36));
                vm.Items.Single(i => i.Name == "HelloPlugin").ActionCommand!.Execute(null);
            });
            _host.Settle();
            _host.Render(win, $"parametres-plugins-confirmation-{theme}", 1000, 860);
            lock (_host.Bindings.Messages) Assert.Empty(_host.Bindings.Messages);
        }
        finally
        {
            _host.Run(win.Close);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    void WaitFor(Func<bool> condition) => Assert.True(System.Threading.SpinWait.SpinUntil(() => { _host.Settle(); return _host.Run(condition); }, TimeSpan.FromSeconds(10)), "liste des plugins non lue");
}
