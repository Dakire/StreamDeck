# Audit 3 : StreamDak prêt pour la production (v2.0)

Phase A de la mission « production v2 ». Branche `mission/production-v2`, partie de `main` à `d9ba7b9` (1.5.2), 2 décembre 2026.
Relecture du code **sans modification**. Les gravités sont déduites de la lecture ; ce qui demande un chiffre est marqué *à mesurer* et sera
mesuré dans le harnais (`UiHarness`, hors écran) avant d'être corrigé. Les constats corrigés par AUDIT-2 ne sont pas repris, sauf élément nouveau.

Note de nommage : `SECURITY.md` contient déjà une section « Audit 3 (4 novembre 2026) » qui désigne une passe de sécurité antérieure. Ce document-ci
est l'audit de la mission v2 ; la section de `SECURITY.md` sera renommée « Passe de sécurité du 4 novembre 2026 » pour lever l'ambiguïté (lot 8).

Gravité : **C** critique, **H** haute, **M** moyenne, **B** basse.

## 0. Base de référence

| Mesure | Valeur |
|---|---|
| `dotnet build -c Release` | 0 avertissement, 0 erreur (38 s) |
| `dotnet test tests/StreamDak.Tests` | **1 698 tests**, 0 échec, 0 ignoré (19 min 35 s, Debug) |
| Paquets vulnérables (`dotnet list package --vulnerable --include-transitive`) | aucun, application et tests (source nuget.org) |

## 1. Navigation dans le deck (fluidité)

| # | Constat | Où | Gr. | Correctif |
|---|---|---|---|---|
| 1.1 | **Aucun retour visuel pendant que le doigt est posé.** Le deck avale les `WM_POINTER` et invoque le bouton au relâchement par UI Automation ; WPF ne voit jamais d'appui, donc le déclencheur `IsPressed` du style des touches (échelle 0,96, voile) ne s'active jamais au doigt. Le premier retour est l'anneau « en cours » (250 ms) ou le résultat. La souris, elle, a l'effet | `MainWindow.Touch.cs:208-228,300-310`, `MainWindow.xaml.cs:258-264`, `App.xaml:40-50` | **H** | État « appuyé » posé par le deck sur la tuile au `WM_POINTERDOWN`, retiré au relâchement, à l'annulation, au passage en balayage ou en appui long. Ne change rien au modèle de toucher (ADR 0013, 0036). Latence appui → première image *à mesurer* |
| 1.2 | Changement de page, de sous-page ou de dossier : **toutes les tuiles sont recréées**. La clé d'identité `TileKey` contient l'emplacement (`Place`) et l'index dans la liste ; elle change pour chaque case dès qu'on navigue, donc ViewModel, conteneur et `TileFace` sont refaits | `ViewModels/MainViewModel.cs:472-473,556,587,607-618` | M | Réutiliser les tuiles par case (clé sans `Place`, commandes résolues à l'appui) et ne changer que la face. Coût réel *à mesurer* : `LoadTests` chronomètre le ViewModel seul, sans mise en page ni rendu |
| 1.3 | Les onglets de pages sont vidés et recréés à chaque navigation alors que seul l'onglet actif change | `ViewModels/MainViewModel.cs:451,830-847` | M | Mise à jour en place de `IsActive` ; recréation seulement si la liste des pages change |
| 1.4 | Chaque entrée du menu appelle `Rebuild()` après son action, y compris « Paramètres », « Changer d'écran » ou « Thème » (le thème recrée déjà tout) | `ViewModels/MainViewModel.cs:859` | B | `Rebuild` seulement pour les entrées qui changent la vue |
| 1.5 | **Onglet actif hors champ** : les onglets sont dans un `ScrollViewer` à barre cachée, sans `BringIntoView` de l'onglet actif ni indice de débordement. Après un balayage vers une page lointaine, rien ne montre où l'on est | `MainWindow.xaml:547-557` | M | Amener l'onglet actif dans la zone visible, fondu aux bords quand la liste déborde |
| 1.6 | Fil d'Ariane incomplet : la barre du haut affiche profil et dossiers, pas la page ; la page n'est lisible que par l'onglet actif (voir 1.5) | `ViewModels/MainViewModel.cs:114-115` | B | « Profil › Page › Dossier » quand on est dans un dossier |
| 1.7 | Transition d'entrée après un balayage : 220 ms, au-delà de la cible de 200 ms | `MainWindow.xaml.cs:138` | B | 180 ms, et interruption propre vérifiée par test |
| 1.8 | Le réglage Windows « Effets d'animation » n'est lu qu'à l'application des réglages ; le changer pendant l'exécution n'a pas d'effet (seul le contraste élevé est suivi) | `Services/Motion.cs:17`, `Theme.cs:166-169` | B | Suivre `SystemParameters.StaticPropertyChanged` pour `ClientAreaAnimation` |
| 1.9 | Menu « Thème » : le cycle ignore `tixia` et affiche « Auto » quand ce thème est actif ; un appui fait passer de TIXIA à « Suivre Windows » | `ViewModels/MainViewModel.cs:879,888-892` | B | Cycle aligné sur la liste des paramètres (`SettingsViewModel.cs:102`) |
| 1.10 | *À mesurer* : défilement au doigt des onglets hors édition. Le message pointeur est transmis à WPF (`_wpfInput`) puis traité par le deck ; le `PanningMode` du `ScrollViewer` n'est pas couvert par un test | `MainWindow.xaml.cs:261`, `MainWindow.xaml:547` | – | Test du harnais avec un geste rejoué ; vérification manuelle |

Hors constats : les seuils de geste sont regroupés et testés (`Core/SwipeGesture.cs`), un balayage n'exécute jamais la touche de départ, un toucher annulé par Windows ne laisse pas d'appui fantôme (`MainWindow.Touch.cs:209-211`).

## 2. Édition (moins de friction)

Parcours comptés à la lecture du code (en mode édition, une action = un toucher ou une frappe) :

| Parcours | Aujourd'hui | Friction |
|---|---|---|
| Créer une touche | toucher une case vide, toucher une action du catalogue (2) | aucune |
| Changer l'icône | toucher la touche, faire défiler l'inspecteur jusqu'à « Icône », chercher **en anglais**, toucher (4+) | 2.3 |
| Dupliquer | toucher, Ctrl+D ou menu (2) | aucune |
| Déplacer vers une autre page | glisser la touche sur l'onglet (1 geste) | aucune |
| Supprimer un dossier non vide, une page, un profil | toucher, Supprimer, **confirmer** (3) | 2.2 |
| Recolorer, déplacer ou supprimer 5 touches | 5 fois le parcours, 5 annulations | 2.1 |

| # | Constat | Où | Gr. | Correctif |
|---|---|---|---|---|
| 2.1 | **Pas de sélection multiple** : aucune trace dans `EditorViewModel` ni `DeckDocument`. Déplacer, supprimer ou recolorer plusieurs touches demande autant d'opérations et d'annulations | `ViewModels/EditorViewModel.cs:68,129`, `Core/DeckDocument.cs` | H | Sélection multiple, opérations groupées du document en une étape d'annulation (« Annuler : supprimer 3 touches »). Mode d'entrée : **question Q5** |
| 2.2 | Suppression d'un dossier non vide, d'une page ou d'un profil : confirmation modale alors que l'opération est annulable (le message le dit : « Tu pourras annuler ») | `ViewModels/EditorViewModel.cs:621,827,891` | M | Suppression immédiate et bandeau « Supprimé · Annuler » (le bandeau existe déjà pour la création, `Notifier`) ; confirmation gardée pour ce qui n'est pas annulable (sauvegardes, import) |
| 2.3 | Icônes : recherche par noms Fluent **anglais** seulement (le champ l'annonce), pas de sélecteur d'emoji (saisie libre), import d'image sans recadrage | `Controls/PropertiesPanel.xaml:246-260`, `ViewModels/PropertiesViewModel.cs:406-423,489-495` | M | Mots-clés français pour les icônes courantes, onglet emoji par catégories, recadrage carré à l'import |
| 2.4 | Catalogue : recherche sans tolérance aux fautes de frappe, résultats rangés par catégorie et non par pertinence ; `Fold` recalculé pour chaque entrée à chaque frappe | `Core/ActionCatalog.cs:261-282`, `ViewModels/CatalogViewModel.cs:117-153` | M | Index replié calculé une fois, score (préfixe, mot entier, distance d'édition 1), section « Meilleurs résultats » |
| 2.5 | Catalogue : une intégration non connectée ou désactivée n'est pas signalée ; on l'apprend à l'exécution | `ViewModels/CatalogViewModel.cs:101-126` (pas d'`IntegrationManager`) | M | Pastille « non connectée » et lien vers Paramètres › Intégrations |
| 2.6 | Clavier : les flèches seules ne déplacent pas la sélection (Alt+flèches déplacent le bouton) ; Échap ne quitte pas le mode édition hors champ de saisie | `MainWindow.Edit.cs:80-115`, `Controls/PropertiesPanel.xaml.cs:72` | B | Flèches = sélection, Alt+flèches = déplacement (inchangé), Échap = terminer l'édition (avec la même vérification que « Terminer ») |
| 2.7 | Poignées des panneaux : 32 DIP d'épaisseur, sous la règle de 36 DIP du mode édition (zone de saisie réelle *à mesurer*) | `ViewModels/MainViewModel.Editing.cs:28` | B | 36 DIP, test de taille dans le harnais |
| 2.8 | Commentaires contradictoires sur le traitement du toucher en édition (ligne 251 dit « WPF traite le toucher », ligne 252 dit l'inverse) | `MainWindow.xaml.cs:251-253` | B | Retirer la ligne périmée |

**Disposition du mode édition (ADR 0016, 0026)** : évaluée sur les parcours ci-dessus, elle n'est pas la source de friction (catalogue à un toucher, glisser vers un onglet en un geste). Je ne propose pas de la changer ; les gains sont dans 2.1 à 2.5.

## 3. Interface visuelle (finition)

| # | Constat | Où | Gr. | Correctif |
|---|---|---|---|---|
| 3.1 | Typographie non nommée : **17 tailles de police** en dur dans le XAML (11 à 64), sans styles de rôle | `git grep FontSize= -- '*.xaml'` | M | 6 styles nommés (affichage, titre, sous-titre, corps, légende, petit) en ressources, remplacement écran par écran |
| 3.2 | Couleurs en dur : 18 `White`/`Black` dans le XAML et 10 `Brushes.White/Black` dans le code, dont le voile de survol et d'appui des touches (blanc, invisible sur une touche claire en thème clair), la case « Retour » et l'éditeur (`#37373D`). Reporté par AUDIT-2 (4.8) | `App.xaml:25,35,37`, `ViewModels/MainViewModel.cs:562`, `ViewModels/EditorViewModel.cs:460`, `ViewModels/TileFaceData.cs:68-70,179-180` | M | Jetons `DeckOnSurface`, `DeckStateLayer` ; voile d'état calculé depuis la couleur de texte de la touche |
| 3.3 | *À mesurer* : contrastes des états (survol, appui, désactivé, sélectionné, focus clavier, erreur) dans chaque thème. `Theme` teste les couleurs de base, pas les couches d'état | `Theme.cs`, `tests/.../PackageAndThemeTests.cs` | – | Test de contraste par état et par thème ; captures |
| 3.4 | Paramètres : une seule colonne de 8 sections, sans navigation ni recherche ; le niveau du journal n'est réglable que par variable d'environnement | `SettingsWindow.xaml:51-484`, `Services/AppHost.cs:81-87` | M | Liste des sections à gauche (36 px), recherche qui filtre les réglages, description courte sous chaque réglage |
| 3.5 | Les confirmations des paramètres passent par une fenêtre modale synchrone (`PromptWindow`), seule exception à « dialogues dans la fenêtre » | `SettingsWindow.xaml.cs:112-113` | B | Dialogue intégré à la fenêtre des paramètres (même modèle que `DeckDialogViewModel`) |
| 3.6 | *À mesurer* : tuiles (texte long, icône absente, image corrompue, badge « 99+ », états en cours / succès / erreur) sur toutes les grilles (3×2 à 8×4), en portrait, en 4K, de 125 à 200 % | `Controls/TileFace.xaml(.cs)`, `ViewModels/TileFaceData.cs` | – | Matrice de captures du harnais, jointe au bilan |

## 4. Expérience utilisateur

| # | Constat | Où | Gr. | Correctif |
|---|---|---|---|---|
| 4.1 | Erreur inattendue de l'interface affichée **brute** : « Erreur inattendue : » + message .NET (« Object reference not set… ») ; démarrage en échec : boîte de message avec `ex.Message` | `App.xaml.cs:55,120` | M | Message humain (« Quelque chose s'est mal passé, le deck continue »), bouton « Copier le diagnostic », détail dans le journal seulement |
| 4.2 | Plantage fatal : rien n'enregistre la modification en attente (jusqu'à 300 ms de saisie) et aucun rapport local n'est écrit | `App.xaml.cs:32-36` | M | Tentative de `Flush` bornée, fichier `crash-AAAAMMJJ-HHMMSS.txt` (passé par `LogRedactor`, 5 au plus), proposé au démarrage suivant |
| 4.3 | Premier lancement : profil d'exemple utile et indice de découverte présents, mais pas de choix de l'écran du deck ; sur un poste à plusieurs écrans le deck s'ouvre sur l'écran par défaut | `Core/ConfigStore.cs:265-311`, `ViewModels/MainViewModel.cs:629` | B | Au premier lancement avec plusieurs écrans, carte « Sur quel écran afficher le deck ? » dans le deck (pas de fenêtre) |
| 4.4 | *À mesurer* : noms d'automatisation sur tous les contrôles interactifs (aucun test qui parcourt l'arbre complet), ordre de tabulation des paramètres | `tests/.../AccessibilityTests.cs` | – | Test qui parcourt l'arbre UI Automation de chaque écran et liste les contrôles sans nom |

## 5. Fonctionnalités

`docs/FEATURE_PARITY.md` est en retard sur le code : le choix du périphérique audio existe (`Core/Actions/Handlers/AudioDeviceAction.cs`), la sauvegarde et la
restauration sont dans Paramètres › Sauvegardes, les indicateurs CPU / RAM existent en widget (`SystemMeterWidgetViewModel`). Il sera corrigé (lot 8).

Propositions triées par valeur / coût. **Aucune ne sera implémentée sans ton accord (question Q7).**

| Fonction | Valeur | Coût | Touche au format de config |
|---|---|---|---|
| Sélection multiple (édition) | haute | moyen | non |
| Bascule à deux états (`States` : icône, titre, couleur et actions par état) | haute | moyen | **oui** : clé facultative `States` |
| Répétition d'une macro (n fois, ou tant que la touche est tenue) | moyenne | faible | **oui** : `Repeat` sur l'action |
| Conditions dans les macros (si programme au premier plan, si valeur d'intégration) | moyenne | élevé | **oui** |
| Historique des versions de la configuration avec aperçu avant restauration | moyenne | faible | non (les sauvegardes existent, il manque l'aperçu) |
| Niveau du journal dans Paramètres › Diagnostic | faible | faible | **oui** : `LogLevel` |
| Plugins par manifeste JSON (actions `script` paramétrées) | moyenne | élevé | non (fichiers à part) |

## 6. Stabilité et performance

| # | Constat | Où | Gr. | Correctif |
|---|---|---|---|---|
| 6.1 | Dernier `async void` hors gestionnaire d'événement : `Mount`, avec du code hors `try` avant le premier `await` | `Controls/WebWidgetView.xaml.cs:165` | M | `Task` observée, `try/catch` complet |
| 6.2 | 30 tâches lancées sans être attendues (`_ = …`). La plupart se protègent elles-mêmes, mais rien ne le garantit ni ne le vérifie | voir `git grep "_ = " -- '*.cs'`, dont `Services/WebNotificationWatcher.cs:116-356`, `ViewModels/SettingsViewModel.cs:213-214`, `ViewModels/MainViewModel.Hotkeys.cs:58-62` | M | Inventaire fichier par fichier dans le lot 2, helper `FireAndForget(nom)` qui journalise, test d'architecture qui refuse un nouveau `_ = Task.Run` hors helper |
| 6.3 | Abonnements statiques jamais retirés (`Theme.Changed`, `Notifier.Posted`) dans `MainViewModel` : sans effet en production (une seule instance), mais chaque `MainViewModel` créé par les tests reste abonné et se reconstruit à chaque changement de thème | `ViewModels/MainViewModel.cs:175-177` | B | `IDisposable`, désabonnement |
| 6.4 | `LoadTests` ne mesure que le ViewModel : pas de mise en page ni de rendu, pas de rechargement à chaud répété, pas d'intégration qui tombe et revient, pas de veille / réveil ni de débranchement d'écran | `tests/.../LoadTests.cs:27-79` | M | Session longue simulée (milliers de pages et d'éditions, rendu hors écran compris), rechargements répétés, intégration factice instable, `SetActive` en boucle, écran retiré du `IDisplayService` simulé |
| 6.5 | Démarrage : le journal donne le temps de construction des services, **pas le temps jusqu'au premier rendu du deck** ; `PublishReadyToRun` est déjà actif | `Services/AppHost.cs:206`, `StreamDak.csproj:15` | – | *À mesurer* dans le harnais (premier `ContentRendered`), puis décider (chargement paresseux des intégrations, widgets, WebView2) |
| 6.6 | Disque : aucun test pour un dossier de configuration en lecture seule, un disque plein ou `Icons\` supprimé pendant l'exécution | `tests/.../ConfigStoreTests.cs` | M | Tests dédiés ; comportement attendu documenté dans `docs/configuration.md` |

## 7. Sécurité

| # | Constat | Où | Gr. | Correctif |
|---|---|---|---|---|
| 7.1 | WebView2, `ScriptDialogOpening` non géré : un `alert()`, `confirm()` ou `prompt()` d'une page ouvre la boîte de dialogue native de WebView2, une **fenêtre** qui peut prendre le focus du deck sans activation | `Controls/WebWidgetView.xaml.cs:206-261` | M | **Question Q2** |
| 7.2 | WebView2, `LaunchingExternalUriScheme` non géré : un lien `msteams:`, `zoommtg:`, `ms-settings:` affiche la confirmation du navigateur (fenêtre) puis lance le programme associé | idem | M | **Question Q3** |
| 7.3 | WebView2, `BasicAuthenticationRequested` non géré (boîte d'identifiants native, fenêtre) ; `FrameNavigationStarting` non filtré (une iframe n'a pas le filtre http/https du cadre principal) ; `ServerCertificateErrorDetected` laissé par défaut (page d'erreur sans contournement, ce qui est le bon comportement : à consigner) | idem, `Services/WebNotificationWatcher.cs:241-259` | M | Refus de l'authentification de base dans les sessions cachées ; même filtre de schéma sur les iframes ; documenter le cas des certificats |
| 7.4 | URL de webhook (Discord, Slack) en clair dans `config.json` et dans les exports (reporté par AUDIT-2 3.7) | `Core/Actions/Handlers/HttpAction.cs`, `SECURITY.md` « Reste à traiter » 4 | M | **Question Q1** |
| 7.5 | Exécutable et installateur non signés : l'intégrité des mises à jour repose sur `checksums.txt`, publié par la même release (ne protège pas d'un compte GitHub compromis) | `SECURITY.md` « Mises à jour », `installer/sign.ps1` | M | **Question Q4** |
| 7.6 | `SECURITY.md` : la section « Audit 3 » prête à confusion avec ce document ; la liste « Reste à traiter » doit être revue après les lots | `SECURITY.md:432-453` | B | Renommer, mettre à jour à la fin |

Points vérifiés sans constat : API locale (canal `CurrentUserOnly`, 8 clients, délai d'inactivité de 2 min, requête trop grande refusée), liste d'autorisation des
plugins vérifiée avant chargement, import `.streamdak` borné, actions `script` sans ligne de commande assemblée, mise à jour vérifiée (SHA-256 recontrôlé avant lancement, Authenticode si signé).

## 8. Mise en production

| # | Constat | Où | Gr. | Correctif |
|---|---|---|---|---|
| 8.1 | **La mise à jour automatique réécrit le démarrage avec Windows** : l'installateur a `UsePreviousTasks=yes` et une tâche `autostart` qui écrit `Run\StreamDak` ; la mise à jour lance `/SILENT` sans `/MERGETASKS`. Si la case était cochée à l'installation, chaque mise à jour remet le démarrage automatique même si l'utilisateur l'a coupé dans les paramètres (et recrée le raccourci du Bureau supprimé). Déduit de la lecture, *à confirmer* par le journal d'installation | `installer/StreamDak.iss:55,84-85,99`, `Services/UpdateApplier.cs:72`, `Platform/Windows/AutoStart.cs:10` | M | `/MERGETASKS="!autostart,!desktopicon"` pour une mise à jour silencieuse ; test sur les arguments |
| 8.2 | Retour arrière seulement si l'installateur échoue : une nouvelle version qui ne démarre pas (plantage au lancement) reste installée | `Services/UpdateApplier.cs:27,62-82` | M | Marqueur « premier démarrage de la version x » écrit par le script, effacé par l'application quand le deck est affiché ; absent après N secondes, le script restaure la sauvegarde et relance l'ancienne version |
| 8.3 | `RELEASING.md` (29 lignes) ne contient pas de liste de contrôle des vérifications manuelles (toucher, Bloc-notes, multi-écran, mise à jour depuis la version précédente) | `docs/RELEASING.md` | B | Liste de contrôle de publication |
| 8.4 | Journal : rotation 1 Mo × 3, écriture asynchrone, copie de diagnostic passée par `LogRedactor` : conforme. Niveau réglable seulement par `STREAMDAK_LOG_LEVEL` | `Services/AppHost.cs:75-103` | B | Voir la fonction « niveau du journal » (Q7) |

## 9. Résultats de l'état de départ

- Compilation Release : 0 avertissement, 0 erreur. C'est la référence : aucun lot ne doit en ajouter.
- Tests : 1 698, tous au vert. La définition de « terminé » demande plus de tests à la fin.
- Dépendances : aucun paquet vulnérable connu, directs ou transitifs.
- Durée de la suite : près de 20 minutes en local, dont l'essentiel dans les tests UI de la collection `ui` (exécutés en série). Elle ralentit chaque lot ; *à mesurer* par test dans le lot 3 pour repérer les plus lents.
- Copies de travail d'anciens agents dans `.claude/worktrees/` (ignorées par git et par la compilation) : sans effet sur le produit, à supprimer à la main si tu n'en as plus besoin.

## 10. Choix existants à reconsidérer

### Q1. URL de webhook en clair dans `config.json` (format de config, sécurité)
- **Choix actuel** : la valeur d'une action `http` (URL, en-têtes) est écrite en clair dans `config.json` et dans les exports `.streamdak` (`SECURITY.md`, « Reste à traiter » 4 ; AUDIT-2 3.7, reporté parce que cela change le format).
- **Pourquoi le revoir** : une URL de webhook Discord ou Slack *est* un secret (qui la possède poste dans le canal). Un export partagé ou une sauvegarde copiée la divulgue. Un en-tête `Authorization` saisi dans une action `http` est dans le même cas.
- **Options** :
  1. Ne rien changer. Coût nul. Risque : fuite par export ou sauvegarde.
  2. Masquer à l'export seulement : l'export remplace les URL de webhook connues et les en-têtes `Authorization` par un marqueur, l'import demande de les ressaisir. Pas de changement de `config.json`. Coût faible. Ne protège pas `config.json` ni les sauvegardes locales.
  3. Champ secret : clé facultative `SecretRef` sur l'action, valeur dans `secrets.dat` (DPAPI, déjà utilisé par les intégrations), migration par `ConfigNormalizer` et test ; l'export ne contient jamais le secret. Coût moyen. Casse : une config copiée sur un autre compte Windows perd ces valeurs (comme les jetons d'intégration aujourd'hui).
- **Ma recommandation** : option 2 maintenant (pas de changement de format), option 3 en v2.1 si tu veux protéger aussi le fichier local.
- **Ce qui dépend de ta réponse** : lot 8 (sécurité).

### Q2. Boîtes de dialogue JavaScript des pages web (WebView2, choix sensible)
- **Choix actuel** : `ScriptDialogOpening` n'est pas géré ; WebView2 affiche sa boîte native (`Controls/WebWidgetView.xaml.cs:206-261`). AUDIT-2 §2 l'avait listé « non géré ».
- **Pourquoi le revoir** : c'est une fenêtre Win32 distincte. Elle peut prendre le focus pendant qu'on joue ou qu'on tape ailleurs, ce que `WS_EX_NOACTIVATE` est censé empêcher. Une page peut aussi en ouvrir en boucle.
- **Options** :
  1. Ne rien changer.
  2. Tout refuser sans rien afficher (`alert` ignoré, `confirm` = Annuler, `prompt` = vide), journal limité au nom d'hôte. Coût faible. Casse : une page qui demande « Quitter sans enregistrer ? » ne peut plus être confirmée.
  3. Afficher le message dans le dialogue du deck (`DeckDialogViewModel`, jamais de fenêtre), une seule boîte à la fois, refus automatique au-delà de 3 par minute. Le texte de la page est **affiché**, jamais interprété : ce n'est pas un pont page → application au sens de l'ADR 0029 (aucune commande, aucun état de l'application modifié). Coût moyen.
- **Ce qui pourrait casser et comment je le vérifierais** : le focus. Test du harnais : un `alert()` ne doit créer aucune fenêtre de premier niveau et le deck doit garder `WS_EX_NOACTIVATE` ; à la main, raccourci vers le Bloc-notes pendant qu'une page lance un `alert`.
- **Ma recommandation** : option 3 pour les cadres visibles, option 2 pour les sessions cachées des badges (personne ne les voit).
- **Ce qui dépend de ta réponse** : lot 6, et un ADR qui complète l'ADR 0029.

### Q3. Liens vers des programmes externes depuis une page web (WebView2, choix sensible)
- **Choix actuel** : `LaunchingExternalUriScheme` n'est pas géré : la confirmation du navigateur (fenêtre) apparaît, puis le programme associé est lancé (Teams, Zoom, Paramètres de Windows).
- **Pourquoi le revoir** : même problème de fenêtre et de focus que Q2 ; de plus, une page lance un programme local, ce qui sort du cadre isolé.
- **Options** :
  1. Ne rien changer.
  2. Tout refuser, avec un message dans la tuile (« Ce lien ouvre un programme : refusé dans le deck »). Casse : rejoindre une réunion Teams depuis Google Agenda dans le deck.
  3. Refuser par défaut ; autoriser une liste fermée de schémas connus (`msteams`, `zoommtg`, `slack`, `discord`, `spotify`) **seulement** pour l'hôte saisi en https, confirmation dans le dialogue du deck la première fois, sans mémorisation au-delà de la session.
- **Ce qui pourrait casser et comment je le vérifierais** : focus (même test que Q2) ; schémas dangereux (`ms-msdt`, `search-ms`, `file`) refusés dans un test unitaire de la liste.
- **Ma recommandation** : option 3.
- **Ce qui dépend de ta réponse** : lot 6.

### Q4. Signature de code
- **Choix actuel** : non signé (`SECURITY.md`, « Reste à traiter » 1) ; `installer/sign.ps1` est prêt, `SignaturePolicy` exige le même éditeur si l'application est signée.
- **Pourquoi le revoir** : pour une v2.0 « de production », SmartScreen avertit à chaque installation et l'intégrité des mises à jour ne résiste pas à un compte GitHub compromis.
- **Options** :
  1. Rester non signé. Coût nul.
  2. Azure Trusted Signing (abonnement mensuel modeste, identité vérifiée, intégration `signtool`). Coût récurrent, configuration du CI (secret d'accès).
  3. Certificat OV/EV classique. Plus cher, jeton matériel pour l'EV.
- **Ma recommandation** : option 2 si tu acceptes l'abonnement ; je prépare tout (CI, `sign.ps1`, documentation) sans activer tant que tu n'as pas le compte.
- **Ce qui dépend de ta réponse** : lot 3 (seulement la partie signature).

### Q5. Sélection multiple au toucher (édition)
- **Choix actuel** : une seule sélection ; en édition, un toucher sélectionne, un glissé déplace, un appui long ouvre le menu de la case (ADR 0014, 0033).
- **Pourquoi le revoir** : 2.1. Au doigt, il n'y a pas de Ctrl+clic, et l'appui long est déjà pris.
- **Options** :
  1. Ctrl / Maj + clic seulement (souris et clavier). Coût faible. Rien au doigt.
  2. Bouton « Sélectionner » dans la barre du mode édition : tant qu'il est actif, chaque toucher ajoute ou retire une touche, et une barre d'actions groupées apparaît (Déplacer vers…, Couleur, Supprimer). Plus Ctrl / Maj + clic. Coût moyen.
  3. Appui long = début de sélection multiple (comme sur mobile), le menu de case passe dans la barre. Casse l'habitude actuelle et l'ADR 0033.
- **Ma recommandation** : option 2.
- **Ce qui dépend de ta réponse** : lot 5.

### Q6. Paramètres dans une fenêtre séparée
- **Choix actuel** : `SettingsWindow` est une fenêtre `FluentWindow` (activée, prend le focus), ouverte par `IAppWindows` ; le mode édition, lui, est dans le deck (ADR 0016).
- **Pourquoi le revoir** : sur l'écran tactile secondaire, la fenêtre s'ouvre par-dessus le deck et prend le focus du jeu ou de l'application en cours ; ses confirmations sont des fenêtres modales (3.5).
- **Options** :
  1. Garder la fenêtre, lui ajouter navigation et recherche (3.4), dialogues intégrés (3.5). Coût moyen.
  2. Paramètres en panneau plein cadre dans le deck, comme le mode édition. Coût élevé (déplacer 510 lignes de XAML, tests UI), et les champs de saisie demandent la même suspension de `WS_EX_NOACTIVATE` que le mode édition.
- **Ma recommandation** : option 1 ; l'option 2 n'apporte pas assez pour son coût, on ouvre rarement les paramètres.
- **Ce qui dépend de ta réponse** : lot 7.

### Q7. Fonctionnalités à implémenter (§5)
- **Choix actuel** : aucune des fonctions du §5 n'est faite (sauf ce que `FEATURE_PARITY.md` ignore).
- **Question** : lesquelles veux-tu dans la v2.0 ? Pour chacune qui touche `config.json` (`States`, `Repeat`, conditions, `LogLevel`), ta réponse vaut accord sur la clé facultative proposée, avec migration `ConfigNormalizer` et test, aucune clé existante renommée ni supprimée.
- **Ma recommandation** : sélection multiple (Q5) et aperçu avant restauration pour la v2.0 ; bascule à deux états (`States`) si tu acceptes la clé ; le reste en v2.1.
- **Ce qui dépend de ta réponse** : lots 9 et suivants.

Questions probables plus tard (posées au moment voulu, avec mesures) : chargement paresseux de WebView2 et des intégrations au démarrage (6.5).

### Décisions (2 décembre 2026)

L'utilisateur a validé toutes les recommandations : Q1 option 2 (masquage à l'export, sans changement de format), Q2 option 3 (cadres visibles) et
option 2 (sessions cachées), Q3 option 3, Q4 option 2 (préparée, non activée sans compte), Q5 option 2, Q6 option 1, Q7 : sélection multiple,
aperçu avant restauration et bascule à deux états (clé facultative `States` acceptée). Ordre de départ : lots 1 à 3. Chaque décision qui
modifie un choix existant fera l'objet d'un ADR dans le lot qui l'applique.

Lots 4 et 7 (3 décembre 2026) : une version dont le premier démarrage échoue est restaurée puis marquée ignorée (`IgnoredVersion`, état des mises à jour)
avec un bandeau, seule la suivante est proposée ; clé facultative `LogLevel` acceptée dans `config.json` (la variable d'environnement reste prioritaire) ;
échelle de 6 styles typographiques acceptée (écarts de 1 à 2 px) ; carte de choix de l'écran au premier lancement à plusieurs écrans **et** quand l'écran
enregistré a disparu alors qu'un autre est branché.

Lots 5, 6, 8 et 9 (3 décembre 2026) : actions groupées Supprimer, Déplacer vers…, Couleur, Copier / Dupliquer (une étape d'annulation chacune), pas de
glisser de groupe ; authentification de base des cadres visibles saisie dans le dialogue du deck, jamais mémorisée (refusée dans les sessions cachées) ;
masquage à l'export des webhooks connus (Discord, Slack, Teams), des en-têtes `Authorization`, `X-Api-Key`, `Cookie` et des paramètres d'URL `token`,
`key`, `secret`, `password` ; paquets mis à jour y compris en version majeure, un commit par paquet ; aperçu avant restauration = résumé des différences
et rendu de la première page ; état des bascules conservé hors `config.json` (`state.json`, hors historique) ; une bascule peut suivre une valeur
d'intégration dès la v2.0 (clé facultative de source acceptée, en plus de `States`).

## 11. Plan en lots

Ordre : valeur pour l'usage quotidien d'abord, risque croissant. Chaque lot = petits commits, tests, `CHANGELOG.md`, documentation.

| Ordre | Lot | Contenu | Constats | Dépend de |
|---|---|---|---|---|
| 1 | Toucher et navigation | État « appuyé » au doigt, tuiles réutilisées à la navigation, onglets mis à jour en place, onglet actif visible, fil d'Ariane, transition ≤ 200 ms, animations Windows suivies, cycle du thème ; mesures harnais (latence appui → image, coût de navigation avec rendu) | 1.1-1.10 | rien |
| 2 | Édition sans friction | Suppression + bandeau « Annuler », catalogue (pertinence, fautes, intégrations non connectées), icônes (mots français, emoji, recadrage), clavier (flèches, Échap), poignées 36 DIP | 2.2-2.8 | rien |
| 3 | Stabilité | Message d'erreur humain, rapport de plantage, `Mount`, inventaire des tâches non observées, désabonnements, tests disque, `LoadTests` étendus, temps jusqu'au premier rendu | 4.1, 4.2, 6.1-6.6 | rien (question éventuelle sur 6.5) |
| 4 | Mise en production | Tâches de l'installateur à la mise à jour, retour arrière au premier démarrage raté, liste de contrôle de publication ; signature préparée | 8.1-8.3 | Q4 pour la signature seulement |
| 5 | Sélection multiple | Sélection, opérations groupées du document, libellés d'annulation | 2.1 | Q5 |
| 6 | Pages web | Dialogues JavaScript, schémas externes, authentification de base, iframes | 7.1-7.3 | Q2, Q3 |
| 7 | Finition visuelle | Styles typographiques, couleurs en dur, contrastes des états, paramètres (navigation, recherche, dialogues intégrés), premier lancement, captures par thème | 3.1-3.6, 4.3, 4.4 | Q6 |
| 8 | Sécurité et documentation | Webhooks, `SECURITY.md` exact, `FEATURE_PARITY.md`, paquets | 7.4-7.6 | Q1 |
| 9+ | Fonctionnalités validées | Une par lot | §5 | Q7 |

Sans réponse, je commence par les lots 1, 2 et 3, qui ne dépendent d'aucune question.

## 12. Avancement (lots 1 à 9)

| Constat | État | Preuve |
|---|---|---|
| 1.1 retour visuel au doigt | Corrigé (`Behaviors/TouchPress`) | `TouchFeedbackTests` ; captures [`lot1-appui-onglets-*.png`](images/audit3/) |
| 1.2, 1.3 tuiles et onglets recréés | Corrigé | `NavigationFluencyTests` ; mesure ci-dessous |
| 1.4, 1.6, 1.7, 1.8, 1.9 | Corrigés | `NavigationFluencyTests` |
| 1.5, 1.10 onglet actif, défilement au doigt | Corrigés (fondu au bord, glissé traité par le deck) | `NavigationFluencyTests` |
| 2.2 à 2.8 | Corrigés | `EditingFrictionTests`, `EditShortcutsTests`, `UiTests` ; captures [`lot2-catalogue-icones-*.png`](images/audit3/) |
| 2.1 sélection multiple | Fait (lot 5, ADR 0040) | `GroupOperationTests`, `MultiSelectUiTests` ; captures [`lot5-selection-*.png`](images/audit3/) |
| 4.1, 4.2 erreurs lisibles, rapport de plantage | Corrigés | `CrashReportTests` |
| 6.1, 6.3 `async void`, désabonnements | Corrigés ; test d'architecture | `ArchitectureTests.NoAsyncVoidOutsideEventHandlers` |
| 6.2 tâches non attendues | Inventaire fait : les 30 sites se protègent (try/catch, résultat typé) sauf `Mount`, corrigé | lecture, voir ci-dessous |
| 6.4 tests de charge | Étendus (session longue avec rendu, rechargements, veille, écrans, intégration instable) : mémoire, threads, handles et erreurs de liaison vérifiés. Pas de seuil de durée dans la session longue : dans la suite complète, les fenêtres laissées par d'autres scénarios faussent la mesure (moins de 50 ms seul, plusieurs centaines dans la suite) ; la durée est mesurée à part (banc d'essai, test ViewModel). Le harnais libère désormais les decks qu'il crée | `LoadTests`, `StabilityTests`, `UiHarness` |
| 6.5 démarrage | Mesure ajoutée (journal et diagnostic) ; pas de mesure sur la vraie machine | `App.StartupMilliseconds` |
| 6.6 disque | Lecture seule et `Icons\` supprimé testés ; un défaut trouvé et corrigé (journal inondé, message brut) | `DiskFailureTests` |
| 6.7 (nouveau) case qui change de sorte | Trouvé par la session longue : une touche remplacée par une case vide gardait un instant le gabarit de la touche (une vingtaine d'erreurs de liaison par case et par changement de page, présent en 1.5.2). Corrigé ; le test vérifie l'absence d'erreur de liaison | `LoadTests` : +16 Mo pour 1 000 pages dans le harnais avant (liste des erreurs captées par le harnais), +0,5 Mo après |

**Mesure de navigation** (`BenchmarkTests.DeckNavigationBenchmark`, hors écran, Release, deux pages de 32 touches, 1920×1080, mise en page comprise, rendu du compositeur non compté) :

| | Médiane | Maximum |
|---|---|---|
| Avant (1.5.2) | 38,4 ms | 89,0 ms |
| Après le lot 1 | 21,9 ms | 38,2 ms |
| dont ViewModel (calcul des faces, rendu impératif de `TileFace`) | 11,3 ms | 31,3 ms |
| Appui au doigt jusqu'à la mise en page | 0,2 ms | 9 ms |

Le changement de page reste au-dessus d'une image à 60 Hz (16,7 ms) dans ce harnais ; le reste est le calcul et le dessin des faces. Non mesuré sur l'écran tactile réel.

**Inventaire des tâches lancées sans attente (6.2)** : `LocalApiServer.ServeAsync`, `LevelTarget.LoopAsync`, `PolledHttpIntegration`, `Google`, `Obs`, `Teams`,
`WindowsSystem`, `ForegroundWatcher`, `ConfigPersistence.WriteLoop`, `UpdateService`, `WebNotificationWatcher` (6 sites), `DataWidgetViewModel.RunAsync`,
`SettingsViewModel` (restauration, suppression de sauvegarde, protégées dans `TransferService` et par `try`), `MainViewModel` (`RunTileAsync`, `RunDetachedAsync`,
`FlashAsync` : résultat typé du moteur, sans exception attendue), `IconStore.PreloadAsync` (liste déjà copiée, `Load` protégé). Tous se protègent ;
seul `WebWidgetView.Mount` (`async void`, code hors `try`) ne l'était pas.

Choix existant non remis en cause pendant ces lots : aucun. Pas de nouvelle question.

**Lots 4 à 9** (3 décembre 2026) :

| Constat | État | Preuve |
|---|---|---|
| 8.1 tâches rejouées à la mise à jour | Corrigé (`/MERGETASKS`) | `UpdateApplierTests` |
| 8.2 retour arrière au premier démarrage | Fait, version ignorée (ADR 0038) | `UpdateApplierTests` (arrêt, blocage), `UpdateServiceTests` |
| 8.3 liste de contrôle | Faite | `docs/RELEASING.md` |
| Q4 signature | Préparée, inactive sans compte | `installer/sign.ps1`, `release.yml` |
| 3.1 typographie | Six tailles nommées ; un test refuse les tailles en dur | `ResourceTests.NoTextBlockHasAHardCodedFontSize` |
| 3.2, 3.3 couleurs et états | Voiles de la couleur du contenu, contrastes des états testés par thème | `ThemeTests.TileStatesStayReadableAndVisibleInEveryTheme` |
| 3.4, 3.5 paramètres | Navigation, recherche, dialogues dans la fenêtre, niveau du journal (ADR 0039) | `VisualFinishUiTests` ; captures [`lot7-parametres-*.png`](images/audit3/) |
| 3.6 matrice des touches | Faite ; défaut trouvé : icône blanche sur touche très claire, corrigé | `ShotOfTheHardTilesOnEveryGrid` ; captures [`lot7-touches-*.png`](images/audit3/) |
| 4.3 choix de l'écran | Fait (premier lancement, écran disparu) | `ScreenPromptTests`, `VisualFinishUiTests` |
| 4.4 noms d'automatisation | Déjà couverts (deck, panneaux, paramètres) ; la nouvelle navigation y passe | `AccessibilityTests` |
| 7.1-7.3 pages web | Faits (ADR 0041) | `WebPagePolicyTests`, `WebPageDialogTests` (vrai WebView2 hors écran) |
| 7.4 webhooks | Masqués à l'export (Q1) | `ExportRedactorTests` |
| 7.5, 7.6 SECURITY.md | À jour | — |
| Q7 bascule, aperçu de restauration | Faits (ADR 0042) | `ToggleStatesTests`, `RestorePreviewTests` ; capture [`lot9-apercu-restauration.png`](images/audit3/) |

Bilan : [phase-audit3-report.md](phase-audit3-report.md).
