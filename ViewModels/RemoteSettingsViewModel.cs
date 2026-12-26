using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QRCoder;
using StreamDak.Remote;

namespace StreamDak.ViewModels;

/// <summary>Téléphone appairé, affiché dans les paramètres.</summary>
/// <param name="Name">Nom (« iPhone »).</param>
/// <param name="Detail">Connecté en ce moment, ou date d'appairage.</param>
/// <param name="RevokeCommand">Retire l'accès de ce téléphone (après confirmation).</param>
public sealed record RemotePhoneViewModel(string Name, string Detail, ICommand RevokeCommand);

/// <summary>Paramètres › Téléphone : activer la télécommande, appairer un téléphone par QR code, retirer un accès.</summary>
public sealed partial class RemoteSettingsViewModel : ObservableObject, IDisposable
{
    readonly DeckDocument _doc;
    readonly RemoteService _remote;
    readonly ISettingsShell _shell;
    readonly IPcInspector _pc;
    readonly DispatcherTimer _countdown = new() { Interval = TimeSpan.FromSeconds(1) };
    bool _loading;
    string? _code;

    [ObservableProperty] bool _isEnabled;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(OtherFirewallText))] double? _port;
    [ObservableProperty] string _statusText = "";
    [ObservableProperty] string _errorText = "";
    [ObservableProperty] bool _isRunning;
    [ObservableProperty] string _fingerprint = "";
    /// <summary>QR code affiché, ou null.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsPairing), nameof(CanPair))] ImageSource? _qrCode;
    [ObservableProperty] string _codeText = "";
    [ObservableProperty] string _remainingText = "";
    [ObservableProperty] string? _selectedUrl;

    /// <summary>true tant qu'un code d'appairage est affiché.</summary>
    public bool IsPairing => QrCode != null;
    /// <summary>true si « Associer un téléphone » est proposé.</summary>
    public bool CanPair => IsRunning && !IsPairing && Urls.Count > 0;
    /// <summary>Adresses du PC sur le réseau local.</summary>
    public ObservableCollection<string> Urls { get; } = new();
    /// <summary>true si le PC a plusieurs adresses : le choix est alors proposé.</summary>
    public bool HasSeveralUrls => Urls.Count > 1;
    /// <summary>Téléphones appairés.</summary>
    public ObservableCollection<RemotePhoneViewModel> Phones { get; } = new();

    /// <summary>Réglages de la télécommande.</summary>
    public RemoteSettingsViewModel(DeckDocument doc, RemoteService remote, ISettingsShell shell, IPcInspector pc)
    {
        _pc = pc;
        _doc = doc;
        _remote = remote;
        _shell = shell;
        _countdown.Tick += (_, _) => RefreshCode();
        _remote.Changed += Load;
        _doc.Changed += OnDocumentChanged;
        Load();
    }

    // ---------- pare-feu de Windows : lu, jamais modifié (ADR 0045) ----------

    /// <summary>Ce que le pare-feu fait de la télécommande, en une phrase ; vide si elle est éteinte ou si l'état est illisible.</summary>
    [ObservableProperty] string _firewallText = "";
    /// <summary>true si le pare-feu empêche le téléphone d'atteindre ce PC : l'aide s'ouvre d'elle-même.</summary>
    [ObservableProperty] bool _firewallBlocks;
    /// <summary>true si l'aide « Le téléphone n'atteint pas ce PC » est ouverte.</summary>
    [ObservableProperty] bool _helpIsOpen;
    int _checking;
    int _checkedPort;

    /// <summary>Programme à cocher dans le pare-feu.</summary>
    public string ProgramPath { get; } = Environment.ProcessPath ?? "StreamDak.exe";
    /// <summary>Précision pour un antivirus ou un pare-feu d'un autre éditeur.</summary>
    public string OtherFirewallText => Loc.F($"4. Un antivirus peut avoir son propre pare-feu : autorises-y StreamDak, port TCP {Port ?? RemoteServer.DefaultPort}.");

    /// <summary>Relit l'état du pare-feu, hors du thread d'interface.</summary>
    [RelayCommand]
    public async System.Threading.Tasks.Task CheckFirewallAsync()
    {
        int check = ++_checking, port = _checkedPort = (int)(Port ?? RemoteServer.DefaultPort);
        var report = IsRunning ? await System.Threading.Tasks.Task.Run(() => _pc.Firewall(ProgramPath, port)) : FirewallReport.Unknown;
        if (check != _checking) return;   // une vérification plus récente est en cours
        FirewallText = report switch
        {
            { Verdict: FirewallVerdict.Open } => Loc.T("Le pare-feu de Windows laisse passer la télécommande."),
            { Verdict: FirewallVerdict.Unknown } => "",
            { IsPublic: true } => Loc.T("Le pare-feu de Windows empêche le téléphone d'atteindre ce PC : Windows considère ton réseau comme public."),
            { Verdict: FirewallVerdict.Blocked } => Loc.T("Le pare-feu de Windows bloque StreamDak : le téléphone ne peut pas atteindre ce PC."),
            _ => Loc.T("Le pare-feu de Windows n'autorise pas encore StreamDak : le téléphone ne peut pas atteindre ce PC."),
        };
        FirewallBlocks = report.Verdict is FirewallVerdict.Blocked or FirewallVerdict.NotAllowed;
        if (FirewallBlocks) HelpIsOpen = true;
    }

    /// <summary>Ouvre les autorisations du pare-feu de Windows : c'est l'utilisateur qui les change.</summary>
    [RelayCommand]
    static void OpenFirewallSettings() => Open(Path.Combine(Environment.SystemDirectory, "control.exe"), "/name Microsoft.WindowsFirewall /page pageConfigureApps");

    /// <summary>Ouvre les réglages réseau de Windows (réseau public ou privé).</summary>
    [RelayCommand]
    static void OpenNetworkSettings() => Open("ms-settings:network-status", "");

    static void Open(string target, string arguments)
    {
        try { using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target, arguments) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException) { Notifier.Error(Loc.T("Réglages de Windows impossibles à ouvrir : ") + ex.Message); }
    }

    void OnDocumentChanged(DocumentChange change) { if (!change.InPlace && !_loading) Load(); }

    void Load()
    {
        bool wasRunning = IsRunning;
        _loading = true;
        try
        {
            IsEnabled = _doc.Config.RemoteEnabled;
            Port = _doc.Config.RemotePort == 0 ? RemoteServer.DefaultPort : _doc.Config.RemotePort;
            IsRunning = _remote.IsRunning;
            ErrorText = _remote.Error ?? "";
            Fingerprint = _remote.Fingerprint ?? "";
            if (!Urls.SequenceEqual(_remote.Urls))
            {
                var chosen = SelectedUrl;
                Urls.Clear();
                foreach (var url in _remote.Urls) Urls.Add(url);
                SelectedUrl = chosen != null && Urls.Contains(chosen) ? chosen : Urls.FirstOrDefault();
                OnPropertyChanged(nameof(HasSeveralUrls));
            }
            StatusText = !IsRunning ? "" : Urls.Count == 0 ? Loc.T("Le PC n'est relié à aucun réseau local : connecte-le au même réseau que le téléphone.") : "";
            OnPropertyChanged(nameof(CanPair));
            Phones.Clear();
            foreach (var phone in _remote.Access.Phones)
            {
                var p = phone;
                Phones.Add(new RemotePhoneViewModel(p.Name, _remote.IsConnected(p.Id) ? Loc.T("Connecté en ce moment") : Loc.F($"Associé le {p.PairedAt.ToLocalTime():d MMMM yyyy}"),
                    new AsyncRelayCommand(() => RevokeAsync(p))));
            }
        }
        finally { _loading = false; }
        RefreshCode();
        // Allumée, éteinte ou changée de port : l'état affiché ne vaut plus (seulement une fois la section vue, l'ouverture des paramètres ne le lit pas)
        if (_checking > 0 && (IsRunning != wasRunning || (int)(Port ?? 0) != _checkedPort)) FireAndForget.Run(CheckFirewallAsync(), Loc.T("État du pare-feu"));
    }

    void Set(Action<DeckConfig> change, string label)
    {
        if (_loading) return;
        _doc.UpdateSettings(change, label);
        Load();
    }

    partial void OnIsEnabledChanged(bool value) => Set(c => c.RemoteEnabled = value, Loc.T("Télécommande du téléphone"));

    partial void OnPortChanged(double? value)
    {
        int port = (int)Math.Clamp(value ?? RemoteServer.DefaultPort, 1024, 65535);
        Set(c => c.RemotePort = port == RemoteServer.DefaultPort ? 0 : port, Loc.T("Port de la télécommande"));   // la valeur par défaut n'est pas écrite
    }

    partial void OnSelectedUrlChanged(string? value) { if (_code != null) ShowQr(); }

    [RelayCommand]
    void Pair()
    {
        if (!CanPair) return;
        _code = _remote.Access.StartPairing();
        ShowQr();
        _countdown.Start();
        RefreshCode();
    }

    [RelayCommand]
    void CancelPairing()
    {
        _remote.Access.CancelPairing();
        RefreshCode();
    }

    void ShowQr()
    {
        CodeText = $"{_code![..4]}-{_code[4..]}";
        // Le code est après « # » : le navigateur ne l'envoie jamais dans l'adresse demandée au serveur, et la page l'efface aussitôt
        QrCode = SelectedUrl == null ? null : Draw($"{SelectedUrl}#{_code}");
    }

    /// <summary>Le code disparaît dès qu'il a servi, expiré ou été annulé.</summary>
    void RefreshCode()
    {
        if (_code == null) return;
        if (_remote.Access.CodeRemaining is { } left)
        {
            RemainingText = Loc.F($"Valable encore {(int)left.TotalMinutes} min {left.Seconds:00} s, pour un seul téléphone.");
            return;
        }
        _countdown.Stop();
        _code = null;
        CodeText = RemainingText = "";
        QrCode = null;
    }

    /// <summary>QR code noir sur blanc quel que soit le thème (les appareils photo lisent mal l'inverse), avec sa marge.</summary>
    static DrawingImage Draw(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var modules = data.ModuleMatrix;   // marge de quatre modules comprise
        var dark = new StreamGeometry();
        using (var g = dark.Open())
            for (int y = 0; y < modules.Count; y++)
                for (int x = 0; x < modules.Count; x++)
                {
                    if (!modules[y][x]) continue;
                    int start = x;
                    while (x + 1 < modules.Count && modules[y][x + 1]) x++;   // une bande par suite de modules : pas de trait fin entre deux carrés
                    g.BeginFigure(new(start, y), true, true);
                    g.PolyLineTo(new System.Windows.Point[] { new(x + 1, y), new(x + 1, y + 1), new(start, y + 1) }, false, false);
                }
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new(0, 0, modules.Count, modules.Count))));
        drawing.Children.Add(new GeometryDrawing(Brushes.Black, null, dark));
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    async System.Threading.Tasks.Task RevokeAsync(RemotePhone phone)
    {
        if (!await _shell.ConfirmAsync(Loc.T("Retirer un téléphone"), Loc.F($"« {phone.Name} » ne pourra plus piloter le deck. Il faudra l'associer de nouveau."), Loc.T("Retirer"), danger: true)) return;
        try { _remote.Access.Revoke(phone.Id); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Télécommande : retrait non enregistré", ex);
            Notifier.Error(Loc.T("Le téléphone est déconnecté, mais son retrait n'a pas pu être enregistré : réessaie, sinon il reviendra au prochain démarrage."));
        }
        Load();
    }

    /// <summary>Fermeture des paramètres : le code affiché ne vaut plus rien.</summary>
    public void Dispose()
    {
        _countdown.Stop();
        _remote.Changed -= Load;
        _doc.Changed -= OnDocumentChanged;
        if (_code != null) _remote.Access.CancelPairing();
    }
}
