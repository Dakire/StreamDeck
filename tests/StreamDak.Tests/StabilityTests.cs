using System;
using System.IO;
using System.Threading.Tasks;
using StreamDak.Integrations;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Rapport de plantage local et tâches observées (AUDIT-3 4.2, 6.1), logique pure.</summary>
public class CrashReportTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "streamdak-crash-" + Guid.NewGuid().ToString("N"));
    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    static Exception Thrown()
    {
        try { throw new InvalidOperationException("Échec avec password=hunter2", new IOException("cause interne")); }
        catch (Exception ex) { return ex; }
    }

    [Fact]
    public void TheReportNamesTheErrorItsCauseAndHidesSecrets()
    {
        var text = CrashReport.Build(Thrown(), "StreamDak 2.0.0", new DateTime(2026, 12, 2, 10, 0, 0));
        Assert.Contains("System.InvalidOperationException", text);
        Assert.Contains("Cause :", text);
        Assert.Contains("cause interne", text);
        Assert.Contains("StreamDak 2.0.0", text);
        Assert.DoesNotContain("hunter2", text);                    // passé par LogRedactor
    }

    [Fact]
    public void OnlyTheLatestReportsAreKeptAndTheUnreadOneIsSignalledOnce()
    {
        var start = new DateTime(2026, 12, 2, 10, 0, 0);
        for (int i = 0; i < CrashReport.Kept + 3; i++) Assert.NotNull(CrashReport.Write(_dir, "rapport " + i, start.AddMinutes(i)));
        Assert.Equal(CrashReport.Kept, Directory.GetFiles(CrashReport.DirectoryIn(_dir)).Length);

        var latest = CrashReport.LatestUnread(_dir);
        Assert.NotNull(latest);
        Assert.Contains("rapport " + (CrashReport.Kept + 2), File.ReadAllText(latest!));
        var read = CrashReport.MarkRead(_dir, latest!);
        Assert.True(File.Exists(read));
        Assert.Null(CrashReport.LatestUnread(_dir));                // signalé une seule fois
    }

    [Fact]
    public async Task AFailedFireAndForgetTaskIsLoggedNotLost()
    {
        using var sink = new MemoryLogSink();
        FireAndForget.Run(Task.Run(() => throw new InvalidOperationException("boum")), "Essai");
        var limit = DateTime.UtcNow.AddSeconds(5);
        while (!sink.Contains("Essai") && DateTime.UtcNow < limit) await Task.Delay(10);
        Assert.True(sink.Contains("Tâche « Essai » en échec"));
    }

    [Fact]
    public void TheStartupFailureMessageSaysWhereToLookWithoutTechnicalText()
    {
        var text = App.StartupFailureMessage(@"C:\Données\StreamDak", reportWritten: true);
        Assert.Contains("n'a pas pu démarrer", text);
        Assert.Contains("streamdak.log", text);
        Assert.Contains("crashes", text);
        Assert.DoesNotContain("Exception", text);
    }

    [Fact]
    public async Task AnIntegrationThatKeepsDroppingAndComingBackEndsConnectedWithoutLeakingThreads()
    {
        var fake = new FakeIntegration("instable");
        var doc = new DeckDocument(ConfigStore.DefaultConfig());
        using var manager = new IntegrationManager(new IIntegration[] { fake }, doc, new MemorySecrets(), async (_, ct) => await Task.Delay(5, ct));
        doc.UpdateSettings(c => { c.Integrations ??= new(); c.Integrations["instable"] = new IntegrationConfig { Enabled = true }; });
        manager.Start();
        async Task Connected()
        {
            var limit = DateTime.UtcNow.AddSeconds(5);
            while (fake.State != ConnectionState.Connected && DateTime.UtcNow < limit) await Task.Delay(5);
            Assert.Equal(ConnectionState.Connected, fake.State);
        }
        await Connected();
        int threads = System.Diagnostics.Process.GetCurrentProcess().Threads.Count;
        for (int i = 0; i < 40; i++)
        {
            fake.Lose();                                              // le service tombe…
            await Connected();                                        // …et revient
        }
        Assert.True(fake.Connects.Count >= 41);
        Assert.True(System.Diagnostics.Process.GetCurrentProcess().Threads.Count - threads < 15, "threads accumulés par les reconnexions");
    }

    [Theory]
    [InlineData(1, 600)]
    [InlineData(3, 2400)]
    [InlineData(20, 30000)]
    public void SaveRetriesAreSpacedOutUpToThirtySeconds(int failures, double expectedMs) =>
        Assert.Equal(expectedMs, ConfigPersistence.RetryDelay(failures).TotalMilliseconds);
}

/// <summary>Disque : fichier de configuration en lecture seule, dossier des images supprimé (AUDIT-3 6.6), dans le harnais.</summary>
[Collection("ui")]
public class DiskFailureTests
{
    readonly WpfHost _host;
    public DiskFailureTests(WpfHost host) => _host = host;

    [Fact]
    public void AMissingConfigFileIsWrittenAgainInsteadOfResettingTheDeck()
    {
        _host.Reset();
        _host.Run(() => _host.Document.UpdateButton(new Place("Principal", 0), 0, b => b.Label = "À moi", "test"));
        _host.Run(() => _host.Persistence.Flush());
        File.Delete(ConfigStore.FilePath);                                                 // renommé ou supprimé pendant que le deck tourne

        _host.Run(() => _host.Persistence.ReloadFromDisk());

        Assert.Equal("À moi", _host.Run(() => _host.Document.Config.Profiles[0].Pages[0].Buttons[0].Label));
        Assert.Contains("À moi", ConfigStore.Load().Profiles[0].Pages[0].Buttons[0].Label);
    }

    [Fact]
    public void AReadOnlyConfigFileKeepsTheChangesInMemoryWarnsOnceAndSavesWhenWritableAgain()
    {
        _host.Reset();
        _host.Run(() => _host.Persistence.Flush());
        var notices = new System.Collections.Generic.List<Notice>();
        void Capture(Notice n) => notices.Add(n);
        Notifier.Posted += Capture;
        var file = new FileInfo(ConfigStore.FilePath);
        try
        {
            file.IsReadOnly = true;
            for (int i = 0; i < 3; i++)
            {
                _host.Run(() => _host.Document.UpdateButton(new Place("Principal", 0), 0, b => b.Label = "Lecture seule " + i, "test"));
                _host.Run(() => _host.Persistence.Flush());
            }
            _host.Settle();
            // Au moins les trois écritures demandées : une nouvelle tentative programmée ou la sauvegarde différée peut s'y ajouter selon le moment
            var failures = _host.Run(() => _host.Persistence.ConsecutiveFailures);
            Assert.True(failures >= 3, $"échecs comptés : {failures}");
            Assert.Single(notices, n => n.Message == ConfigPersistence.SaveFailedMessage);   // un seul message par panne
            Assert.DoesNotContain("Lecture seule 2", File.ReadAllText(file.FullName));

            file.IsReadOnly = false;
            _host.Run(() => _host.Persistence.Flush());
            _host.Settle();
            Assert.Contains("Lecture seule 2", File.ReadAllText(file.FullName));           // rien n'est perdu
            Assert.Equal(0, _host.Run(() => _host.Persistence.ConsecutiveFailures));
            Assert.Contains(notices, n => n.Message == "Configuration de nouveau enregistrée");
        }
        finally
        {
            file.Refresh();
            if (file.Exists) file.IsReadOnly = false;
            Notifier.Posted -= Capture;
        }
    }

    [Fact]
    public void ADeletedIconsFolderShowsTheFallbackIconAndIsRecreatedOnImport()
    {
        _host.Reset();
        var name = _host.Run(() => IconStore.Store(System.Windows.Media.Imaging.BitmapSource.Create(64, 64, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[64 * 64 * 4], 64 * 4)));
        _host.Run(IconStore.ClearCache);
        Directory.Delete(ConfigStore.IconsDir, true);
        var face = _host.Run(() => TileFaceData.From(new DeckButton { Label = "Site", ImagePath = name, Actions = { new DeckAction { Type = "url", Value = "https://exemple.fr" } } }));
        Assert.True(face.HasSymbol);                                                       // icône du type d'action à la place de l'image
        Assert.False(face.HasImage);
        var again = _host.Run(() => IconStore.Store(System.Windows.Media.Imaging.BitmapSource.Create(32, 32, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[32 * 32 * 4], 32 * 4)));
        Assert.True(File.Exists(IconStore.Resolve(again)));                                // dossier recréé
    }
}
