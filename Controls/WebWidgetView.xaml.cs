using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using StreamDak.ViewModels;

namespace StreamDak.Controls;

/// <summary>
/// Page web du widget ou de la page web plein cadre, dans un cadre WebView2 isolé : profil de navigation propre à StreamDak (jamais celui d'Edge),
/// aucun objet de l'application exposé à la page, pas de message vers l'application, pas de fenêtre ni de téléchargement, navigation limitée à
/// http et https. Caméra, micro et notifications ne sont accordés qu'aux pages https du même site que l'adresse saisie (ADR 0018) ; tout autre
/// droit (position…) est refusé. La page ne peut rien faire sur StreamDak : elle s'affiche, c'est tout (ADR 0017).
/// Le cadre est rangé (<see cref="WebFramePool"/>) quand la tuile quitte l'écran et repris au retour : la page n'est pas rechargée.
/// <para>
/// Le cadre est rendu par composition (<see cref="DeckWebView"/>, ADR 0036) : aucune fenêtre Win32 sous le doigt, le toucher passe par le deck et arrive à la page
/// comme un vrai toucher, sans souris synthétique ni curseur qui saute. Interaction (<see cref="WebInputModes"/>) : par défaut la page reçoit le premier toucher
/// (ADR 0037). En mode « toucher pour activer », hors interaction, le cadre est désactivé (<c>IsEnabled</c> faux) et un bouton transparent posé au-dessus
/// ouvre l'interaction ; elle se termine seule après <see cref="WebInputModes.IdleExit"/> sans geste dans la page.
/// </para>
/// </summary>
public partial class WebWidgetView : UserControl
{
    static Task<CoreWebView2Environment>? _environment;

    /// <summary>Intervalle de la détection d'un champ de texte, et nombre de relevés sans champ avant de rendre le clavier (≈ 1,2 s).</summary>
    static readonly TimeSpan FieldPoll = TimeSpan.FromMilliseconds(400);
    const int FieldIdleTicks = 3;

    /// <summary>
    /// Relevé en lecture seule : [champ de texte qui a le focus (iframes de même origine comprises), millisecondes depuis le dernier geste dans la page,
    /// pointeur verrouillé par la page (Pointer Lock API)].
    /// </summary>
    const string FocusedFieldScript =
        "(function(){var f=(function(){var e=document.activeElement;for(var i=0;i<4&&e&&e.tagName==='IFRAME';i++){try{e=e.contentDocument.activeElement}catch(x){return false}}" +
        "if(!e)return false;var t=e.tagName;if(t==='TEXTAREA')return !e.readOnly;" +
        "if(t==='INPUT'){var k=(e.type||'text').toLowerCase();return !e.readOnly&&['button','submit','reset','checkbox','radio','range','color','file','image','hidden'].indexOf(k)<0}" +
        "return !!e.isContentEditable})();return [f,Date.now()-(window.__streamdakLastInput||0),!!document.pointerLockElement]})()";

    /// <summary>
    /// Pointer Lock API : la page masque le curseur et le garde pour elle (jeux, visionneuses). Le deck ne prend jamais le clavier, Échap n'arrive donc jamais à la page
    /// et la souris resterait attrapée : le verrou est relâché dès qu'il est vu (ADR 0037). Script exécuté par l'application, rien ne vient de la page.
    /// </summary>
    const string ExitPointerLockScript = "document.exitPointerLock&&document.exitPointerLock()";

    /// <summary>
    /// Note l'heure du dernier geste dans la page (souris, doigt, molette, clavier), pour terminer l'interaction après un moment sans geste. Le chargement n'est
    /// pas un geste : un champ <c>autofocus</c> ne doit pas lancer la saisie (elle rend la fenêtre activable et prendrait le clavier de l'application active).
    /// </summary>
    const string InputTrackerScript =
        "(function(){var m=function(){window.__streamdakLastInput=Date.now()};['pointerdown','pointermove','wheel','keydown','touchstart']" +
        ".forEach(function(n){addEventListener(n,m,{capture:true,passive:true})})})()";

    /// <summary>La saisie automatique ne démarre que si un champ a pris le focus dans ce délai après un geste dans la page (toucher, clic).</summary>
    static readonly TimeSpan AutoTypingAfterGesture = TimeSpan.FromSeconds(5);

    WebWidgetViewModel? _vm;
    WebFrame? _frame;
    string? _key;                 // clé du cadre affiché (celle de la tuile au moment de l'affichage)
    int _openFailures;            // ouvertures ratées de suite de la tuile affichée (0 dès qu'une page s'ouvre)
    readonly DispatcherTimer _fieldTimer = new() { Interval = FieldPoll };
    bool _polling;
    int _idleTicks;
    int _readyTicks;              // relevés écoulés depuis que le cadre est prêt : le zoom enregistré a eu le temps d'être appliqué
    long _lastGesture;            // dernier geste connu dans la page (horloge système, ms) : fin de l'interaction après un moment sans geste

    /// <summary>Vue d'un widget page web ; le cadre est repris ou créé quand la vue est chargée.</summary>
    public WebWidgetView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _fieldTimer.Tick += async (_, _) => { SyncZoom(); await PollFocusedFieldAsync(); };
        DataContextChanged += OnDataContextChanged;
    }

    DeckWebView? Web => _frame?.Web;

    /// <summary>Cadre affiché par la vue, ou null (le deck lui transmet le doigt pendant l'interaction).</summary>
    internal DeckWebView? Frame => Web;

    void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        bool shown = _frame != null;
        _openFailures = 0;
        if (shown) Unmount();   // la liste réutilise la vue pour une autre tuile : son cadre est rangé, celui de la nouvelle tuile est repris
        Attach();
        if (shown && IsLoaded) FireAndForget.Run(MountAsync(), Loc.T("Ouverture d'une page web"));
    }

    void Attach()
    {
        if (_vm != null) _vm.PropertyChanged -= OnViewModelChanged;
        _vm = DataContext as WebWidgetViewModel;
        if (_vm != null)
        {
            _vm.PropertyChanged += OnViewModelChanged;
            _vm.ReloadRequested = ReloadFrame;
            _vm.BackRequested = GoBack;
        }
    }

    void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WebWidgetViewModel.ShowPage)) UpdateFieldTimer();
        // La saisie au clavier commence : le focus passe à la page (la fenêtre vient de devenir activable)
        if (e.PropertyName == nameof(WebWidgetViewModel.ZoomPercent) && Web != null && _vm != null) Web.ZoomFactor = _vm.ZoomPercent / 100.0;
        if (e.PropertyName == nameof(WebWidgetViewModel.IsInteracting) && _vm is { IsInteracting: true }) _lastGesture = Environment.TickCount64;
        if (e.PropertyName == nameof(WebWidgetViewModel.IsTyping) && Web != null && _vm != null) Web.AllowKeyboard = _vm.IsTyping;
        if (e.PropertyName == nameof(WebWidgetViewModel.IsTyping) && _vm is { IsTyping: true })
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { if (Web?.CoreWebView2 != null) Web.Focus(); });
    }

    /// <summary>Les relevés (champ de saisie, zoom) ne tournent que si la page est montrée : ni sous un menu, ni deck masqué ou session verrouillée.</summary>
    void UpdateFieldTimer() => _fieldTimer.IsEnabled = _frame != null && _vm is { ShowPage: true };

    /// <summary>true tant que les relevés de la page tournent (tests).</summary>
    internal bool IsPolling => _fieldTimer.IsEnabled;

    /// <summary>Recharge la page ; si le cadre ne s'est pas ouvert ou si le processus du navigateur est mort, il est recréé (le recharger lèverait une exception).</summary>
    void ReloadFrame()
    {
        try
        {
            if (_frame is { Dead: true })
            {
                Unmount();   // le cadre mort est libéré, un neuf prend sa place
                Attach();
                if (IsLoaded) FireAndForget.Run(MountAsync(), Loc.T("Ouverture d'une page web"));
            }
            else Web?.CoreWebView2?.Reload();
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ObjectDisposedException)
        {
            Log.Warn($"Widget page web : rechargement impossible ({ex.Message})");
        }
    }

    /// <summary>Retour : page précédente du cadre, sinon l'adresse saisie (on n'est jamais bloqué sur une page sans issue).</summary>
    void GoBack()
    {
        if (Web?.CoreWebView2 is not { } core) return;
        if (core.CanGoBack) core.GoBack();
        else if (_frame?.Source is { } home) core.Navigate(home.AbsoluteUri);
    }

    /// <summary>Profil de navigation propre à StreamDak, créé une fois : le dossier de configuration (ou STREAMDAK_DATA_DIR) contient WebView2.</summary>
    internal static Task<CoreWebView2Environment> GetEnvironment()
    {
        // Un échec n'est pas gardé : le prochain cadre réessaie (WebView2 installé entre-temps, dossier momentanément verrouillé)
        if (_environment is not { IsFaulted: false, IsCanceled: false })
            _environment = CoreWebView2Environment.CreateAsync(null, Path.Combine(ConfigStore.Dir, "WebView2"));
        return _environment;
    }

    /// <summary>Environnement des cadres affichés (remplacé par les tests pour simuler une panne).</summary>
    internal static Func<Task<CoreWebView2Environment>> EnvironmentSource { get; set; } = GetEnvironment;

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_frame != null) return;
        Attach();
        FireAndForget.Run(MountAsync(), Loc.T("Ouverture d'une page web"));   // une erreur imprévue est journalisée, jamais fatale
    }

    /// <summary>Affiche le cadre de la tuile : celui qui était rangé (page déjà chargée), sinon un nouveau qui charge la page.</summary>
    async Task MountAsync()
    {
        if (_vm is not { Source: { } source } vm) return;
        _key = vm.FrameKey;
        var frame = _key != null ? WebFramePool.Take(_key) : null;
        bool fresh = frame == null;
        frame ??= new WebFrame { Web = new DeckWebView { DefaultBackgroundColor = System.Drawing.Color.Transparent }, Source = source };
        _frame = frame;
        frame.Vm = vm;
        frame.Web.AllowKeyboard = vm.IsTyping;
        frame.Web.SetBinding(VisibilityProperty, new Binding(nameof(WebWidgetViewModel.ShowPage)) { Source = vm, Converter = new BooleanToVisibilityConverter() });
        frame.Web.SetBinding(IsEnabledProperty, new Binding(nameof(WebWidgetViewModel.IsInteracting)) { Source = vm });   // désactivé : ne capte plus rien
        _lastGesture = Environment.TickCount64;
        WebHost.Children.Add(frame.Web);
        frame.Web.ZoomFactor = vm.ZoomPercent / 100.0;
        frame.Web.ZoomFactorChanged += OnZoomFactorChanged;
        _readyTicks = fresh ? 0 : FieldIdleTicks;
        UpdateFieldTimer();
        if (!fresh) return;   // page déjà chargée : rien d'autre à faire

        try
        {
            await frame.Web.EnsureCoreWebView2Async(await EnvironmentSource());
            if (frame.Disposed || frame.Web.CoreWebView2 == null) return;   // évincé pendant l'initialisation
            Configure(frame);
            if (WebFramePool.Economy) WebFramePool.SetMemoryLevel(frame, low: true);
            await ResetStoredDenialsAsync(frame.Web.CoreWebView2);   // avant la navigation : la page doit voir « à demander », pas « bloqué »
            if (frame.Disposed || frame.Web.CoreWebView2 == null) return;
            await frame.Web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(InputTrackerScript);
            if (frame.Disposed || frame.Web.CoreWebView2 == null) return;
            Log.Info($"Widget page web : WebView2 {frame.Web.CoreWebView2.Environment.BrowserVersionString} prêt, ouverture de {source.Host}");
            frame.Web.CoreWebView2.Navigate(source.AbsoluteUri);
            _openFailures = 0;
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or COMException or InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException or ObjectDisposedException or NullReferenceException)
        {
            if (frame.Disposed) return;   // tuile partie pendant l'ouverture : rien à annoncer
            Log.Warn($"Widget page web : WebView2 indisponible ({ex.Message})");
            frame.Dead = true;            // jamais ouvert : ni rechargé ni repris au retour, un cadre neuf le remplace
            if (ex is WebView2RuntimeNotFoundException)
            {
                frame.Vm?.Fail(Loc.T("Le composant WebView2 de Microsoft est introuvable : installe-le depuis microsoft.com/edge/webview2, puis touche « Recharger »."));
                return;
            }
            frame.Vm?.Fail(Loc.T("La page n'a pas pu s'ouvrir : nouvel essai automatique, ou touche « Recharger »."));
            if (ReferenceEquals(_frame, frame)) await RetryLaterAsync(frame, WebNotificationWatcher.OpenRetryDelay(++_openFailures));
        }
    }

    /// <summary>
    /// Nouvel essai après une panne souvent passagère (0x8007139F : le navigateur se fermait avec la dernière page). Sans effet si la tuile a quitté
    /// l'écran ou si l'utilisateur a rechargé entre-temps : le cadre n'est plus celui qui a échoué.
    /// </summary>
    async Task RetryLaterAsync(WebFrame failed, TimeSpan delay)
    {
        await Task.Delay(delay);
        if (!ReferenceEquals(_frame, failed) || !IsLoaded) return;
        _vm?.Recover();
        ReloadFrame();
    }

    /// <summary>Réglages et garde-fous du cadre ; les événements passent par <see cref="WebFrame.Vm"/> (le cadre survit à la vue).</summary>
    static void Configure(WebFrame frame)
    {
        var core = frame.Web.CoreWebView2;
        var settings = core.Settings;
        settings.AreHostObjectsAllowed = false;             // aucun objet de l'application visible depuis la page
        settings.IsWebMessageEnabled = false;               // aucun message page → application
        settings.AreDevToolsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.AreDefaultScriptDialogsEnabled = false;    // alert, confirm, prompt : dans le dialogue du deck, jamais une fenêtre (AUDIT-3 7.1)
        core.ScriptDialogOpening += (_, a) => FireAndForget.Run(OnScriptDialogAsync(frame, a), Loc.T("boîte de la page web"));
        core.LaunchingExternalUriScheme += (_, a) => FireAndForget.Run(OnExternalSchemeAsync(frame, a), Loc.T("lien vers un programme"));
        core.BasicAuthenticationRequested += (_, a) => FireAndForget.Run(OnBasicAuthenticationAsync(frame, a), Loc.T("identifiants de la page web"));
        core.FrameNavigationStarting += (_, a) =>
        {
            // Cadres internes (iframes) : même filtre que le cadre principal (AUDIT-3 7.3)
            if (WebPagePolicy.IsFrameAddressAllowed(a.Uri)) return;
            a.Cancel = true;
            Log.Info($"Widget page web : cadre interne vers {HostOf(a.Uri)} REFUSÉ (ni http ni https)");
        };
        // Erreur de certificat : WebView2 affiche sa page d'erreur sans contournement possible, c'est le comportement voulu (ServerCertificateErrorDetected non géré)
        core.NewWindowRequested += (_, a) =>
        {
            // Jamais de fenêtre ni d'onglet. Un lien « nouvel onglet » (target="_blank", window.open) du même site ou vers une page de connexion s'ouvre
            // dans le cadre (« Sign in » de Google Agenda) ; tout autre lien (un Google Docs reçu dans Chat) s'ouvre dans le navigateur par défaut.
            a.Handled = true;
            if (!WidgetTypes.IsWebAddress(a.Uri, out var target)) return;
            Uri.TryCreate(core.Source, UriKind.Absolute, out var current);
            bool inFrame = WebLinks.OpensInFrame(target, frame.Source, current);
            Log.Info($"Widget page web : lien nouvel onglet vers {target.Host} ouvert {(inFrame ? "dans le cadre" : "dans le navigateur")}");
            if (inFrame) core.Navigate(target.AbsoluteUri);
            else frame.Vm?.BrowserRequested?.Invoke(target);
        };
        core.PermissionRequested += (_, a) => OnPermissionRequested(frame, a);
        core.DownloadStarting += (_, a) => a.Cancel = true;                                      // ni téléchargement
        core.NavigationStarting += (sender, a) =>
        {
            bool allowed = WidgetTypes.IsWebAddress(a.Uri, out _);
            Log.Info($"Widget page web : navigation vers {HostOf(a.Uri)} {(allowed ? "" : "REFUSÉE (ni http ni https)")}");
            if (!allowed) a.Cancel = true;
            else if (EmbeddedBrowserRefusal.IsRefusal(a.Uri))
            {
                a.Cancel = true;
                frame.Vm?.Fail(EmbeddedBrowserRefusal.Message);
            }
        };
        core.ProcessFailed += (_, a) =>
        {
            Log.Warn($"Widget page web : processus en panne ({a.ProcessFailedKind})");
            // Panne du processus graphique ou d'un utilitaire : WebView2 la répare seul. Navigateur ou rendu : le cadre est mort
            if (a.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited
                or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive or CoreWebView2ProcessFailedKind.FrameRenderProcessExited)) return;
            if (a.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) frame.Dead = true;
            frame.Vm?.Fail(Loc.T("La page a cessé de répondre : touche « Recharger »."));
        };
        core.NavigationCompleted += (_, a) =>
        {
            Log.Info($"Widget page web : chargement terminé succès={a.IsSuccess} erreur={a.WebErrorStatus} http={a.HttpStatusCode}");
            if (a.IsSuccess) frame.Vm?.Recover();
            else if (a.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) frame.Vm?.Fail(Loc.T("La page n'a pas pu être chargée : vérifie l'adresse et la connexion."));
        };
    }

    /// <summary>
    /// <c>alert</c>, <c>confirm</c>, <c>prompt</c> (Q2, option 3) : le texte de la page est affiché dans le dialogue du deck, jamais interprété ; une seule boîte
    /// à la fois, trois par minute au plus. Sans deck (cadre rangé) ou au-delà de la limite : refus silencieux (Annuler, texte vide).
    /// </summary>
    static async Task OnScriptDialogAsync(WebFrame frame, CoreWebView2ScriptDialogOpeningEventArgs a)
    {
        var deferral = a.GetDeferral();
        try
        {
            if (frame.Vm is not { DialogRequested: { } show } vm || !vm.Dialogs.TryTake(DateTime.UtcNow))
            {
                Log.Info($"Widget page web : boîte {a.Kind} de {HostOf(a.Uri)} refusée");
                return;
            }
            var host = HostOf(a.Uri);
            var message = a.Message.Length > 2000 ? a.Message[..2000] + "…" : a.Message;
            switch (a.Kind)
            {
                case CoreWebView2ScriptDialogKind.Alert:
                    await show(DeckDialogViewModel.Information(Loc.F($"Message de {host}"), message));
                    a.Accept();
                    break;
                case CoreWebView2ScriptDialogKind.Confirm:
                case CoreWebView2ScriptDialogKind.Beforeunload:
                    if (await show(DeckDialogViewModel.Confirmation(Loc.F($"{host} demande"), message, "OK", danger: false)) != null) a.Accept();
                    break;
                case CoreWebView2ScriptDialogKind.Prompt:
                    if (await show(DeckDialogViewModel.Input(Loc.F($"{host} demande"), message, a.DefaultText ?? "", "OK", allowEmpty: true)) is { } text)
                    {
                        a.ResultText = text;
                        a.Accept();
                    }
                    break;
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException)
        {
            Log.Warn("Widget page web : boîte de la page interrompue : " + ex.Message);
        }
        finally { deferral.Complete(); }
    }

    /// <summary>Programmes confirmés pendant cette session (« hôte|schéma ») : pas de seconde question, rien n'est retenu après la fermeture (Q3).</summary>
    static readonly System.Collections.Generic.HashSet<string> ConfirmedApps = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Lien vers un programme (Q3, option 3) : la boîte du navigateur n'est jamais montrée. Liste fermée de programmes, depuis une page https du site
    /// saisi, confirmé dans le deck la première fois de la session ; tout le reste est refusé et dit dans la tuile.
    /// </summary>
    static async Task OnExternalSchemeAsync(WebFrame frame, CoreWebView2LaunchingExternalUriSchemeEventArgs a)
    {
        a.Cancel = true;   // l'application lance elle-même le programme confirmé : WebView2 n'ouvre jamais sa propre boîte
        if (!Uri.TryCreate(a.Uri, UriKind.Absolute, out var target)) return;
        if (!WebPagePolicy.MayLaunch(target, a.InitiatingOrigin, frame.Source, out var app) || frame.Vm is not { DialogRequested: { } show } vm)
        {
            Log.Info($"Widget page web : lien vers un programme ({target.Scheme}:) depuis {HostOf(a.InitiatingOrigin)} refusé");
            Notifier.Info(Loc.T("Ce lien ouvre un programme : refusé dans le deck"));
            return;
        }
        var deferral = a.GetDeferral();
        try
        {
            var key = frame.Source.Host + "|" + target.Scheme;
            if (!ConfirmedApps.Contains(key))
            {
                if (await show(DeckDialogViewModel.Confirmation(Loc.F($"Ouvrir {app} ?"), Loc.F($"{frame.Source.Host} veut ouvrir {app}."), Loc.F($"Ouvrir {app}"), danger: false)) == null) return;
                ConfirmedApps.Add(key);
            }
            Log.Info($"Widget page web : {app} ouvert depuis {frame.Source.Host}");
            vm.ExternalLaunchRequested?.Invoke(target);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException)
        {
            Log.Warn("Widget page web : lien vers un programme interrompu : " + ex.Message);
        }
        finally { deferral.Complete(); }
    }

    /// <summary>
    /// Authentification HTTP « de base » d'un cadre visible : identifiant et mot de passe saisis dans le dialogue du deck, remis à la page, jamais
    /// enregistrés ni journalisés. Sans deck : annulée (la page affiche son refus).
    /// </summary>
    static async Task OnBasicAuthenticationAsync(WebFrame frame, CoreWebView2BasicAuthenticationRequestedEventArgs a)
    {
        var deferral = a.GetDeferral();
        try
        {
            if (frame.Vm is not { DialogRequested: { } show })
            {
                a.Cancel = true;
                return;
            }
            var host = HostOf(a.Uri);
            var box = DeckDialogViewModel.Credentials(Loc.F($"Connexion à {host}"), string.IsNullOrWhiteSpace(a.Challenge) ? Loc.T("Ce site demande un identifiant.") : Loc.F($"Ce site demande un identifiant ({a.Challenge})."));
            if (await show(box) is { } user)
            {
                a.Response.UserName = user;
                a.Response.Password = box.Password;
                Log.Info($"Widget page web : identifiants transmis à {host}");
            }
            else a.Cancel = true;
            box.Password = "";
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException)
        {
            Log.Warn("Widget page web : authentification interrompue : " + ex.Message);
        }
        finally { deferral.Complete(); }
    }

    /// <summary>
    /// Les versions précédentes refusaient tout et le profil du navigateur a mémorisé ces refus : une page comme Google Agenda se croit bloquée par
    /// l'utilisateur et ne redemande jamais (sans barre d'adresse, il n'y a aucun réglage de site pour lever le blocage). Les refus mémorisés des trois
    /// droits autorisés sont remis à « demander » ; les autres réglages de site ne sont pas touchés.
    /// </summary>
    static async Task ResetStoredDenialsAsync(CoreWebView2 core)
    {
        try
        {
            foreach (var setting in await core.Profile.GetNonDefaultPermissionSettingsAsync())
            {
                if (setting.PermissionState != CoreWebView2PermissionState.Deny
                    || setting.PermissionKind is not (CoreWebView2PermissionKind.Notifications or CoreWebView2PermissionKind.Microphone or CoreWebView2PermissionKind.Camera))
                    continue;
                await core.Profile.SetPermissionStateAsync(setting.PermissionKind, setting.PermissionOrigin, CoreWebView2PermissionState.Default);
                Log.Info($"Widget page web : refus mémorisé de {setting.PermissionKind} pour {HostOf(setting.PermissionOrigin)} remis à « demander »");
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            Log.Warn("Widget page web : réglages d'autorisations illisibles : " + ex.Message);
        }
    }

    /// <summary>Notifications, micro et caméra : accordés aux pages https du même site que l'adresse saisie (ADR 0018). Tout le reste est refusé.</summary>
    static void OnPermissionRequested(WebFrame frame, CoreWebView2PermissionRequestedEventArgs a)
    {
        bool device = a.PermissionKind is CoreWebView2PermissionKind.Notifications or CoreWebView2PermissionKind.Microphone or CoreWebView2PermissionKind.Camera;
        bool allowed = device && Uri.TryCreate(a.Uri, UriKind.Absolute, out var requester) && WebPermissions.MayUseDevices(requester, frame.Source);
        // Page venue d'un import non confirmé (ADR 0030) : jamais accordée d'office, WebView2 interroge l'utilisateur
        bool ask = allowed && ImportedWebHosts.IsPending(frame.Source.Host);
        a.State = ask ? CoreWebView2PermissionState.Default : allowed ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
        if (!allowed || ask) a.SavesInProfile = false;   // un refus n'est jamais mémorisé : la page ne doit pas croire que l'utilisateur a bloqué ce droit
        Log.Info($"Widget page web : autorisation {a.PermissionKind} demandée par {HostOf(a.Uri)} : {(ask ? "demandée à l'utilisateur (page importée)" : allowed ? "accordée" : "refusée")}");
    }

    /// <summary>
    /// Filet de l'événement ci-dessous : le zoom du cadre (pincement du doigt, Ctrl + molette) est relu à chaque relevé. Seulement une fois le cadre
    /// prêt depuis un moment, pour ne jamais écraser le zoom enregistré par la valeur d'un cadre qui s'initialise encore.
    /// </summary>
    void SyncZoom()
    {
        if (Web is not { CoreWebView2: not null } web || _vm == null) return;
        if (_readyTicks < FieldIdleTicks) { _readyTicks++; return; }
        int percent = (int)Math.Round(web.ZoomFactor * 100);
        if (percent != _vm.ZoomPercent) _vm.SetZoom(percent);
    }

    /// <summary>Zoom changé dans la page elle-même (pincement du doigt, Ctrl + molette) : le modèle le retient et le deck l'enregistre.</summary>
    void OnZoomFactorChanged(object? sender, EventArgs e)
    {
        if (Web is { } web) _vm?.SetZoom((int)Math.Round(web.ZoomFactor * 100));
    }

    /// <summary>Nom d'hôte d'une adresse pour le journal (jamais le chemin ni les paramètres : ils peuvent porter des jetons).</summary>
    static string HostOf(string uri) => Uri.TryCreate(uri, UriKind.Absolute, out var u) ? (u.Host.Length > 0 ? u.Host : u.Scheme + ":") : "?";

    /// <summary>
    /// Saisie automatique : la fenêtre du deck ne prend jamais le clavier, donc taper dans une page demandait de toucher d'abord le bouton clavier.
    /// Dès qu'un champ de texte de la page a le focus, la saisie démarre ; elle s'arrête d'elle-même ~1,2 s après la sortie du champ.
    /// Un script en lecture seule est exécuté par l'application dans la page (aucun objet ni message de la page vers l'application).
    /// </summary>
    async Task PollFocusedFieldAsync()
    {
        // Page au repos (passive) : rien à relever, et surtout pas de saisie automatique qui volerait le focus de l'application active
        if (_polling || _vm is not { ShowPage: true, IsInteracting: true } vm || Web?.CoreWebView2 is not { } core) return;
        _polling = true;
        try
        {
            // Délai maximal : une page figée ne doit pas garder le relevé « en cours » pour toujours (la fin d'interaction ne se déclencherait plus)
            string reply = await core.ExecuteScriptAsync(FocusedFieldScript).WaitAsync(TimeSpan.FromSeconds(2));
            var (inField, idleMs) = ParsePoll(reply);
            if (ParsePointerLock(reply))
            {
                Log.Info("Widget page web : verrouillage du pointeur demandé par la page, relâché (la souris ne doit pas rester attrapée)");
                _ = core.ExecuteScriptAsync(ExitPointerLockScript);
            }
            if (idleMs is { } idle && idle < Environment.TickCount64 - _lastGesture) _lastGesture = Environment.TickCount64 - idle;
            if (!vm.IsAlwaysInteractive && !vm.IsTyping && Environment.TickCount64 - _lastGesture > vm.IdleExit.TotalMilliseconds)
            {
                Log.Info($"Widget page web : interaction terminée ({vm.IdleExit.TotalSeconds:0} s sans geste)");
                vm.EndInteraction();
                return;
            }
            if (inField)
            {
                _idleTicks = 0;
                // Seulement après un geste récent dans la page : en toucher direct (défaut), la page est active en permanence et un champ « autofocus »
                // ou un focus donné par script volerait sinon le clavier de l'application active
                if (!vm.IsTyping && idleMs is { } since && since <= AutoTypingAfterGesture.TotalMilliseconds) { vm.AutoTyping = true; vm.TypingRequested?.Invoke(true); }
            }
            else if (vm is { IsTyping: true, AutoTyping: true } && ++_idleTicks >= FieldIdleTicks)
            {
                _idleTicks = 0;
                vm.AutoTyping = false;
                vm.TypingRequested?.Invoke(false);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ObjectDisposedException or TimeoutException) { /* page en cours de navigation, figée ou cadre fermé */ }
        finally { _polling = false; }
    }

    /// <summary>Lit la réponse du relevé « [true,1234] » ; un relevé illisible compte comme « pas de champ, geste inconnu ».</summary>
    internal static (bool InField, long? IdleMs) ParsePoll(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Array || root.GetArrayLength() < 2) return (false, null);
            bool field = root[0].ValueKind == System.Text.Json.JsonValueKind.True;
            long? idle = root[1].TryGetInt64(out var ms) && ms >= 0 ? ms : root[1].TryGetDouble(out var d) && d >= 0 ? (long)d : null;
            return (field, idle);
        }
        catch (System.Text.Json.JsonException) { return (false, null); }
    }

    /// <summary>Troisième valeur du relevé : true si la page tient le pointeur verrouillé ; un relevé illisible ou ancien compte comme « non ».</summary>
    internal static bool ParsePointerLock(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;
            return root.ValueKind == System.Text.Json.JsonValueKind.Array && root.GetArrayLength() >= 3 && root[2].ValueKind == System.Text.Json.JsonValueKind.True;
        }
        catch (System.Text.Json.JsonException) { return false; }
    }

    void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_vm != null) _vm.PropertyChanged -= OnViewModelChanged;
        Unmount();
    }

    /// <summary>Retire le cadre de la vue : rangé avec sa page si la tuile a une clé, libéré sinon (ou s'il est mort).</summary>
    void Unmount()
    {
        _fieldTimer.Stop();
        if (_vm != null) { _vm.ReloadRequested = null; _vm.BackRequested = null; }
        if (_frame is not { } frame) return;
        frame.Web.ZoomFactorChanged -= OnZoomFactorChanged;
        WebHost.Children.Remove(frame.Web);
        BindingOperations.ClearBinding(frame.Web, VisibilityProperty);
        BindingOperations.ClearBinding(frame.Web, IsEnabledProperty);
        frame.Vm = null;
        _frame = null;
        if (_key != null && !frame.Dead) WebFramePool.Park(_key, frame);
        else WebFramePool.Release(frame);
        _key = null;
    }
}
