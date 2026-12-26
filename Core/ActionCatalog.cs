using System;
using System.Collections.Generic;
using System.Linq;

namespace StreamDak;

/// <summary>Une entrée du catalogue : un bouton prêt à poser, avec ses actions pré-remplies.</summary>
public sealed record CatalogAction(
    string Id, string Category, string Name, string Description, string Icon, string Color,
    DeckAction[] Actions, string? Note = null, bool IsFolder = false, string Keywords = "", string? Label = null, string? Widget = null, string? WidgetUrl = null,
    IReadOnlyDictionary<string, string>? WidgetOptions = null, int Cols = 0, int Rows = 0)
{
    /// <summary>Titre du bouton créé (par défaut le nom ; « {time} » pour l'horloge).</summary>
    public string ButtonLabel => Label ?? Name;

    /// <summary>Bouton neuf (copie indépendante du catalogue).</summary>
    public DeckButton CreateButton()
    {
        if (IsFolder) return DeckDocument.NewFolder(Name);
        if (WidgetTypes.Find(Widget) is { } widget)
        {
            var button = new DeckButton { Label = ButtonLabel, Icon = Icon, Color = Color, Widget = widget.Id, ColSpan = widget.Cols, RowSpan = widget.Rows };
            if (WidgetUrl != null) button.SetOption(WidgetOptionKeys.Url, WidgetUrl);   // page prête à l'emploi : adresse déjà renseignée
            if (WidgetOptions != null) foreach (var (key, value) in WidgetOptions) button.SetOption(key, value);   // réglages prêts (canal Sonar, forme)
            if (Cols > 0) button.ColSpan = Cols;
            if (Rows > 0) button.RowSpan = Rows;
            return button;
        }
        return new DeckButton
        {
            Label = ButtonLabel, Icon = Icon, Color = Color,
            Actions = Actions.Select(a => new DeckAction { Type = a.Type, Value = a.Value, Args = a.Args }).ToList(),
        };
    }
}

/// <summary>Catalogue d'actions façon Stream Deck : catégories, recherche, favoris. Les identifiants sont stables (stockés dans la config).</summary>
public static class ActionCatalog
{
    /// <summary>Catégorie : raccourcis de Windows.</summary>
    public static string SystemCategory => Loc.T("Système");
    /// <summary>Catégorie : lancement et mise au premier plan de programmes.</summary>
    public static string Apps => Loc.T("Applications");
    /// <summary>Catégorie : touches multimédia.</summary>
    public static string Multimedia => Loc.T("Multimédia");
    /// <summary>Catégorie : son et micro.</summary>
    public static string Audio => Loc.T("Audio");
    /// <summary>Catégorie : combinaisons de touches courantes.</summary>
    public static string Keyboard => Loc.T("Raccourcis clavier");
    /// <summary>Catégorie : sites web.</summary>
    public static string Web => Loc.T("Sites web");
    /// <summary>Catégorie : scripts, enchaînements, requêtes web et minuteurs.</summary>
    public static string Automation => Loc.T("Automatisation");
    /// <summary>Catégorie : changement de page et de profil.</summary>
    public static string Navigation => Loc.T("Profils et navigation");
    /// <summary>Catégorie : widgets (horloge, agenda, page web), qui affichent une information au lieu de lancer une action.</summary>
    public static string Widgets => Loc.T("Widgets");

    static readonly string[] BuiltInCategories = { Widgets, SystemCategory, Apps, AppShortcutPresets.Category, Multimedia, Audio, Keyboard, Web, Automation, Navigation };
    static readonly object Gate = new();
    static readonly List<string> ExtraCategories = new();
    static readonly Dictionary<string, CatalogAction> Extra = new();

    /// <summary>Catégories dans l'ordre d'affichage du catalogue : celles de StreamDak, puis une par intégration enregistrée.</summary>
    public static IReadOnlyList<string> Categories { get { lock (Gate) return BuiltInCategories.Concat(ExtraCategories).ToList(); } }

    /// <summary>Icône Fluent de chaque catégorie (titre de section du catalogue).</summary>
    public static readonly Dictionary<string, string> CategoryIcons = new(StringComparer.Ordinal)
    {
        [SystemCategory] = "Desktop24", [Apps] = "Apps24", [Multimedia] = "Play24", [Audio] = "Speaker224",
        [Widgets] = "Board24", [Keyboard] = "Keyboard24", [Web] = "Globe24", [Automation] = "Flash24", [Navigation] = "Navigation24", [AppShortcutPresets.Category] = AppShortcutPresets.CategoryIcon,
    };

    static DeckAction A(string type, string value, string? args = null) => new() { Type = type, Value = value, Args = args };

    // Ramène Chrome au premier plan (le lance s'il est fermé), laisse 150 ms à Windows, puis envoie le raccourci
    static DeckAction[] InChrome(string hotkey) => new[]
    {
        A(ActionTypes.Focus, "chrome", "chrome.exe"), A(ActionTypes.Delay, "150"), A(ActionTypes.Hotkey, hotkey),
    };

    static CatalogAction C(string id, string cat, string name, string desc, string icon, string color, DeckAction[] actions,
        string? note = null, string keywords = "") => new(id, cat, name, desc, icon, color, actions, note, false, keywords);

    /// <summary>Toutes les actions prêtes à l'emploi, dans l'ordre d'affichage : celles de StreamDak, puis celles des intégrations.</summary>
    public static IReadOnlyList<CatalogAction> All { get { lock (Gate) return BuiltIn.Concat(Extra.Values).ToList(); } }

    /// <summary>
    /// Ajoute les actions d'une intégration dans leur propre catégorie. Idempotent : un identifiant déjà enregistré est remplacé.
    /// Appelé au démarrage par la racine de composition.
    /// </summary>
    public static void Register(string category, string icon, IEnumerable<CatalogAction> actions)
    {
        lock (Gate)
        {
            if (!BuiltInCategories.Contains(category) && !ExtraCategories.Contains(category)) ExtraCategories.Add(category);
            CategoryIcons[category] = icon;
            foreach (var a in actions) Extra[a.Id] = a;
        }
    }

    static readonly CatalogAction[] CoreEntries = new[]
    {
        // --- Système ---
        C("sys.desktop", SystemCategory, Loc.T("Bureau"), Loc.T("Affiche ou masque le bureau (Win+D)."), "Desktop24", "#2563EB", new[] { A(ActionTypes.Hotkey, "win+d") }),
        C("sys.explorer", SystemCategory, Loc.T("Explorateur"), Loc.T("Ouvre l'Explorateur de fichiers (Win+E)."), "Folder24", "#334155", new[] { A(ActionTypes.Hotkey, "win+e") }, null, "fichiers"),
        C("sys.taskmgr", SystemCategory, Loc.T("Gestionnaire des tâches"), Loc.T("Ouvre le Gestionnaire des tâches (Ctrl+Maj+Échap)."), "DataBarVertical24", "#2563EB", new[] { A(ActionTypes.Hotkey, "ctrl+shift+esc") }, null, "processus"),
        C("sys.snip", SystemCategory, Loc.T("Capture d'écran"), Loc.T("Outil de capture (Win+Maj+S)."), "Cut24", "#2563EB", new[] { A(ActionTypes.Hotkey, "win+shift+s") }, null, "screenshot"),
        // Win+L simulé ne verrouille pas (Windows réserve cette combinaison au clavier physique) : LockWorkStation, l'API documentée
        C("sys.lock", SystemCategory, Loc.T("Verrouiller la session"), Loc.T("Verrouille Windows (comme Win+L)."), "LockClosed24", "#BE123C",
            new[] { A(ActionTypes.Launch, "rundll32.exe", "user32.dll,LockWorkStation") }, null, Loc.T("verrou écran")),
        C("sys.run", SystemCategory, Loc.T("Exécuter"), Loc.T("Ouvre la boîte Exécuter (Win+R)."), "Rocket24", "#334155", new[] { A(ActionTypes.Hotkey, "win+r") }),
        C("sys.settings", SystemCategory, Loc.T("Paramètres Windows"), Loc.T("Ouvre les Paramètres (Win+I)."), "Settings24", "#334155", new[] { A(ActionTypes.Hotkey, "win+i") }),
        C("sys.search", SystemCategory, Loc.T("Recherche Windows"), Loc.T("Ouvre la recherche (Win+S)."), "Search24", "#334155", new[] { A(ActionTypes.Hotkey, "win+s") }),
        C("sys.switch", SystemCategory, Loc.T("Changer de fenêtre"), "Alt+Tab.", "Window24", "#334155", new[] { A(ActionTypes.Hotkey, "alt+tab") }, null, "alt tab"),
        // Outils d'administration de Windows (consoles .msc et panneaux .cpl, ouverts par Windows lui-même)
        C("sys.sound", SystemCategory, Loc.T("Son : périphériques"), Loc.T("Ouvre le panneau Son : choisir la sortie et le micro par défaut, leurs niveaux."), "Speaker224", "#C2410C",
            new[] { A(ActionTypes.Launch, "mmsys.cpl") }, Loc.T("Windows n'offre pas d'API publique pour changer le périphérique par défaut : ce panneau est la voie prise en charge."), Loc.T("audio casque micro défaut")),
        C("sys.devmgmt", SystemCategory, Loc.T("Gestionnaire de périphériques"), Loc.T("Pilotes et matériel."), "DeveloperBoard24", "#475569", new[] { A(ActionTypes.Launch, "devmgmt.msc") }, null, Loc.T("pilotes matériel")),
        C("sys.services", SystemCategory, Loc.T("Services"), Loc.T("Démarrer, arrêter, configurer les services Windows."), "Settings24", "#475569", new[] { A(ActionTypes.Launch, "services.msc") }, null, "admin"),
        C("sys.events", SystemCategory, Loc.T("Observateur d'événements"), Loc.T("Journaux de Windows et des applications."), "DocumentText24", "#475569", new[] { A(ActionTypes.Launch, "eventvwr.msc") }, null, Loc.T("journal logs admin")),
        C("sys.compmgmt", SystemCategory, Loc.T("Gestion de l'ordinateur"), Loc.T("Disques, utilisateurs, services, journaux."), "Desktop24", "#475569", new[] { A(ActionTypes.Launch, "compmgmt.msc") }, null, "admin"),
        C("sys.disks", SystemCategory, Loc.T("Gestion des disques"), Loc.T("Partitions et volumes."), "Storage24", "#475569", new[] { A(ActionTypes.Launch, "diskmgmt.msc") }, null, "partition volume"),
        C("sys.network", SystemCategory, Loc.T("Connexions réseau"), Loc.T("Cartes réseau et leurs réglages."), "Router24", "#475569", new[] { A(ActionTypes.Launch, "ncpa.cpl") }, null, "ethernet wifi ip"),
        C("sys.tasks", SystemCategory, Loc.T("Planificateur de tâches"), Loc.T("Tâches planifiées de Windows."), "CalendarClock24", "#475569", new[] { A(ActionTypes.Launch, "taskschd.msc") }, null, "admin"),
        C("sys.resmon", SystemCategory, Loc.T("Moniteur de ressources"), Loc.T("Processeur, mémoire, disque et réseau par processus."), "DataUsage24", "#475569", new[] { A(ActionTypes.Launch, "resmon.exe") }, null, "performances"),
        C("sys.msinfo", SystemCategory, Loc.T("Informations système"), Loc.T("Matériel, pilotes et version de Windows."), "Info24", "#475569", new[] { A(ActionTypes.Launch, "msinfo32.exe") }, null, Loc.T("matériel version")),
        new("sys.clock", SystemCategory, Loc.T("Horloge"), Loc.T("Affiche l'heure en direct."), "Clock24", "#334155", Array.Empty<DeckAction>(),
            Loc.T("Le titre « {time} » affiche l'heure ; « {time:HH:mm:ss} » ajoute les secondes. Ces modèles marchent dans n'importe quel titre."),
            false, Loc.T("heure temps"), "{time}"),
        new("sys.date", SystemCategory, Loc.T("Date"), Loc.T("Affiche la date du jour."), "CalendarLtr24", "#334155", Array.Empty<DeckAction>(),
            Loc.T("Le titre « {date:dddd d MMMM} » affiche par exemple « lundi 19 octobre » (formats de date .NET)."), false, Loc.T("jour calendrier"), Loc.T("{date:dddd d MMMM}")),

        // --- Applications ---
        C("app.launch", Apps, Loc.T("Ouvrir un programme"), Loc.T("Lance un programme ou un dossier de ton choix."), "Rocket24", "#7C3AED", new[] { A(ActionTypes.Launch, "") }),
        C("app.focus", Apps, Loc.T("Fenêtre au premier plan"), Loc.T("Ramène une fenêtre au premier plan (et lance le programme si besoin)."), "Window24", "#7C3AED", new[] { A(ActionTypes.Focus, "") }),
        C("app.notepad", Apps, Loc.T("Bloc-notes"), Loc.T("Lance le Bloc-notes."), "Notepad24", "#334155", new[] { A(ActionTypes.Launch, "notepad.exe") }),
        C("app.calc", Apps, Loc.T("Calculatrice"), Loc.T("Lance la Calculatrice."), "Calculator24", "#334155", new[] { A(ActionTypes.Launch, "calc.exe") }),
        C("chrome.focus", Apps, "Chrome", Loc.T("Ramène Chrome au premier plan, ou le lance s'il est fermé."), "Globe24", "#2563EB",
            new[] { A(ActionTypes.Focus, "chrome", "chrome.exe") }, Loc.T("Ramène Chrome au premier plan, ou le lance s'il est fermé."), Loc.T("navigateur google")),
        C("chrome.newtab", Apps, Loc.T("Chrome : nouvel onglet"), Loc.T("Ctrl+T dans Chrome."), "Add24", "#2563EB", InChrome("ctrl+t")),
        C("chrome.reopen", Apps, Loc.T("Chrome : rouvrir l'onglet"), Loc.T("Ctrl+Maj+T dans Chrome."), "ArrowUndo24", "#2563EB", InChrome("ctrl+shift+t")),
        C("chrome.close", Apps, Loc.T("Chrome : fermer l'onglet"), Loc.T("Ctrl+W dans Chrome."), "Dismiss24", "#BE123C", InChrome("ctrl+w")),
        C("chrome.next", Apps, Loc.T("Chrome : onglet suivant"), Loc.T("Ctrl+Tab dans Chrome."), "ArrowRight24", "#334155", InChrome("ctrl+tab")),
        C("chrome.prev", Apps, Loc.T("Chrome : onglet précédent"), Loc.T("Ctrl+Maj+Tab dans Chrome."), "ArrowLeft24", "#334155", InChrome("ctrl+shift+tab")),
        C("chrome.reload", Apps, Loc.T("Chrome : actualiser"), Loc.T("Ctrl+R dans Chrome."), "ArrowSync24", "#334155", InChrome("ctrl+r")),
        C("chrome.private", Apps, Loc.T("Chrome : navigation privée"), Loc.T("Ctrl+Maj+N dans Chrome."), "Eye24", "#7C3AED", InChrome("ctrl+shift+n")),
        C("3cx.focus", Apps, "3CX", Loc.T("Ramène 3CX au premier plan."), "Call24", "#047857", new[] { A(ActionTypes.Focus, "3CX", "") },
            Loc.T("Recherche « 3CX » dans le titre de la fenêtre. Pour le lancer s'il est fermé, indique son chemin dans « Si absente, lancer »."), Loc.T("téléphone")),
        C("3cx.call", Apps, Loc.T("3CX : appeler"), Loc.T("Compose un numéro (lien tel:)."), "Call24", "#047857", new[] { A(ActionTypes.Url, "tel:+33") },
            Loc.T("Remplace +33 par le numéro à appeler. Fonctionne si 3CX est l'application d'appel par défaut de Windows (Paramètres › Applications par défaut › TEL).")),
        C("3cx.hotkey", Apps, Loc.T("3CX : raccourci"), Loc.T("Ramène 3CX au premier plan puis envoie un raccourci."), "Headphones24", "#047857",
            new[] { A(ActionTypes.Focus, "3CX", ""), A(ActionTypes.Delay, "150"), A(ActionTypes.Hotkey, "") },
            Loc.T("Saisis dans « Combinaison » le raccourci de ta version de 3CX (décrocher, raccrocher, couper le micro…).")),
        C("keeper.vault", Apps, Loc.T("Keeper : coffre web"), Loc.T("Ouvre le coffre Keeper dans le navigateur."), "LockClosed24", "#7C3AED",
            new[] { A(ActionTypes.Url, "https://keepersecurity.com/vault") },
            Loc.T("Si ton compte est en Europe, remplace keepersecurity.com par keepersecurity.eu."), Loc.T("mot de passe")),
        C("keeper.fill", Apps, Loc.T("Keeper : remplir"), Loc.T("Envoie le raccourci de l'extension Keeper à Chrome."), "Key24", "#7C3AED",
            new[] { A(ActionTypes.Focus, "chrome", "chrome.exe"), A(ActionTypes.Delay, "150"), A(ActionTypes.Hotkey, "") },
            Loc.T("Définis d'abord le raccourci de l'extension Keeper dans chrome://extensions/shortcuts, puis saisis-le dans « Combinaison ». Ne stocke jamais de mot de passe dans un bouton : il serait écrit en clair dans la configuration.")),
        C("keeper.app", Apps, Loc.T("Keeper : application"), Loc.T("Ramène l'application Keeper au premier plan."), "Key24", "#7C3AED", new[] { A(ActionTypes.Focus, "Keeper", "") }),

        // --- Multimédia ---
        C("media.playpause", Multimedia, Loc.T("Lecture / Pause"), Loc.T("Touche média Lecture/Pause."), "Play24", "#047857", new[] { A(ActionTypes.Media, "playpause") }),
        C("media.prev", Multimedia, Loc.T("Précédent"), Loc.T("Piste précédente."), "Previous24", "#334155", new[] { A(ActionTypes.Media, "prev") }),
        C("media.next", Multimedia, Loc.T("Suivant"), Loc.T("Piste suivante."), "Next24", "#334155", new[] { A(ActionTypes.Media, "next") }),
        C("media.stop", Multimedia, Loc.T("Stop"), Loc.T("Arrête la lecture."), "Stop24", "#334155", new[] { A(ActionTypes.Media, "stop") }),

        // --- Audio ---
        C("audio.mute", Audio, Loc.T("Muet"), Loc.T("Coupe ou rétablit le son."), "SpeakerMute24", "#BE123C", new[] { A(ActionTypes.Media, "mute") }),
        C("audio.down", Audio, Loc.T("Volume -"), Loc.T("Baisse le volume."), "Speaker124", "#334155", new[] { A(ActionTypes.Media, "voldown") }),
        C("audio.up", Audio, Loc.T("Volume +"), Loc.T("Augmente le volume."), "Speaker224", "#334155", new[] { A(ActionTypes.Media, "volup") }),
        C("audio.mic", Audio, Loc.T("Micro"), Loc.T("Coupe ou rétablit le micro par défaut."), "Mic24", "#BE123C", new[] { A(ActionTypes.Audio, "mic-toggle") },
            Loc.T("Agit sur le micro de communication par défaut de Windows ; l'état s'affiche dans la barre du deck."), Loc.T("microphone muet visio")),
        C("audio.level", Audio, Loc.T("Volume 50 %"), Loc.T("Règle le volume de sortie à un niveau précis."), "Speaker224", "#334155", new[] { A(ActionTypes.Audio, "volume", "50") },
            Loc.T("Change le niveau dans « Volume (0 à 100) »."), Loc.T("niveau son")),

        C("audio.device.mute", Audio, Loc.T("Micro ou sortie d'une carte son"), Loc.T("Coupe ou rétablit un périphérique audio choisi par son nom (micro Focusrite, casque Arctis…), même s'il n'est pas celui par défaut."),
            "Mic24", "#BE123C", new[] { A(ActionTypes.AudioDevice, "toggle", "capture:Focusrite") },
            Loc.T("Remplace « Focusrite » par une partie du nom du périphérique (« capture: » pour un micro, « render: » pour une sortie). Le choix « Lister les périphériques » affiche les noms."), "focusrite scarlett arctis interface"),
        C("audio.device.level", Audio, Loc.T("Volume d'un périphérique"), Loc.T("Règle le volume d'un périphérique audio choisi par son nom, sans changer le périphérique par défaut."),
            "Speaker224", "#334155", new[] { A(ActionTypes.AudioDevice, "volume", "render:Arctis=50") },
            Loc.T("« nom=niveau » : 0 à 100, ou +5 / -5 pour ajuster."), Loc.T("niveau casque arctis focusrite")),

        // --- Raccourcis clavier ---
        C("key.hotkey", Keyboard, Loc.T("Raccourci clavier"), Loc.T("Envoie une combinaison de touches."), "Keyboard24", "#334155", new[] { A(ActionTypes.Hotkey, "") }),
        C("key.text", Keyboard, Loc.T("Saisie de texte"), Loc.T("Tape un texte dans l'application active."), "TextT24", "#334155", new[] { A(ActionTypes.Text, "") }),
        C("key.copy", Keyboard, Loc.T("Copier"), HotkeyConflicts.Display("ctrl+c") + ".", "Copy24", "#334155", new[] { A(ActionTypes.Hotkey, "ctrl+c") }),
        C("key.paste", Keyboard, Loc.T("Coller"), HotkeyConflicts.Display("ctrl+v") + ".", "ClipboardPaste24", "#334155", new[] { A(ActionTypes.Hotkey, "ctrl+v") }),
        C("key.cut", Keyboard, Loc.T("Couper"), HotkeyConflicts.Display("ctrl+x") + ".", "Cut24", "#334155", new[] { A(ActionTypes.Hotkey, "ctrl+x") }),
        C("key.undo", Keyboard, Loc.T("Annuler"), HotkeyConflicts.Display("ctrl+z") + ".", "ArrowUndo24", "#334155", new[] { A(ActionTypes.Hotkey, "ctrl+z") }),
        C("key.redo", Keyboard, Loc.T("Rétablir"), HotkeyConflicts.Display("ctrl+y") + ".", "ArrowRedo24", "#334155", new[] { A(ActionTypes.Hotkey, "ctrl+y") }),
        C("key.save", Keyboard, Loc.T("Enregistrer"), HotkeyConflicts.Display("ctrl+s") + ".", "Save24", "#334155", new[] { A(ActionTypes.Hotkey, "ctrl+s") }),

        // --- Sites web ---
        C("web.url", Web, Loc.T("Ouvrir un site web"), Loc.T("Ouvre l'adresse de ton choix dans le navigateur par défaut."), "Link24", "#2563EB", new[] { A(ActionTypes.Url, "https://") }),
        C("web.google", Web, "Google", "google.com", "Search24", "#2563EB", new[] { A(ActionTypes.Url, "https://www.google.com") }),
        C("web.gmail", Web, "Gmail", "mail.google.com", "Mail24", "#BE123C", new[] { A(ActionTypes.Url, "https://mail.google.com") }),
        C("web.drive", Web, "Drive", "drive.google.com", "Folder24", "#047857", new[] { A(ActionTypes.Url, "https://drive.google.com") }),
        C("web.calendar", Web, Loc.T("Agenda"), "calendar.google.com", "CalendarLtr24", "#2563EB", new[] { A(ActionTypes.Url, "https://calendar.google.com") }),
        C("web.meet", Web, "Meet", "meet.google.com", "Video24", "#047857", new[] { A(ActionTypes.Url, "https://meet.google.com") }),
        C("web.docs", Web, "Docs", "docs.google.com", "Document24", "#2563EB", new[] { A(ActionTypes.Url, "https://docs.google.com") }),
        C("web.maps", Web, "Maps", "maps.google.com", "Map24", "#B45309", new[] { A(ActionTypes.Url, "https://maps.google.com") }),

        // --- Automatisation ---
        C("auto.script", Automation, Loc.T("Script PowerShell"), Loc.T("Exécute une commande PowerShell ou un fichier .ps1 / .bat / .cmd."), "Flash24", "#7C3AED", new[] { A(ActionTypes.Script, "") }),
        C("auto.multi", Automation, Loc.T("Multi-actions"), Loc.T("Enchaîne plusieurs étapes : programme, pause, raccourci, lien…"), "Layer24", "#7C3AED",
            new[] { A(ActionTypes.Launch, ""), A(ActionTypes.Delay, "500"), A(ActionTypes.Hotkey, "") }, Loc.T("Ajoute, réordonne et supprime les étapes dans le panneau de propriétés."), Loc.T("macro séquence")),
        C("auto.delay", Automation, Loc.T("Pause"), Loc.T("Attend avant l'étape suivante (à utiliser dans un enchaînement)."), "Timer24", "#334155", new[] { A(ActionTypes.Delay, "500") }),
        C("auto.webhook", Automation, Loc.T("Requête web"), Loc.T("Appelle une adresse (webhook, domotique, API) : GET, ou POST avec un corps."), "Send24", "#7C3AED",
            new[] { A(ActionTypes.Http, "https://") }, Loc.T("Le corps (facultatif) est envoyé en JSON s'il commence par { ou [. Délai maximal : 10 secondes."), Loc.T("webhook api http post domotique")),
        C("auto.timer", Automation, Loc.T("Minuteur"), Loc.T("Compte à rebours affiché sur le bouton ; toucher à nouveau l'arrête."), "Timer24", "#B45309",
            new[] { A(ActionTypes.Timer, "300") }, Loc.T("Durée en secondes (300 = 5 minutes). Un son et un message signalent la fin."), Loc.T("compte à rebours")),
        C("auto.stopwatch", Automation, Loc.T("Chronomètre"), Loc.T("Compte le temps écoulé sur le bouton ; toucher à nouveau l'arrête et affiche le temps mesuré."), "Timer24", "#0F766E",
            new[] { A(ActionTypes.Timer, "0") }, Loc.T("Un minuteur de durée 0 est un chronomètre."), Loc.T("chrono temps écoulé")),
        // Développeur et IT : le programme et ses arguments sont transmis tels quels (aucune ligne de commande assemblée), %VARIABLES% développées
        C("dev.terminal", Automation, Loc.T("Terminal dans un dossier"), Loc.T("Ouvre Windows Terminal dans le dossier choisi."), "WindowConsole20", "#1F2937",
            new[] { A(ActionTypes.Launch, "wt.exe", "-d \"%USERPROFILE%\"") }, Loc.T("Change le dossier après -d. Windows Terminal est fourni avec Windows 11."), "console powershell cmd"),
        C("dev.ssh", Automation, Loc.T("Connexion SSH"), Loc.T("Ouvre une session SSH dans Windows Terminal."), "Server24", "#1F2937",
            new[] { A(ActionTypes.Launch, "wt.exe", Loc.T("ssh utilisateur@serveur")) }, Loc.T("Remplace utilisateur@serveur (ou un hôte de ~/.ssh/config). Le mot de passe se tape dans le terminal : StreamDak ne l'enregistre pas."), Loc.T("serveur shell linux")),
        C("dev.vscode", Automation, Loc.T("Projet dans VS Code"), Loc.T("Ouvre un dossier de projet dans Visual Studio Code."), "Code24", "#2563EB",
            new[] { A(ActionTypes.Launch, "%LOCALAPPDATA%\\Programs\\Microsoft VS Code\\Code.exe", "\"%USERPROFILE%\\Projets\"") },
            Loc.T("Change le dossier du projet. Installation pour tous les utilisateurs : C:\\Program Files\\Microsoft VS Code\\Code.exe."), Loc.T("éditeur code développement")),

        // --- Profils et navigation ---
        new("nav.folder", Navigation, Loc.T("Dossier"), Loc.T("Regroupe des boutons dans une grille imbriquée."), "Folder24", "#B45309", Array.Empty<DeckAction>(), null, true, Loc.T("sous-dossier")),
        C("nav.page", Navigation, Loc.T("Aller à une page"), Loc.T("Affiche une autre page du profil."), "Document24", "#B45309", new[] { A(ActionTypes.Page, PageTargets.Home) }),
        C("nav.home", Navigation, Loc.T("Accueil"), Loc.T("Retourne à la première page."), "Home24", "#B45309", new[] { A(ActionTypes.Page, PageTargets.Home) }),
        C("nav.back", Navigation, Loc.T("Retour"), Loc.T("Retourne à la page précédente."), "ArrowLeft24", "#B45309", new[] { A(ActionTypes.Page, PageTargets.Back) }),
        C("nav.profile", Navigation, Loc.T("Changer de profil"), Loc.T("Affiche un autre profil sur le deck."), "PersonSwap24", "#7C3AED", new[] { A(ActionTypes.Profile, "") }),
    };

    static readonly CatalogAction[] WidgetEntries = WidgetTypes.All.Select(w => new CatalogAction("widget." + w.Id, Widgets, w.Name, w.Description, w.Icon, w.Color,
        Array.Empty<DeckAction>(), Loc.T("Un widget occupe plusieurs cases : les cases voisines doivent être vides. Taille réglable dans les propriétés."),
        false, Loc.T("widget affichage information"), null, w.Id)).ToArray();

    // Pages Google prêtes à l'emploi : le widget web avec l'adresse déjà renseignée (la connexion à Google se fait une fois dans le cadre)
    static CatalogAction GooglePage(string id, string name, string description, string icon, string color, string url) =>
        new("widget." + id, Widgets, name, description, icon, color, Array.Empty<DeckAction>(),
            Loc.T("S'affiche dans un cadre isolé : connecte-toi à Google une fois dans ce cadre (touche « Saisie au clavier » pour taper). Taille réglable."),
            false, "google widget web iframe " + id, null, WidgetTypes.Web, url);

    static readonly CatalogAction[] GoogleEntries =
    {
        GooglePage("gchat", "Google Chat", Loc.T("Google Chat dans un cadre du deck."), "Chat24", "#188038", "https://chat.google.com/"),
        GooglePage("gcalendar", Loc.T("Google Agenda (page web)"), Loc.T("L'agenda Google complet, en semaine."), "CalendarLtr24", "#1A73E8", "https://calendar.google.com/calendar/u/0/r/week"),
        GooglePage("gmail", "Gmail", Loc.T("Ta boîte de réception Gmail."), "Mail24", "#C5221F", "https://mail.google.com/mail/u/0/#inbox"),
    };

    static readonly IReadOnlyList<CatalogAction> BuiltIn = WidgetEntries.Concat(GoogleEntries).Concat(CoreEntries).Concat(AppShortcutPresets.Entries).ToList();

    static readonly Dictionary<string, CatalogAction> ById = BuiltIn.ToDictionary(a => a.Id);

    /// <summary>Action du catalogue d'après son identifiant stable (« sys.desktop »), ou null : les favoris et récents d'une ancienne version peuvent ne plus exister.</summary>
    public static CatalogAction? Find(string? id)
    {
        if (id == null) return null;
        if (ById.TryGetValue(id, out var a)) return a;
        lock (Gate) return Extra.GetValueOrDefault(id);
    }

    /// <summary>
    /// Recherche instantanée, triée par pertinence (<see cref="Rank"/>) : chaque mot doit figurer dans le nom, la description, la catégorie ou les
    /// mots-clés, sans accents ni casse, avec une faute de frappe tolérée sur les mots d'au moins 4 lettres (2 à partir de 8).
    /// </summary>
    public static IEnumerable<CatalogAction> Search(string? query, IEnumerable<CatalogAction>? source = null) => Rank(query, source);

    /// <summary>Texte replié d'une entrée, calculé une fois par entrée (pas à chaque frappe).</summary>
    sealed record Folded(string Name, string[] NameWords, string Hay, string[] HayWords);

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CatalogAction, Folded> FoldedCache = new();

    static Folded FoldedOf(CatalogAction a) => FoldedCache.GetValue(a, x =>
    {
        var name = Fold(x.Name);
        var hay = Fold($"{x.Name} {x.Description} {x.Category} {x.Keywords}");
        return new Folded(name, Words(name), hay, Words(hay));
    });

    static readonly char[] WordSeparators = new[] { ' ', '-', '\'', '’', '/', '.', ',', '(', ')', ':', '«', '»' };

    static string[] Words(string folded) => folded.Split(WordSeparators, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Entrées qui correspondent à <paramref name="query"/>, les plus pertinentes d'abord : mot exact du nom, début d'un mot du nom, nom, autre texte,
    /// puis mot à une faute près. À score égal, l'ordre du catalogue est gardé. Une requête vide rend tout, dans l'ordre du catalogue.
    /// </summary>
    public static IReadOnlyList<CatalogAction> Rank(string? query, IEnumerable<CatalogAction>? source = null)
    {
        source ??= All;
        var words = Words(Fold(query ?? ""));
        if (words.Length == 0) return source.ToList();
        var scored = new List<(CatalogAction Action, int Score, int Order)>();
        int order = 0;
        foreach (var a in source)
        {
            var f = FoldedOf(a);
            int total = 0;
            foreach (var w in words)
            {
                int score = WordScore(w, f);
                if (score == 0) { total = 0; break; }
                total += score;
            }
            if (total > 0) scored.Add((a, total, order));
            order++;
        }
        return scored.OrderByDescending(x => x.Score).ThenBy(x => x.Order).Select(x => x.Action).ToList();
    }

    /// <summary>
    /// Pertinence d'un mot de la requête pour une entrée (0 : absent) : mot exact du nom, début d'un mot du nom, nom, début d'un autre mot, autre texte,
    /// puis mot du nom à une faute près, enfin autre mot à une faute près (une faute dans le nom compte plus qu'une faute dans la description).
    /// </summary>
    static int WordScore(string w, Folded f)
    {
        if (f.NameWords.Contains(w)) return 12;
        if (f.NameWords.Any(n => n.StartsWith(w, StringComparison.Ordinal))) return 10;
        if (f.Name.Contains(w, StringComparison.Ordinal)) return 8;
        if (f.HayWords.Any(n => n.StartsWith(w, StringComparison.Ordinal))) return 6;
        if (f.Hay.Contains(w, StringComparison.Ordinal)) return 4;
        int tolerance = w.Length >= 8 ? 2 : w.Length >= 4 ? 1 : 0;
        if (tolerance == 0) return 0;
        bool Near(string n) => Math.Abs(n.Length - w.Length) <= tolerance && EditDistance(n, w, tolerance) <= tolerance;
        if (f.NameWords.Any(Near)) return 3;
        return f.HayWords.Any(Near) ? 1 : 0;
    }

    /// <summary>Distance d'édition (insertion, suppression, substitution, inversion de deux lettres voisines), arrêtée au-delà de <paramref name="max"/>.</summary>
    public static int EditDistance(string a, string b, int max = int.MaxValue)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            int rowMin = int.MaxValue;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int v = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) v = Math.Min(v, d[i - 2, j - 2] + 1);
                d[i, j] = v;
                rowMin = Math.Min(rowMin, v);
            }
            if (rowMin > max) return max + 1;
        }
        return d[a.Length, b.Length];
    }

    /// <summary>Texte sans accents ni majuscules, pour une recherche tolérante (« reseau » trouve « Réseau »).</summary>
    public static string Fold(string s)
    {
        var d = s.Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(d.Length);
        foreach (var c in d)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    /// <summary>Retrouve l'entrée du catalogue d'où vient un bouton (même libellé et mêmes actions), pour les infos et favoris.</summary>
    public static CatalogAction? Identify(DeckButton b) =>
        All.FirstOrDefault(a => a.IsFolder ? b.IsFolder
            : !b.IsFolder && a.ButtonLabel == b.Label && a.Actions.Length == b.Actions.Count
              && a.Actions.Zip(b.Actions, (x, y) => x.Type == y.Type).All(t => t));
}
