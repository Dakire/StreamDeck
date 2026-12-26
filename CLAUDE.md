# CLAUDE.md

@AGENTS.md

## Contexte

Application WPF .NET 10 de type Stream Deck pour écran tactile (usage perso, IT, gaming).
Le projet s'appelle `StreamDak` (assembly et namespace), le dépôt `StreamDeck`.

## Architecture actuelle

- **Trois projets** : `Core/` (`StreamDak.Core`, net10.0 : modèle, document, configuration, moteur d'actions, sans WPF ni Win32),
  `Platform/Windows/` (`StreamDak.Platform.Windows` : SendInput, Core Audio, fenêtres Win32, registre ; seul `WindowsPlatform` est public),
  et l'application WPF à la racine. Les frontières sont vérifiées par `ArchitectureTests`.
- **MVVM** avec CommunityToolkit.Mvvm. Un seul `DeckDocument` (`Core/DeckDocument.cs`, sans WPF) porte la configuration, l'historique
  annuler/rétablir et le presse-papiers ; deck, éditeur et paramètres le reçoivent par injection de dépendances.
  Toute modification de contenu passe par ses méthodes (annulables) ou `UpdateSettings` (réglages, hors historique).
- **Intégrations** : `Core/Integrations/` (`IIntegration`, `IntegrationManager`, `IntegrationAction`), un projet par connecteur dans
  `Integrations/<Nom>/` ; une étape de bouton = `{Type = id, Value = commande, Args = argument}`. Secrets en DPAPI (`ISecretStore`).
  Plugins autorisés dans Paramètres › Plugins (`PluginInventory`, `PluginTrust.Authorize`, `PluginApi`, ADR 0051). `IPcInspector` : logiciels présents et pare-feu, lecture seule.
  Plugins locaux (`Core/Plugins`) et API locale par canal nommé (`Core/Api`). Voir ADR 0011 et 0012, `docs/integrations/`.
- **Télécommande du téléphone** (ADR 0045) : `Core/Remote/` (serveur HTTPS maison, appairage, certificats, page web incorporée), `RemoteService` (allumage, réseau), `RemoteDeck` et
  `MainViewModel.Remote.cs` (vue envoyée, demandes en liste fermée). Éteinte par défaut, réseau local seulement.
- **Injection de dépendances** (conteneur `Microsoft.Extensions.DependencyInjection` seul, sans hôte générique, ADR 0007) : `AppHost.Build` est la racine de composition (les tests construisent le même
  conteneur en simulation). `ConfigPersistence` : sauvegarde automatique (300 ms, écriture atomique) et rechargement à chaud (ignore nos propres
  écritures) ; `AppearanceService` : thème / animations ; `IAppWindows` : éditeur et paramètres. Plus de localisateur statique.
- **Langues** (ADR 0047) : texte français dans le code = clé (`Loc.T`, `Loc.F($"…")`, `{l:Tr '…'}` en XAML, `[[…]]` dans la page du téléphone), une langue = `Core/Languages/<code>.json`, fixée au démarrage. `TranslationTests` refuse un texte non traduit.
- **Accueil** (ADR 0054) : `MainViewModel.Welcome.cs`, une boîte `DeckDialogViewModel.Step` par étape, modèles `PageTemplates` (Core). Proposé si `StartupResult.Welcome` (`ConfigStore.WasUsedBefore`).
  Une étape doit tenir sans défiler en 640 × 420. Ne jamais allumer la télécommande d'ici.
- **Journal** : façade `Log` (Core) branchée sur Serilog (`streamdak.log`) ; `ILogger<T>` pour les services injectés.
- Deck : `MainWindow.xaml` + `MainViewModel` (profil, page, dossier, sous-page, menu) + `LayoutMetrics`. `MainWindow.xaml.cs` ne garde que
  Win32 et le placement (NOACTIVATE, plein écran multi-écran) et implémente `IShell`.
- Édition : plus de fenêtre d'édition (ADR 0016). Le mode édition du deck (`MainWindow.Edit.cs`, `MainViewModel.Editing.cs`) affiche à droite un seul panneau : `CatalogPanel` ou
  `PropertiesPanel` (onglets, ADR 0056) ; moteur : `EditorViewModel`, `PropertiesViewModel`, `CatalogViewModel`, `ActionStepViewModel`. Dialogues :
  `DeckDialogViewModel` (dans le deck, jamais de fenêtre modale). Les menus contextuels sont décrits en `MenuSpec` par les ViewModels
  et affichés dans la feuille du deck, à côté de la case visée (`Controls/MenuHost`, blocs dans `TileMenuParts.cs`). `Controls/TileFace` dessine un bouton partout (deck, grille, aperçu).
  Sélection multiple : `EditorViewModel.MultiSelect.cs` (mode *Sélectionner*, Ctrl / Maj + clic), opérations groupées de `DeckDocument` en une annulation (ADR 0040).
- Paramètres : `SettingsWindow` (fenêtre gardée, ADR 0039) avec liste des sections (une seule affichée à la fois, toutes les correspondances pendant une recherche, `OpenSettings("section")` : ADR 0043), recherche et confirmations dans la fenêtre (`DeckDialogViewModel`, plus de `PromptWindow`).
  Une vue par section dans `SettingsSections/` (`SettingsSectionView`), construite à son premier affichage ; styles communs dans `Themes/SettingsShared.xaml`.
  Un réglage = une `Controls/SettingRow` (icône, titre, explication, commande), sur fond `DeckCard` (ADR 0046). Icônes : `IconCatalog.CanDraw` (WPF-UI n'affiche pas les codes au-delà de U+FFFF).
- Bascule à deux états : clé facultative `States` d'un bouton, logique dans `Core/ToggleStates.cs` ; état sans source dans `state.json`, jamais dans `config.json` (ADR 0042).
- Répétitions et conditions : `Core/Actions/StepMacros.cs` (ADR 0049). Secrets des requêtes web chiffrés sur le disque, en clair en mémoire : `Core/ConfigSecrets.cs` ;
  écrire le fichier par `ConfigStore.SerializeForDisk`, jamais `Serialize` (ADR 0050).
- Deck au repos (ADR 0052) : `MainViewModel.Activity.cs` décide ; une nouvelle minuterie suit `IsActive`.
- Pages web : aucune fenêtre WebView2 ; boîtes JavaScript et identifiants dans le dialogue du deck, programmes externes en liste fermée confirmée (`Core/WebPagePolicy.cs`, ADR 0041).
- Mise à jour : `UpdateApplier` (script fixe) surveille le premier démarrage ; la nouvelle version doit appeler `UpdateService.ConfirmStarted` au premier rendu du deck,
  sinon elle est retirée (contrat entre versions, ADR 0038).
- Format de config : `Version` 2, `Profiles[].Pages[].Buttons[]` ; l'ancien format (`Pages` racine) est migré par `ConfigNormalizer`.
  Clés facultatives validées en v2.0 : `LogLevel` (racine) et `States` (bouton). Secrets des requêtes web masqués à l'export (`ExportRedactor`).
  Les images vivent dans `Icons\` et ne sont référencées que par un nom de hachage validé (`IconStore`).
- Thème : `Theme.cs` (palettes `DarkPalette` / `LightPalette` / `AmoledPalette`, contrastes des couleurs et des états testés) publie les brushes `Deck*` ; le XAML les consomme en `DynamicResource`.
  Typographie : six tailles nommées de `Themes/Tokens.xaml` (`FontSizeDisplay` … `FontSizeSmall`) ; un test refuse toute autre taille en dur sur un `TextBlock`.
- Icônes de l'interface : `ui:SymbolIcon` (Fluent System Icons fournis par WPF-UI). Les icônes des boutons utilisateur : nom Fluent, emoji ou image.
- Actions : `Core/Actions/ActionEngine` (délai par étape, annulation, `ActionResult`), un gestionnaire par type dans `Core/Actions/Handlers/`
  enregistrés dans `ActionRegistry` ; appels système via les interfaces de `Core/Actions/Platform.cs` (Windows : `Platform/Windows/`,
  tests et `--simulate` : `SimulatedPlatform`). Détail : `docs/ARCHITECTURE.md`.
- Deck : touches dessinées par `TileFace` selon `TileKind` (couleur pleine, icône en haut à gauche, anneau si actif ; surface calme pour les widgets et les bascules éteintes : ADR 0055) ; seule la tuile change pendant une exécution.
- Écran du deck : `MonitorDevice` (identifiant) prioritaire sur `Monitor` (index), résolu par `DisplayResolver` ; au premier lancement ou si l'écran a disparu,
  le deck propose le choix dans sa feuille de menu (`ScreenPrompt`, `MainViewModel.OfferScreenChoice`).
- Projection WinRT réduite à la compilation (`installer/TrimWindowsProjection.targets`, ADR 0053) : seuls les types utilisés par WebView2 sont livrés. Une autre API WinRT
  s'appelle comme `NativeMediaSession`, jamais par la projection.
- Tests : `tests/StreamDak.Tests` (xUnit). `UiHarness` démarre une vraie application WPF sur un thread STA et rend les fenêtres hors écran
  (aucune fenêtre affichée, dossier de config temporaire) ; il capte aussi les erreurs de liaison de données. Définir `STREAMDAK_SHOTS` pour garder les PNG.

## État de la modernisation Fluent / Material

Fait : WPF-UI (`ThemesDictionary` / `ControlsDictionary`), `ui:FluentWindow` avec Mica (fond uni en repli hors Windows 11), thème clair, sombre ou AMOLED
(neutres chauds écrits à la main, un accent orange `Theme.Seed`, menus `DeckMenu*`, ADR 0055), interface en XAML + MVVM, ressources `DynamicResource`, icônes Fluent.
Non retenu : `NavigationView` (la navigation se fait par onglets de pages et dock, adaptés au tactile).

Contraintes à ne pas casser :

- `WS_EX_NOACTIVATE` et le hook `WM_MOUSEACTIVATE` : cœur du produit. Tester avec un raccourci envoyé vers le Bloc-notes (seul le mode édition les suspend, ADR 0015).
- Hors « Toujours au premier plan », le deck se ramène devant lui-même sans s'activer (`MainWindow.ZOrder.cs`) : `HWND_TOP` et `HWND_NOTOPMOST` seuls sont ignorés par Windows.
- Plein écran multi-écran par `SetWindowPos` en pixels physiques (les agrandissements demandés par Windows 11, `SC_MAXIMIZE`, y passent : ADR 0018).
- Le mode édition, les sous-pages et le rechargement à chaud restent équivalents.
- Le toucher est traité par le deck lui-même (`MainWindow.Touch.cs` ; gestes reconnus par `Services/TouchGestures.cs`, sans fenêtre et testé, effets dans `MainWindow.TouchSurface.cs`) : pas de déplacement du curseur système ni de clic synthétique.

## Conventions

- Réponses et messages de commit en français.
- Petits commits ciblés, un par étape de migration.
- Ne pas committer `bin/` ni `obj/`.
- Demander avant tout changement du format de `config.json` (le passage à la version 2 a été validé : clés ajoutées, `Pages` migré dans `Profiles`).
- Ne pas piloter le vrai bureau de l'utilisateur (captures d'écran, clics simulés) : utiliser le harnais de tests hors écran.
