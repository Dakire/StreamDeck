# Architecture

StreamDak est une application **WPF / .NET 10**, en MVVM avec CommunityToolkit.Mvvm et WPF-UI (lepoco, licence MIT). Elle est
composée de **trois projets**, dont les frontières sont vérifiées par les tests (`ArchitectureTests`) :

| Projet | Cible | Contenu | Connaît |
|---|---|---|---|
| `Core/` (`StreamDak.Core`) | `net10.0` | Modèle, document annulable, configuration, moteur d'actions, interfaces de plateforme, journal (façade) | Rien d'autre : ni WPF, ni Windows, ni les autres projets |
| `Platform/Windows/` (`StreamDak.Platform.Windows`) | `net10.0-windows`, sans WPF | `SendInput`, fenêtres Win32, Core Audio (COM), registre. Seul `WindowsPlatform` (et `AutoStart`) est public | Core |
| `Integrations/<Nom>/` (un projet par connecteur) | `net10.0` (`net10.0-windows` pour le système Windows) | Un logiciel ou service piloté : commandes, valeurs d'état, connexion | Core |
| racine (`StreamDak`) | `net10.0-windows`, WPF | Fenêtres, ViewModels, services, composition (`AppHost`), API locale côté interface | Core, plateforme Windows et connecteurs |

```mermaid
flowchart TB
    subgraph App["StreamDak : application WPF"]
        subgraph Vues["Vues"]
            MW["MainWindow (deck)<br/>Win32 : NOACTIVATE, placement"]
            SW[SettingsWindow]
            TF[Controls/TileFace]
        end
        subgraph VM["ViewModels (reçoivent leurs dépendances par constructeur)"]
            MVM["MainViewModel<br/>navigation, exécution, tuiles"]
            EVM["EditorViewModel · PropertiesViewModel<br/>CatalogViewModel · ActionStepViewModel"]
            SVM[SettingsViewModel]
            LM["TileFaceData · LayoutMetrics"]
        end
        subgraph Services["Services (WPF)"]
            AH["AppHost : racine de composition<br/>conteneur d'injection, journal Serilog"]
            CP["ConfigPersistence<br/>sauvegarde auto, rechargement à chaud"]
            AP["AppearanceService · DisplayService · IAppWindows"]
            OT["IconStore · ProfilePackage · TransferService<br/>Notifier · Motion"]
        end
    end
    subgraph Core["StreamDak.Core (net10.0)"]
        DD["DeckDocument<br/>modifications annulables, presse-papiers"]
        CS["ConfigStore · ConfigNormalizer<br/>format, migration, sauvegardes"]
        AE["ActionEngine · ActionRegistry · Handlers/<br/>un gestionnaire par type d'action"]
        PI["Interfaces de plateforme<br/>SimulatedPlatform"]
        UT["ActionTypes · ActionCatalog · ActionValidator<br/>HotkeySyntax · IconNames · Displays · Log"]
    end
    subgraph Win["StreamDak.Platform.Windows (net10.0-windows)"]
        WP["WindowsPlatform (public)"]
        NI["NativeInput (SendInput)"]
        WF["WindowFocus (fenêtres)"]
        NA["NativeAudio (Core Audio)"]
    end
    Vues -- "liaisons, commandes" --> VM
    VM --> Services
    VM --> Core
    Services --> Core
    AH -. "construit" .-> CP & AP & AE
    PI -. "IKeyboardService, IAppLauncher,<br/>IWindowService, IAudioService" .-> WP
    WP --> NI & WF & NA
```

Les P/Invoke et le COM ne vivent que dans `Platform/Windows/` (internes) et `MainWindow.xaml.cs` (placement de la fenêtre).

## Composition et injection de dépendances

`AppHost.Build` est la racine de composition : elle construit un conteneur `Microsoft.Extensions.DependencyInjection` et
branche le journal Serilog. Les tests construisent **le même conteneur** en simulation, sur un dossier temporaire.

| Service | Rôle |
|---|---|
| `StartupResult`, `DeckDocument` | Configuration chargée au démarrage (fichier invalide mis de côté) et document unique |
| `PlatformServices` | Clavier, lancement, fenêtres, audio (défaut de Windows et périphériques par nom, `IAudioDevices`) : Windows, ou simulés avec `--simulate` |
| `ActionRegistry`, `ActionEngine` | Un `IActionHandler` du conteneur par type d'action ; le moteur exécute les étapes |
| `ConfigPersistence` | Sauvegarde 300 ms après la dernière modification, rechargement à chaud de `config.json` |
| `AppearanceService` | Thème, animations et style des icônes, appliqués à chaque changement des réglages |
| `DisplayService` | Écrans et écran cible du deck (la source `IDisplayService` est injectée) |
| `IAppWindows` | Éditeur et paramètres, une instance de chacun |
| `GridState`, `AppOptions` | Grille automatique du deck ; options de la ligne de commande |

Les fenêtres reçoivent l'`IServiceProvider` et construisent leur ViewModel avec elles-mêmes comme « shell »
(`ActivatorUtilities.CreateInstance`), car le ViewModel demande à la fenêtre ses boîtes de dialogue.

Restent statiques, par nature : `Notifier` (bus de messages), `Theme` et `Motion` (ressources globales de l'application
WPF), `ConfigStore` et `IconStore` (fichiers du dossier de configuration) et la façade `Log`. Aucune ne porte d'état
métier.

Libérer le conteneur (`App.OnExit`) enregistre les modifications en attente, arrête la surveillance de `config.json` et
interrompt les actions en cours.
## Intégrations, plugins et API locale

`IIntegration` (Core) décrit un connecteur : réglages, commandes, état de connexion, valeurs lisibles. `IntegrationManager` fait
vivre une boucle par intégration activée (connexion avec délai, reprise après 2, 4… 60 s, redémarrage si les réglages changent).
Une étape de bouton `{ Type = <id>, Value = <commande>, Args = <argument> }` est relayée par un gestionnaire générique,
`IntegrationAction`, sans nouveau format d'action (ADR 0011).

```mermaid
flowchart LR
    subgraph Core["StreamDak.Core"]
        IM["IntegrationManager<br/>boucle, reprise, secrets"]
        IA["IntegrationAction<br/>(type d'action = id)"]
        API["LocalApi · LocalApiServer<br/>canal nommé, utilisateur seul"]
        PL["PluginLoader<br/>un contexte par plugin"]
    end
    subgraph Conn["Integrations/*"]
        OBS[Obs] & HU[Hue] & EL[Elgato] & SYS[WindowsSystem] & TM[Teams] & TW[Twitch] & TS[Notion] & SN[Sonar]
    end
    PLG["plugins/Nom/Nom.dll<br/>(code local de confiance)"]
    Deck["Deck · MainViewModel"] -- "valeurs, voyants" --> IM
    Deck -- "exécute" --> IA --> IM
    IM --> Conn
    PL --> PLG --> IM
    Script["Script, autre outil"] -- "JSON par ligne" --> API --> Deck
```

Les valeurs publiées (`obs.scene`, `sys.cpu`) alimentent les titres `{obs.scene:repli}` et les voyants des touches ; seule la
tuile concernée est redessinée. Les secrets passent par `ISecretStore` (DPAPI), jamais par `config.json`. Les plugins et l'API
locale sont décrits dans `docs/plugins.md` et `docs/local-api.md` (ADR 0012).

## Responsabilités

| Domaine | Où | Notes |
|---|---|---|
| Modèle des profils | `Core/Models.cs` | `DeckConfig` › `Profiles` › `Pages` › `Buttons` (› `Children` pour les dossiers) › `Actions`. |
| Modifications | `Core/DeckDocument.cs` | Toute modification de contenu passe par lui (historique 100 niveaux, presse-papiers interne). |
| Persistance et migrations | `Core/ConfigStore.cs`, `Core/ConfigNormalizer.cs` | Écriture atomique (fichier temporaire + `File.Replace`), 15 sauvegardes, migration v1 → v2, réparation sans perte. |
| Moteur d'actions | `Core/Actions/ActionEngine.cs` | Séquence d'étapes, délai maximal par étape, annulation (`CancellationToken`, `CancelAll` à l'arrêt), résultat typé (`ActionResult`). |
| Répétitions et conditions | `Core/Actions/StepMacros.cs` | `StepRepeat` (bornes, pause, types non répétables) et `StepConditions` (liste fermée, phrase, validation, évaluation), partagés par le moteur, la validation et l'interface (ADR 0049). |
| Secrets de la configuration | `Core/ConfigSecrets.cs`, `Platform/Windows/DpapiSecretProtector.cs` | Valeurs des requêtes web chiffrées sur le disque, en clair en mémoire ; suspendu tant que `update.pending` existe (ADR 0050). |
| Raccourcis globaux | `Core/Hotkeys/GlobalHotkeyRegistry` | Accorde les enregistrements du système (`IHotkeyService`) avec la configuration et garde la raison de chaque refus, affichée dans l'onglet *Options*. Le deck (`MainViewModel.Hotkeys.cs`) ne fait qu'exécuter le bouton pressé et annoncer les refus. |
| Types d'action | `Core/Actions/Handlers/` | Une classe par type (`HotkeyAction`, `HttpAction`…) sur trois bases : synchrone, hors thread d'interface avec délai maximal, libre. L'identifiant est la clé stable de `config.json`. `ActionRegistry` refuse les doublons. |
| Intégrations système | `Core/Actions/Platform.cs` → `Platform/Windows/` | `IKeyboardService`, `IAppLauncher`, `IWindowService`, `IAudioService`. Les ViewModels et le moteur n'appellent jamais Win32 : le compilateur l'interdit (types internes). |
| Écrans | `Core/Displays.cs`, `Services/DisplayService.cs` | `DisplayResolver` (logique pure, testée) choisit l'écran ; `IDisplayService` fournit les écrans et signale les changements. Placement en pixels physiques dans `MainWindow.xaml.cs` (`SetWindowPos`). |
| Rendu des touches | `ViewModels/TileFaceData.cs`, `Controls/TileFace` | Le modèle ne connaît pas le rendu ; la variante (standard, média, navigation, affichage, image) est déduite du contenu. Image en icône : zone bornée par `Core/IconLayout`, décodée à la taille d'affichage (`IconStore.LoadForDisplay`, ADR 0036). |
| Repos du deck | `ViewModels/MainViewModel.Activity.cs`, `Services/SessionLock.cs` | Fenêtre réduite ou masquée, session verrouillée : minuteries, relevés et pages web s'arrêtent ; raccourcis, minuteurs lancés, badges et télécommande continuent (ADR 0052). |
| Gestes | `Services/TouchGestures.cs`, `Core/SwipeGesture.cs`, `Services/TapRecognizer.cs`, `MainWindow.Touch.cs`, `MainWindow.TouchSurface.cs` | `TouchGestures` reconnaît appui, appui long, déplacement et balayage sans fenêtre ; la fenêtre lit les messages, cherche l'élément sous le doigt et réalise les effets (`ITouchSurface`, ADR 0052). `MainWindow.HandleTouch` rejoue un geste dans les tests. Retour visuel dès la pose du doigt : `Behaviors/TouchPress` (le deck pose l'état « appuyé », WPF ne voit pas le toucher). |
| Thème | `Theme.cs`, `Themes/Tokens.xaml` | Palettes claire / sombre / AMOLED (contrastes des couleurs et des états testés), brushes `Deck*` publiées en `DynamicResource`, corps teinté des touches. Six tailles de police nommées (`FontSizeDisplay` … `FontSizeSmall`) : un test refuse toute autre taille en dur. |
| Identifiants du format | `Core/ActionTypes.cs` | `ActionTypes`, `PageTargets`, `AudioCommands` : clés stables de `config.json`, figées par un test. |
| Journal | `Core/Log.cs`, `Core/LogLevels.cs`, `Services/AppHost.cs` | Façade `Log` (Core) branchée sur Serilog ; `ILogger<T>` dans les services injectés. `streamdak.log` (1 Mo, 3 fichiers). Niveau réglable à chaud (`LoggingLevelSwitch`, clé `LogLevel`, variable prioritaire). Plantage : `Core/CrashReport.cs` (`crashes\`). |
| Notifications | `Services/Notifier.cs` | Toast de l'éditeur, message du deck (avec bouton *Annuler* ou *Modifier*). |
| Création rapide | `Core/QuickCreate.cs`, `ViewModels/MainViewModel.TileMenu.cs`, `ViewModels/DeckDialogViewModel.cs` | Modèles, classement des suggestions, menu des cases, panneau de saisie. Une écriture = `DeckDocument.AddButton(s)` (ADR 0014). |
| Sélection multiple | `ViewModels/EditorViewModel.MultiSelect.cs`, `Core/DeckDocument.cs` | Mode *Sélectionner* ou Ctrl / Maj + clic ; `ClearButtons`, `RecolorButtons`, `MoveButtonsTo`, `CopyButtons`, `DuplicateButtons` : une étape d'annulation chacune (ADR 0040). |
| Bascules à deux états | `Core/ToggleStates.cs` | `ToggleStates.Effective` (aspect et actions de l'état B), `IsAlternate` (valeur d'intégration suivie ou état mémorisé), `ToggleStateStore` (`state.json`, hors configuration et historique) (ADR 0042). |
| Sauvegardes | `Core/ConfigDiff.cs`, `ViewModels/SettingsViewModel.cs` | Différences par place avant une restauration, aperçu de la première page dans la fenêtre des paramètres. |
| Export | `Core/ExportRedactor.cs`, `Services/ProfilePackage.cs` | Secrets des requêtes web masqués dans la copie exportée (`A_RESSAISIR`), signalés à l'import, refusés à l'exécution. |
| Mise à jour | `Services/UpdateService.cs`, `Services/UpdateApplier.cs` | Script fixe : sauvegarde, installateur silencieux (`/MERGETASKS`), premier démarrage surveillé (`update.pending`), retour arrière et version ignorée (ADR 0038). |
| Télécommande | `Core/Remote/`, `Services/RemoteService.cs`, `Services/RemoteDeck.cs`, `ViewModels/MainViewModel.Remote.cs` | Serveur HTTPS du réseau local, éteint par défaut (ADR 0045) : appairage et certificats (`RemoteAccess`, `RemoteIdentity`), page web incorporée (`Core/Remote/Web`), vue du deck et liste fermée de demandes. |
| Glisser-déposer | `Core/DroppedItem.cs`, `Services/DropPayload.cs`, `MainWindow.Drop.cs`, `ViewModels/MainViewModel.Drop.cs` | Classe un chemin ou une adresse (Core, pur), lit l'objet OLE et l'icône (application), crée les boutons dans les cases libres. |

## Exécution d'un bouton

```mermaid
sequenceDiagram
    actor U as Utilisateur
    participant T as Tuile (DeckTileViewModel)
    participant M as MainViewModel
    participant E as ActionEngine
    participant H as IActionHandler
    participant P as Plateforme (Windows ou simulée)
    U->>T: toucher (la fenêtre ne prend pas le focus)
    T->>M: RunTileAsync
    M->>E: RunAsync(bouton, navigateur)
    loop chaque étape, délai maximal par étape
        E->>H: ExecuteAsync(action, contexte, annulation)
        H->>P: SendHotkey / Open / Activate / SetMute…
        P-->>H: fait ou exception
        H-->>E: message facultatif
    end
    E-->>M: ActionResult (réussi, échec, délai dépassé, annulé)
    alt plus de 250 ms
        M->>T: RunState = Running (anneau)
    end
    M->>T: RunState = Success ou Error
    M->>M: message d'état, journal si échec
```

1. `DeckTileViewModel.Click` → `MainViewModel.RunTileAsync` (thread d'interface).
2. `ActionEngine.RunAsync(bouton, navigateur)` copie la liste d'étapes et les exécute dans l'ordre :
   - les étapes rapides (clavier, navigation) tournent sur place ;
   - le lancement de programmes passe sur le pool de threads, avec délai maximal ;
   - les requêtes HTTP sont asynchrones ;
   - les pauses et minuteurs sont annulables.
3. Si l'exécution dure plus de 250 ms, la tuile affiche un anneau. Le résultat s'affiche ensuite (coche ou alerte) et le message éventuel apparaît en toast. Les échecs sont journalisés.
4. Seule la tuile concernée change (`Face`, `RunState`) : la grille n'est pas reconstruite.

## Mise à jour de la grille du deck

`MainViewModel.BuildTiles` réconcilie les cases une à une. L'identité d'une case est formée par :
- son type (bouton, case vide, case « + », case « retour ») ;
- son emplacement et son index ;
- l'instance du bouton, son titre, le fait d'être un dossier ;
- le mode édition.

Tant que cette identité ne change pas, la tuile existante est gardée et seule sa face est recalculée. Une modification
faite dans l'éditeur ne régénère donc que les cases touchées. Mesure hors écran, 32 touches : 135 ms → 12 ms par
modification. Un changement de thème recrée toutes les tuiles.

Changement de page, de sous-page ou de dossier : une touche, une case vide ou une case « + » d'une seule cellule est **réutilisée** pour la même
case de la nouvelle vue (`DeckTileViewModel.Rebind`) ; seuls son bouton et sa face changent, le conteneur WPF reste en place. Les commandes des
tuiles ne capturent pas leur case : elles la retrouvent à l'appui (`TryGetSlot`). Une tuile qui affiche un retour d'exécution, soulevée ou glissée
n'est jamais réutilisée. Les widgets sont recréés. Les onglets de pages ne sont recréés que si la liste des pages ou un badge change ; sinon seul
l'onglet actif change (`TabViewModel.IsActive`). Mesure : `BenchmarkTests.DeckNavigationBenchmark` (variable `STREAMDAK_BENCH`).

## Widgets

Un widget est un `DeckButton` avec `Widget` (horloge, agenda, web) et une emprise `ColSpan` × `RowSpan` (`Core/Widgets.cs`, ADR 0017).
`MainViewModel.BuildTiles` pose une tuile par case non recouverte et y inscrit sa place (`PlacedTile` : case, emprise) ; `TileGridPanel`
(remplace `UniformGrid`) la lit. Hors édition, un widget est un `WidgetTileViewModel` (`ClockWidgetViewModel`, `AgendaWidgetViewModel`,
`WebWidgetViewModel`) ; en édition c'est une touche sélectionnable. L'agenda vient des valeurs de l'intégration Google (`CalendarFeed`,
`AgendaFormatter` dans Core) ; la page web est un `WebWidgetView` (WebView2 isolé) masqué sous les menus et boîtes de dialogue. Le cadre est rendu par composition
(`Controls/DeckWebView`) : sans fenêtre Win32 sous le doigt, le deck reçoit le toucher et le transmet à la page en interaction (`MainWindow.RouteToWebFrame`, ADR 0036).
Aucune fenêtre WebView2 ne s'ouvre (ADR 0041) : boîtes JavaScript et identifiants passent par `WebWidgetViewModel.DialogRequested` (le dialogue du deck,
trois boîtes par minute), un lien vers un programme est refusé sauf liste fermée confirmée dans le deck (`Core/WebPagePolicy.cs`), les iframes suivent le
filtre http/https. Les sessions cachées des badges (`WebNotificationWatcher`) refusent tout cela sans rien afficher.

### Widgets de données (`IWidget`, ADR 0019)

`Core/Widgets/` : `IWidget` (description `WidgetInfo` + `ReadAsync`), `WidgetRegistry` (retrouve un widget par identifiant, calcule l'intervalle
de rafraîchissement), `WidgetFormat` (mise en forme, lecture de réglages, GET JSON borné) et les sept widgets (`DiskWidget`, `NetworkWidget`,
`PingWidget`, `ServiceStatusWidget`, `WeatherWidget`, `NextEventWidget`, `CounterWidget`). Côté application, `DataWidgetViewModel` porte la
boucle de relevé d'une tuile. `MainViewModel` la crée avec la page ; `LiveWidgetTracker` la démarre, la suspend quand le deck est masqué et la libère quand la page
change. Il suit de la même façon les niveaux audio et les mélangeurs (tout `ILiveWidget`).

```mermaid
flowchart LR
    DI["AppHost : IWidget (DI)"] --> REG[WidgetRegistry]
    REG --> MVM["MainViewModel.CreateDataWidget"]
    MVM --> TILE["DataWidgetViewModel<br/>boucle de relevé, pause, libération"]
    TILE -- "ReadAsync" --> W["IWidget<br/>(Ping, Météo, Disque…)"]
    TILE --> UI["DataTemplate commun<br/>valeur · détail · jauge"]
    MVM -. "page changée · deck masqué" .-> TRK[LiveWidgetTracker]
    TRK -. "démarrage · pause · libération" .-> TILE
```

## Création rapide d'un bouton

```mermaid
flowchart LR
    G["Clic droit · appui long<br/>sur une case"] --> M["Menu de la case<br/>(MenuItemSpec, feuille du deck)"]
    M -- "recherche · suggestion · catégorie" --> A["DeckDocument.AddButton<br/>(une écriture)"]
    M -- "Modifier l'action" --> P["Mode édition du deck<br/>panneau à droite"]
    P -- "toucher une action" --> A
    D["Glisser-déposer<br/>fichier · .lnk · adresse"] --> DP["DropPayload · DroppedItem"] --> B["DeckDocument.AddButtons<br/>(lot, une annulation)"]
    A --> N["Notifier : bandeau + Annuler"]
    B --> N
```

Le menu est décrit en `MenuItemSpec` par `MainViewModel.BuildTileMenu` ; `ViewModels/SheetMenu` en fait les entrées de la feuille du deck, un niveau à la fois (un `ContextMenu` WPF
sortirait du traitement tactile du deck, ADR 0013). Le menu d'une case se pose à côté d'elle (`Controls/MenuHost`, `MenuPlacement.Near`, ADR 0056) ; ses blocs (titre et couleur, recherche, gros boutons)
sont dans `TileMenuParts.cs`. Une action qui demande un réglage ouvre le mode édition sur la case ;
sinon le bouton est créé tout de suite. Les suggestions viennent de `ActionCatalog` (actions natives, applications cibles,
intégrations) classées par `QuickCreate.Rank`.

## Édition intégrée au deck

En mode édition, `MainViewModel` crée un `EditorViewModel` (fabrique injectée `Func<IEditorShell, EditorViewModel>`) et le libère à la sortie.
`MainWindow` sert de « shell » (dialogues, focus) et affiche à droite `CatalogPanel` ou `PropertiesPanel`, un seul à la fois (ADR 0056), séparé de la grille par une poignée (`MainWindow.Panels.cs`) ;
les ressources des panneaux sont dans `Themes/EditorShared.xaml`, partagées avec l'éditeur séparé. La grille garde ses colonnes et lignes
(`LayoutMetrics.GridSize` sur la taille complète) et rétrécit. `MainWindow.SetEditing` retire `WS_EX_NOACTIVATE` et suspend le filtre
d'activation et du toucher pendant l'édition, puis les rétablit et rend le focus (ADR 0015) ; `TestAsync` fait de même le temps d'un essai.

Les paramètres restent une fenêtre (`SettingsWindow`, ADR 0039 et 0043) : liste des sections, une seule affichée à la fois, et recherche (`SettingsSectionViewModel`), confirmations affichées
dans la fenêtre par `DeckDialogViewModel` (plus de `PromptWindow`). Le choix de l'écran au premier lancement passe par la feuille de menu du deck
(`MainViewModel.OfferScreenChoice`, règle pure `ScreenPrompt`).

## Fluidité du thread d'interface

| Mécanisme | Où | Rôle |
|---|---|---|
| Chien de garde | `Services/UiWatchdog.cs` | Sonde le dispatcher dix fois par seconde (arrêté deck au repos), consigne les pauses de 200 ms ou plus avec la tâche en cours et la priorité de la dernière opération |
| Tâches longues | `Core/Diagnostics.cs` (`LongTask`, `UiPauses`) | Chronomètre les minuteries, `OnDocumentChanged`, `Rebuild` ; compteur lu par Paramètres › Diagnostic |
| Écriture de la configuration | `Services/ConfigPersistence.cs` (ADR 0027) | Instantané sérialisé sur l'UI, écrivain unique hors UI |
| Programme au premier plan | `Platform/Windows/ForegroundWatcher.cs` | `SetWinEventHook`, fusion des changements, nom résolu hors UI |
| Appels système | `BackgroundMessageActionHandler`, `LevelWidgetViewModel` | Audio COM et saisie simulée sur le pool, jamais sur l'UI |
| Validation de chemins | `Core/PathProbe.cs` | Existence d'un fichier avec délai de 250 ms et cache de 10 s |
| Images | `Services/IconStore.cs` | Décodage hors UI au démarrage, plafond de 1024 px de large |
| Arrêt | `IntegrationManager.Dispose` | Déconnexions en parallèle sous 2 s ; `ConfigPersistence.Flush` d'abord |

## Thème

`Core/MaterialColor.cs` calcule des palettes tonales (clarté CIELAB, chroma réduite au gamut sRGB) et `MaterialScheme` en tire les rôles
Material Design 3. `Theme.Build` les associe aux couleurs nommées (`DeckPanel`, `DeckAccent`, `DeckOnAccent`…) publiées en `DynamicResource`.

## Configuration et modèle de données

Le format de `config.json`, son cycle de vie (chargement, migration, sauvegarde atomique, rechargement à chaud) et le
modèle de données sont décrits dans [configuration.md](configuration.md).

## Décisions d'architecture

Elles sont consignées dans [adr/](adr/README.md).

## Choix du framework : WPF conservé

| Critère | WPF (actuel) | Avalonia | WinUI 3 |
|---|---|---|---|
| Fenêtre sans focus (`WS_EX_NOACTIVATE`), cœur du produit | Maîtrisé, testé | Possible par HWND natif, à refaire | Possible, plus contraint |
| Linux | Non | Oui (X11 ; Wayland partiel) | Non |
| Qualité visuelle atteignable | Suffisante : la refonte le montre (styles, ombres, transitions) | Équivalente | Équivalente |
| Coût de migration | Nul | Réécrire toutes les vues, styles, harnais de tests UI | Réécriture + empaquetage |

**Décision** : garder WPF. Les limites visuelles venaient de l'implémentation, pas du framework.
La logique métier (`Core/`) est déjà indépendante de WPF et de Win32, si bien qu'une interface Avalonia pourra s'y brancher plus tard, sans toucher au moteur ni aux données.

## Préparation de Linux

Le Core est un projet `net10.0` indépendant de Windows et de WPF (`ArchitectureTests`). Il reste à faire, dans l'ordre :

1. Adaptateurs Linux, par service :

   | Service | X11 | Wayland |
   |---|---|---|
   | `IKeyboardService` | XTest | Dépend du compositeur (`wtype`, `ydotool`) |
   | `IAppLauncher` | `xdg-open` | `xdg-open` |
   | `IWindowService` | EWMH (`_NET_ACTIVE_WINDOW`) | Souvent impossible : à déclarer non pris en charge |
   | `IAudioService` | PulseAudio / PipeWire (`pactl`) | PulseAudio / PipeWire (`pactl`) |
   | `IDisplayService` | XRandR | Selon le compositeur |

2. Sortir `DeckDocument`, `ConfigPersistence` et la logique des ViewModels qui n'ont pas de types WPF dans un projet partagé.
   `TileFaceData` utilise des `Brush` WPF : à remplacer par des couleurs neutres.
3. Front Avalonia réutilisant ces ViewModels.

Aucune fonction n'est déclarée multiplateforme tant qu'elle n'a pas été testée sous Linux.