# Développement

## Prérequis

- Windows 10 ou 11.
- [SDK .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0). Pour exécuter seulement : runtime **Desktop** .NET 10.
  Sans installation système, le script officiel installe le SDK pour l'utilisateur courant :
  ```powershell
  & ([scriptblock]::Create((iwr https://dot.net/v1/dotnet-install.ps1))) -Channel 10.0 -InstallDir "$env:USERPROFILE\.dotnet" -NoPath
  $env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet"; $env:PATH = "$env:DOTNET_ROOT;$env:PATH"
  ```

## Commandes

```powershell
dotnet build -c Release                       # doit rester sans avertissement
dotnet test tests/StreamDak.Tests             # tous les tests (logique + rendu hors écran)
dotnet run -c Release -- --simulate           # deck sans effet sur le système
dotnet run -c Release -- --edit               # ouvre aussi l'éditeur
dotnet publish -c Release -r win-x64 --self-contained false
```

| Variable / option | Effet |
|---|---|
| `STREAMDAK_DATA_DIR` | Dossier de configuration à utiliser (essais) au lieu de `%APPDATA%\StreamDak`. |
| `STREAMDAK_LANGUAGE` | Langue imposée (`fr`, `en`), prioritaire sur la configuration. Avec `STREAMDAK_SHOTS`, donne les captures dans une autre langue (les tests qui lisent un texte français échouent alors). |
| `STREAMDAK_SHOTS` | Dossier où les tests UI gardent leurs captures PNG (deck sombre / clair, 1080p, portrait, éditeur…). Utile pour comparer un rendu avant / après au pixel près. |
| `STREAMDAK_BENCH` | Active `BenchmarkTests` (désactivé sinon) : création du deck, rendu d'une grille de 32 touches, reconstruction, mémoire, CPU au repos. Résultats ajoutés à `bench.md` dans ce dossier. À lancer en `-c Release`. |
| `--simulate` | Plateforme simulée : chaque action est affichée (« Simulation : hotkey ctrl+c ») au lieu d'être exécutée. Un badge « Simulation » s'affiche. |

## Tests

- `ActionEngineTests` : séquences, erreurs, délai maximal, annulation, HTTP (serveur factice), audio, minuteur.
- `DisplayTests` : écran mémorisé, renumérotation, débranchement (écrans simulés par `FakeDisplays`).
- `UiTests` : vraies fenêtres rendues hors écran par `UiHarness`. Aucune fenêtre n'est affichée, la configuration est temporaire et la plateforme simulée (`App.Headless` empêche le démarrage normal ; `TheHarnessNeverUsesTheRealPlatformNorShowsWindows` le vérifie). Les erreurs de liaison de données font échouer les tests.
- `DeckNavigationTests` : caractérisation du deck (onglets, pages masquées, `back` / `home`, dossiers, sous-pages, profils, profil par application, exécution), réconciliation de la grille, ressources de thème présentes dans les deux thèmes.
- `PackageAndThemeTests` : import / export, contrastes WCAG (y compris titre sur corps teinté des touches).
- `RobustnessTests` : saisies et fichiers invalides consignés sans exception ; valeurs figées des clés du format (`ActionTypes`).
- `BenchmarkTests` : mesures de performance, seulement si `STREAMDAK_BENCH` est défini (`DeckNavigationBenchmark` : changement de page avec mise en page).
- `LoadTests`, `StabilityTests` : session longue (mémoire, threads, handles, erreurs de liaison), disque plein ou en lecture seule, rapports de plantage.
- `UpdateTests` : vérification, téléchargement, applicateur réel (PowerShell) avec faux installateur : retour arrière, premier démarrage surveillé, `/MERGETASKS`.
- `MultiSelectTests`, `ToggleStatesTests`, `RestorePreviewTests`, `ExportRedactorTests` : opérations groupées, bascules, aperçu de restauration, masquage à l'export.
- `WebPagePolicyTests` : règles des pages web, et un vrai WebView2 hors écran qui lance `alert`, `confirm` et `prompt`.
- `WebRemotePageTests` : page du téléphone dans un vrai WebView2 et le vrai serveur HTTPS en local : association, appuis, coupure, reconnexion, révocation.
- `VisualFinishTests` : paramètres (recherche, dialogue, niveau du journal), choix de l'écran, matrice de captures des touches par grille et par thème.

Les collections de tests s'exécutent en série : `ConfigStore.Dir` est global au processus.

Ne jamais piloter le vrai bureau (captures, clics simulés) : utiliser le harnais.

**Attentes** : attendre une condition avec un délai maximal (`Eventually` dans `TestSupport.cs`), jamais une durée fixe. Une durée fixe reste permise pour vérifier que
rien ne se passe, ou quand elle est elle-même testée. Un appel qui bloque va dans un thread dédié (`TaskCreationOptions.LongRunning`), pas dans le pool.
Pour reproduire la CI (deux cœurs) : `$env:DOTNET_PROCESSOR_COUNT = 2` avant `dotnet test`.

**Couverture** : mesurée chaque semaine par la CI (et à la demande, *Vérification › Run workflow*), affichée par projet dans le résumé de l'exécution, sans seuil. En local :
`dotnet test tests/StreamDak.Tests --collect "Code Coverage;Format=cobertura"`.

## Vérifications manuelles (matériel requis)

La liste complète, à faire avant chaque publication, est dans [RELEASING.md](RELEASING.md). Les essentielles :

1. **Fenêtre sans focus** : ouvrir le Bloc-notes, toucher une touche « Coller » (ou « Saisie de texte ») du deck. Le texte doit arriver dans le Bloc-notes.
2. **Écran secondaire** : choisir l'écran tactile dans Paramètres. Débrancher le câble : le deck revient en fenêtre sur l'écran principal. Rebrancher : il repasse en plein écran sur l'écran tactile, même si Windows l'a renuméroté.
3. **Tactile** : le HDMI ne transporte que l'image ; le toucher passe généralement par un câble USB. Vérifier dans Paramètres Windows › Affichage › « Étalonner l'écran pour la saisie tactile » que le toucher est associé au bon écran.
4. **Premier plan** : décocher *Toujours au premier plan*, recouvrir en partie le deck avec le Bloc-notes, puis toucher le deck. Il passe devant et le Bloc-notes garde le clavier. Depuis la barre des tâches et l'icône de notification, il doit aussi passer devant ; noter si le Bloc-notes garde le clavier.
5. **Audio** : « Micro » doit couper le micro de communication par défaut (vérifier dans Paramètres › Son).

## Ajouter un type d'action

1. Ajouter une classe dans `Core/Actions/Handlers/` (voir `HotkeyAction`) qui dérive de `SyncActionHandler` (instantané),
   `BackgroundActionHandler` (peut bloquer : hors du thread d'interface, avec délai maximal) ou `ActionHandler` (asynchrone),
   puis l'ajouter à `BuiltInActions.All`. Les appels système passent par une interface de `Platform.cs`.
2. Déclarer le type dans `ActionValidator.KnownTypes` et sa validation (le test `EveryKnownTypeHasAHandler` vérifie l'accord).
3. L'exposer dans l'éditeur (`ActionStepViewModel.Types`, libellés) et, si utile, dans `ActionCatalog`.
4. Ajouter des tests avec `SimulatedPlatform` et documenter `Value` / `Args` dans le README.

## Système de design (jetons)

| Jeton | Où | Valeur |
|---|---|---|
| Fond | `DeckBackdrop` (Theme.cs) | Uni, dérivé de la palette Material Design 3 ; opaque |
| Surfaces | `DeckWindow`, `DeckPanel`, `DeckSurface`, `DeckSurfaceHi`, `DeckDock` | Palettes `DarkPalette`, `LightPalette` et `AmoledPalette` générées par `MaterialScheme.Create(Seed)` (`Core/MaterialColor.cs`, ADR 0026) |
| Accent | `DeckAccent` / `DeckAccentText` | Dérivé de `Theme.Seed` (`#2F7DF6`) ; contrastes ≥ 4,5:1 vérifiés par les tests (`PackageAndThemeTests`, `MaterialColorTests`) |
| Touche | `Theme.TileFill` / `TileBorder` / `TileGradient` | Corps teinté à 26 % puis 16 %, liseré 40 %, pastille pleine |
| Espacement | `LayoutMetrics.Gap` | `Spacing` × échelle d'écran, 6 px minimum |
| Cible tactile | `LayoutMetrics.BarH` | 52 à 84 DIP (≥ 48) |
| Rayons | `TileRadius` | 16 % de la touche (12 à 34) ; pastille 28 % ; dock en pilule |
| Proportion | `LayoutMetrics.MaxAspect` | 1,3 maximum |
| Mouvement | `App.xaml`, `MainWindow.xaml.cs` | Appui 50 ms, retour 220 ms, transition de page 180 ms ; aucun si `Motion.Enabled` est faux |
| Typographie | `Themes/Tokens.xaml` | Six tailles : affichage 22, titre 16, sous-titre 14, corps 13, légende 12, petit 11 (`FontSize*`, styles `Text*`) ; aucune autre taille en dur sur un texte (test) |
| Couches d'état | `App.xaml` | Survol 8 %, appui 12 %, de la couleur du contenu (`Foreground`) ; contrastes par thème testés (`TileStatesStayReadableAndVisibleInEveryTheme`) |
| Icônes | WPF-UI `SymbolRegular` | Fluent System Icons (MIT), un seul style |
