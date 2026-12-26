using System;
using System.Collections.Generic;
using System.Diagnostics;
using StreamDak.Actions;
using StreamDak.Hotkeys;

namespace StreamDak.Platform.Windows;

/// <summary>Implémentation Windows des services de plateforme : SendInput, ShellExecute, fenêtres Win32, Core Audio.</summary>
public sealed class WindowsPlatform : IKeyboardService, IAppLauncher, IWindowService, IAudioService
{
    /// <summary>Services de plateforme réels de Windows.</summary>
    public static PlatformServices Create()
    {
        var p = new WindowsPlatform();
        return new PlatformServices(p, p, p, p);
    }

    /// <summary>Vérificateur de signature Authenticode (mise à jour : l'installateur téléchargé).</summary>
    public static ISignatureVerifier CreateSignatureVerifier() => new AuthenticodeVerifier();

    /// <summary>Chiffrement des secrets de <c>config.json</c> pour l'utilisateur courant (DPAPI, ADR 0050).</summary>
    public static ISecretProtector CreateSecretProtector() => new DpapiSecretProtector();
    /// <summary>Logiciels présents et état du pare-feu, pour les paramètres (lecture seule).</summary>
    public static IPcInspector CreatePcInspector() => new PcInspector();

    /// <summary>État de la batterie (widget Batterie), ou null si Windows ne le donne pas.</summary>
    public static BatteryState? ReadBattery() => NativePower.Read();

    /// <summary>Plus grande icône d'un fichier (256 px si Windows l'a), en HICON à libérer par <see cref="DestroyIconHandle"/> ; <see cref="System.IntPtr.Zero"/> sinon.</summary>
    public static System.IntPtr ExtractLargestIcon(string path) => NativeIcons.Largest(path);

    /// <summary>Libère une icône rendue par <see cref="ExtractLargestIcon"/>.</summary>
    public static void DestroyIconHandle(System.IntPtr icon) => NativeIcons.Destroy(icon);

    /// <inheritdoc/>
    public void SendHotkey(string combo) => NativeInput.Hotkey(combo);
    /// <inheritdoc/>
    public void TypeText(string text) => NativeInput.TypeText(text);
    /// <inheritdoc/>
    public bool TryValidateHotkey(string combo, out string error) => NativeInput.TryValidateHotkey(combo, out error);

    /// <inheritdoc/>
    public void Open(string target, string? arguments)
    {
        // %USERPROFILE%, %LOCALAPPDATA%… : variables de l'utilisateur lui-même, développées comme dans l'Explorateur
        using var _ = Process.Start(new ProcessStartInfo(Environment.ExpandEnvironmentVariables(target))
        {
            UseShellExecute = true, Arguments = Environment.ExpandEnvironmentVariables(arguments ?? ""),
        });
    }

    /// <inheritdoc/>
    public void RunScript(string scriptOrCommand, string? arguments)
    {
        // Arguments transmis un à un (ArgumentList) : aucune ligne de commande n'est assemblée à la main
        var launch = ScriptCommand.Build(scriptOrCommand, arguments);
        var psi = new ProcessStartInfo(launch.FileName) { CreateNoWindow = true, UseShellExecute = false };
        foreach (var argument in launch.Arguments) psi.ArgumentList.Add(argument);
        using var _ = Process.Start(psi);
    }

    /// <inheritdoc/>
    public ScriptResult RunScriptObserved(string scriptOrCommand, string? arguments, TimeSpan wait)
    {
        var launch = ScriptCommand.Build(scriptOrCommand, arguments);
        var psi = new ProcessStartInfo(launch.FileName)
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            // La console cachée du script écrit dans la page de codes OEM de Windows (850 en français) : lue en UTF-8, « é » deviendrait illisible
            StandardOutputEncoding = OemEncoding.Value, StandardErrorEncoding = OemEncoding.Value,
        };
        foreach (var argument in launch.Arguments) psi.ArgumentList.Add(argument);
        var output = new TailBuffer();
        var error = new TailBuffer();
        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        // Trois fins à voir passer : le script et ses deux sorties. Un programme que le script laisse ouvert hérite des sorties et les garde ouvertes :
        // elles sont lues jusqu'au bout en arrière-plan (un tuyau plein ou fermé le gênerait), mais l'action ne l'attend pas.
        using var closed = new System.Threading.CountdownEvent(2);
        int remaining = 4;   // script, sortie, erreurs, et cette méthode
        void Release() { if (System.Threading.Interlocked.Decrement(ref remaining) == 0) process.Dispose(); }
        void Closed()
        {
            try { closed.Signal(); } catch (ObjectDisposedException) { /* l'action est déjà rendue */ }
            Release();
        }
        process.OutputDataReceived += (_, e) => { if (e.Data != null) output.Add(e.Data); else Closed(); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) error.Add(e.Data); else Closed(); };
        process.Exited += (_, _) => Release();
        try
        {
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        catch
        {
            process.Dispose();
            throw;
        }
        ScriptResult result;
        if (process.WaitForExit(wait))
        {
            // Les dernières lignes arrivent juste après la fin du script. Un échec sans explication ne sert à rien : sur une machine chargée, elle a plus de temps
            if (!closed.Wait(OutputGrace) && process.ExitCode != 0 && error.Text.Length == 0) closed.Wait(ErrorGrace);
            result = new ScriptResult(true, process.ExitCode, output.Text, error.Text);
        }
        else result = new ScriptResult(false, 0, output.Text, error.Text);
        Release();
        return result;
    }

    /// <summary>Attente des dernières lignes après la fin du script ; au-delà, un programme resté ouvert tient encore les sorties.</summary>
    static readonly TimeSpan OutputGrace = TimeSpan.FromMilliseconds(700);

    /// <summary>Attente supplémentaire quand le script a échoué sans avoir encore rien dit.</summary>
    static readonly TimeSpan ErrorGrace = TimeSpan.FromSeconds(4);

    static readonly Lazy<System.Text.Encoding> OemEncoding = new(() =>
    {
        try { return System.Text.CodePagesEncodingProvider.Instance.GetEncoding((int)GetOEMCP()) ?? System.Text.Encoding.UTF8; }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return System.Text.Encoding.UTF8; }
    });

    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint GetOEMCP();

    /// <summary>Dernières lignes reçues (20 au plus, 4 000 caractères chacune) : un script bavard ne remplit pas la mémoire.</summary>
    sealed class TailBuffer
    {
        readonly Queue<string> _lines = new();
        public void Add(string line)
        {
            lock (_lines)
            {
                _lines.Enqueue(line.Length <= 4000 ? line : line[..4000]);
                while (_lines.Count > 20) _lines.Dequeue();
            }
        }
        public string Text { get { lock (_lines) return string.Join("\n", _lines); } }
    }

    /// <inheritdoc/>
    public bool Activate(string query) => WindowFocus.Activate(query);
    /// <inheritdoc/>
    public string? ForegroundProcessName() => WindowFocus.ForegroundProcessName();
    /// <inheritdoc/>
    public IReadOnlyList<string> OpenProcessNames() => WindowFocus.OpenProcessNames();
    /// <inheritdoc/>
    public bool IsRunning(string process)
    {
        var found = Process.GetProcessesByName(process);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }
    /// <inheritdoc/>
    public event Action<string?>? ForegroundChanged
    {
        add => ForegroundWatcher.Changed += value;
        remove => ForegroundWatcher.Changed -= value;
    }

    /// <summary>Raccourcis clavier globaux (<c>RegisterHotKey</c>) sur un thread dédié ; à libérer à la fermeture.</summary>
    public static IHotkeyService CreateHotkeyService() => new GlobalHotkeys();

    /// <summary>Nombre et mémoire des processus <paramref name="exeName"/> (sans .exe) lancés par StreamDak : pour le diagnostic (processus WebView2).</summary>
    public static ProcessUsage MeasureChildProcesses(string exeName) => ProcessTree.Measure(exeName);

    /// <inheritdoc/>
    public bool IsMuted(AudioDevice device) => NativeAudio.IsMuted(device);
    /// <inheritdoc/>
    public void SetMute(AudioDevice device, bool muted) => NativeAudio.SetMute(device, muted);
    /// <inheritdoc/>
    public void SetVolume(AudioDevice device, int percent) => NativeAudio.SetVolume(device, percent);

    /// <inheritdoc/>
    public IReadOnlyList<AudioEndpoint> Endpoints() => NativeAudio.Endpoints();
    /// <inheritdoc/>
    public AudioEndpointState ReadEndpoint(string id) => NativeAudio.Read(id);
    /// <inheritdoc/>
    public void SetEndpointVolume(string id, int percent) => NativeAudio.SetEndpointVolume(id, percent);
    /// <inheritdoc/>
    public void SetEndpointMute(string id, bool muted) => NativeAudio.SetEndpointMute(id, muted);
}
