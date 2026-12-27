# Todo d'amélioration de StreamDak

État au 26 décembre 2026, version 2.4.0. Issue d'une lecture du code, de l'installateur, de la CI, des audits précédents et des captures hors écran.

- **Taille** : S (un petit commit), M (plusieurs commits), L (chantier, avec ADR).
- **Accord** : 🔒 demande une décision de l'utilisateur avant de commencer (format de `config.json`, coût, réglage du dépôt, périmètre).
- « Supposé » : vraisemblable mais pas mesuré ni reproduit.

## 1. Défauts à corriger d'abord

- [x] **1.1 Signature qui échouerait le jour de son activation** (S). `release.yml` ligne 62 : `-match '\x64\'` est une expression régulière invalide (PowerShell : « Illegal \ at end of pattern »). Sans effet aujourd'hui, l'étape est inactive. Écrire `-match '\\x64\\'`.
- [x] **1.2 Message d'erreur d'un script parfois perdu** (S). `WindowsPlatform.RunScriptObserved` n'attend que 700 ms les dernières lignes après la fin du script. La CI du commit `21da164` (documentation seule) a échoué sur `ARealPowerShellCommandIsObservedWithItsExitCode`, avec un message vide au lieu de « panne disque ». Cause supposée : ce délai, dépassé sur une machine chargée. Attendre plus longtemps quand le script a échoué et n'a encore rien dit.
- [x] **1.3 Documentation des plugins fausse** (S). `docs/plugins.md` ligne 14 : le chemin `plugins\trusted.json` s'affiche avec une tabulation. Dernière ligne : elle dit le plugin verrouillé pendant l'exécution, alors que les bibliothèques sont chargées depuis la mémoire (`LoadFromStream`) ; il reste nécessaire de redémarrer. À vérifier puis corriger.
- [x] **1.4 Second test instable** (S). `SettingsNavigationTests.TheUpdateEntryOfTheDeckMenuOpensTheUpdatesSection` a échoué une fois en CI le 25 décembre. Vérifier si un commit suivant l'a corrigé, sinon trouver la cause.

## 2. Essais réels, à faire par l'utilisateur

Rien de ceci n'a pu être vérifié par les tests automatiques.

- [x] **2.1** Discord (nouvelle version) : bouton *Autoriser*, puis couper et rétablir le micro.
- [x] **2.2** Téléphone : latence ressentie, installation du certificat sur Android et iPhone.
- [x] **2.3** « Toujours au premier plan » décoché : le deck reste derrière les autres fenêtres.
- [ ] **2.4** Mise à jour intégrée d'une version à la suivante, sans gel de l'interface.
- [ ] **2.5** Deux écrans : débranchement, rebranchement, mise à l'échelle différente.
- [ ] **2.6** Relever dans le journal le temps de démarrage et la mémoire avec et sans pages web : ces chiffres décident de 5.2.

## 3. Installation et mise à jour

- [ ] **3.1 Signer les installateurs** (M). Écarté par l'utilisateur le 25 décembre 2026. Windows SmartScreen avertit à chaque installation. Azure Trusted Signing est préparé ; il manque un compte, payant. Dépend de 1.1.
- [x] **3.2 Alléger la publication** (S). 243 Mo une fois installé. 13 dossiers de langues (18 Mo) sont publiés alors que l'interface est en français : `SatelliteResourceLanguages=fr`.
- [x] **3.3 Retirer 55 Mo de Windows SDK** (M). `Microsoft.Windows.SDK.NET.dll` ne sert qu'à `WindowsProbe.cs` (média en cours). Un accès COM direct l'éviterait. À peser contre la simplicité actuelle.
- [x] **3.4 Désinstallation plus prudente** (S). `[UninstallDelete]` efface tout le dossier d'installation. Si l'utilisateur a choisi un dossier qui contenait déjà des fichiers, ils partent avec. Ne supprimer que les fichiers posés.
- [x] **3.5 Variante sans runtime** (S). Si .NET 10 manque, proposer d'ouvrir la page de téléchargement au lieu d'afficher seulement l'adresse.
- [ ] **3.6 Publier sur winget** (M) 🔒. Installation et mise à jour en une commande. Plus simple après 3.1. Préparé (`installer/winget.ps1`), demande envoyée le 26 décembre 2026 pour la 2.2.0 (microsoft/winget-pkgs#517951) : validation automatique réussie, en attente de l'approbation d'un modérateur. Manifestes de la 2.4.0 prêts en local (`artifacts/winget/`, ignoré par git), à envoyer dans une demande séparée après la fusion.
- [ ] **3.7 ARM64 natif** (M) 🔒. L'installateur n'accepte que x64 et l'émulation. Utile seulement si un tel PC est visé.
- [x] **3.8 Pare-feu et télécommande** (S). Vérifier ce que voit l'utilisateur quand Windows bloque le port, et l'expliquer dans Paramètres › Téléphone. Pas de règle ajoutée sans accord.

## 4. Langue

- [x] **4.1 Décider : français seul, ou anglais aussi**. Décidé : plusieurs langues. Aucun fichier de ressources n'existe ; plus de 2 000 textes sont dans le code et le XAML. L'anglais est le chantier le plus long de cette liste.
- [x] **4.2 Sortir les textes du code** (L). Anglais complet : application, intégrations, page du téléphone, installateur (ADR 0047). Un test refuse un texte non traduit. Allemand, espagnol et italien ajoutés en 2.2.0 (un fichier `Core/Languages/<code>.json` chacun).
- [x] **4.3 Raccourcis affichés en français** (S). L'éditeur montre `ctrl+shift+esc` ; afficher « Ctrl + Maj + Échap » sans changer la valeur enregistrée.
- [x] **4.4 Une seule façon de s'adresser à l'utilisateur** (S). L'application tutoie, la FAQ du README vouvoie.
- [ ] **4.5 Relecture par des personnes de langue maternelle** (S). Allemand, espagnol et italien : surtout les menus d'autres logiciels (OBS, Discord, Teams, Notion, Android, iOS), écrits de mémoire.
- [ ] **4.6 Titres longs sur un widget 1 × 1** (S). En espagnol et en allemand, certains titres et messages d'aide sont coupés.

## 5. Performance

- [x] **5.1 Première ouverture des paramètres** (M). Environ 0,65 s à froid ici, 0,6 à 2,7 s dans le journal de l'utilisateur. Construire chaque section au moment où elle s'affiche.
- [x] **5.2 Démarrage** (M). Charger WebView2 et les intégrations désactivées à la demande. À décider avec les mesures de 2.6.
- [x] **5.3 Changement de page** (M). 22 ms en médiane, plus d'une image à 60 Hz. Ne redessiner que les touches qui changent.
- [x] **5.4 Consommation deck masqué** (S). Mesurer le processeur au repos, puis espacer les relevés encore actifs.
- [ ] **5.5 Relevés des intégrations au retour du deck** (S). `PolledHttpIntegration` attend son prochain relevé au lieu de repartir tout de suite ; `ObsIntegration` relève toutes les 2 s même deck masqué.

## 6. Architecture et code

- [x] **6.1 Continuer à découper `MainViewModel`** (M). 1 085 lignes dans son fichier principal, malgré les extractions déjà faites. Candidats : dossiers et navigation, menus.
- [x] **6.2 Découper `EditorViewModel`** (M). 998 lignes.
- [x] **6.3 Une vue par section des paramètres** (M). `SettingsWindow.xaml` fait 848 lignes. À faire avec 5.1.
- [x] **6.4 Isoler le toucher** (M). `MainWindow.Touch.cs` fait 712 lignes ; sortir la reconnaissance des gestes dans une classe testable sans fenêtre.
- [ ] **6.5 Revoir les 40 `catch (Exception)` sans filtre** (S). Garder ceux qui protègent le démarrage ou le journal, préciser les autres.
- [ ] **6.6 Accès à `Application.Current`** (S). 23 usages ; les remplacer par l'injection là où c'est possible.

## 7. Interface et expérience

- [x] **7.1 Clarifier les boutons du mode édition** (M). *Annuler / Enregistrer* (la case) et *Quitter / Terminer* (toute l'édition) sont visibles en même temps et se confondent. Proposition : n'afficher la première paire que s'il y a une modification en attente, et renommer *Quitter* en « Tout annuler ».
- [x] **7.2 Catalogue plus court** (M). Plus de dix catégories repliées. Mettre en tête les actions récentes et regrouper à part les intégrations non activées.
- [x] **7.3 Noms de catégories** (S). « Applications » et « Applications cibles » se confondent ; la seconde contient des raccourcis propres à un logiciel.
- [x] **7.4 Panneau de propriétés** (M). À 1600 × 900, une seule étape d'une macro est visible en entier. Réduire les étapes non sélectionnées à une ligne.
- [x] **7.5 Intégrations** (S). Dans les paramètres, placer les intégrations activées en premier et signaler les logiciels détectés sur le PC.
- [x] **7.6 Premier lancement** (M). Seul le choix de l'écran est guidé. Ajouter un accueil court : écran, thème, modèle de page, téléphone.
- [x] **7.7 Page de départ** (S). Remplacer le bouton d'exemple « Script PS » par une action plus parlante.
- [ ] **7.8 Lecteur d'écran** (S). Les noms sont testés automatiquement ; faire un vrai passage avec le Narrateur.
- [ ] **7.9 Second état d'une bascule** (M). Ses étapes ne s'éditent que dans `config.json` ; les ajouter à l'inspecteur.

## 8. Plugins

- [x] **8.1 Gérer les plugins dans les paramètres** (M). Aujourd'hui, il faut recopier une empreinte du journal dans `trusted.json`. Afficher les plugins trouvés, leur empreinte et leur état, avec un bouton *Autoriser* suivi d'une confirmation claire.
- [x] **8.2 Version de l'interface de programmation** (S). Un plugin compilé pour une version incompatible doit être refusé avec un message précis.
- [x] **8.3 Manifeste** (M). Nom, auteur, version et description, affichés avant l'autorisation.
- [ ] **8.4 Plugins sans code** (L) 🔒. Un fichier JSON décrivant des actions `script` paramétrées. Prévu pour la v2.1, non fait.
- [ ] **8.5 Widgets apportés par un plugin** (L) 🔒. Un plugin n'apporte aujourd'hui que des intégrations.

## 9. Actions et intégrations

- [x] **9.1 Répétitions et conditions dans les macros** (L) 🔒. Prévues pour la v2.1, non faites. Nouvelles clés dans `config.json`.
- [x] **9.2 Couverture des connecteurs** (M). Twitch et Notion n'apparaissent chacun que dans un fichier de tests. Ajouter panne, jeton expiré et limite de requêtes.
- [x] **9.3 Aide de connexion** (S). Pour chaque intégration, un message d'échec qui dit quoi faire, comme pour Discord.
- [ ] **9.4 Arrêt d'une macro par l'API locale** (S). La touche, le raccourci global et le téléphone savent l'arrêter, pas l'API.

## 10. Télécommande

- [x] **10.1 Tester la page du téléphone en CI** (M). `app.js` (261 lignes) n'est essayé qu'à la main : appuis, coupure, reconnexion.
- [ ] **10.2 Coupure silencieuse** (S). Observée une fois, jamais reproduite ; un filet existe. Consigner les reconnexions pour la comprendre si elle revient.
- [ ] **10.3 Échec TLS passager** (S). Au premier chargement de la page du téléphone, Chromium abandonne parfois la négociation (2 fois sur 150 dans les tests) ; recharger suffit. Cause à trouver.

## 11. Sécurité

- [x] **11.1 Webhooks en clair dans `config.json`** (M) 🔒. Masqués à l'export seulement. Les chiffrer (DPAPI) change le format.
- [x] **11.2 Protections gratuites de GitHub** (S) 🔒. Détection de secrets, blocage à la poussée et correctifs Dependabot sont désactivés sur ce dépôt public.
- [x] **11.3 Protéger `main`** (S) 🔒. Interdire la poussée forcée et la suppression, sans gêner les poussées directes.
- [ ] **11.4 Preuve d'origine des installateurs** (S). Attestation GitHub et liste des composants (SBOM) à chaque release.
- [ ] **11.5 Analyse CodeQL** (S). C# et JavaScript, chaque semaine et à chaque demande de fusion.

## 12. Tests et CI

- [x] **12.1 Contrôle des dépendances vulnérables** (S). Il cherche une phrase anglaise et ne couvre pas le projet de tests. Lire la sortie JSON de `dotnet list package`.
- [ ] **12.2 Attentes fixes dans les tests** (M). 126 `Task.Delay` ou `Thread.Sleep`. Attendre une condition, en commençant par les tests déjà instables. En partie fait (`Eventually`) ; restent les attentes d'animation des tests de rendu.
- [x] **12.3 Mesurer la couverture** (S). Aucun chiffre aujourd'hui ; l'utiliser pour trouver les trous, pas comme seuil.
- [x] **12.4 Paquets** (S). WebView2 a une version plus récente.

## 13. Documentation et dépôt

- [x] **13.1 Choisir une licence** (S). Propriétaire, tous droits réservés (`LICENSE.txt`), avec les licences des composants tiers (`THIRD-PARTY-NOTICES.txt`).
- [ ] **13.2 Présentation GitHub** (S) 🔒. Description et sujets vides.
- [x] **13.3 `FEATURE_PARITY.md`** (S). Arrêté au 3 décembre : il manque la télécommande, et les reports « pour la v2.1 » sont à revoir.
- [x] **13.4 `SECURITY.md`** (S). Mêmes mentions « proposé pour la v2.1 » dépassées ; la CI fixe désormais la version d'Inno Setup, contrairement à ce que dit la ligne 135.
- [ ] **13.5 Modèles de ticket** (S). Un modèle de bogue qui demande la version et le diagnostic copié.
- [ ] **13.6 Archiver les anciens audits** (S). Déplacer `AUDIT-2`, `AUDIT-3` et leurs rapports dans un dossier d'archives, en corrigeant les liens.

## Ordre proposé

1. **2.1.5 (fiabilité) et 2.1.6 (anglais)** : fait (section 1, 3.2, 3.4, 12.1, 12.4, 13.3, 13.4, touches Discord).
2. **2.2.0, autres langues et confort** : fait (sections 4 et 5, 6.1 à 6.4, 7.1 à 7.7, 8.1 à 8.3, 9.1 à 9.3, 10.1, 11.1).
3. **2.3.0, nouvelle interface** : fait (ADR 0055).
4. **2.4.0, mode édition et menu des cases** : fait (ADR 0056).
5. **Ensuite, selon les décisions** : winget (3.6, après la publication), essais réels de la section 2, restes 5.5, 7.9 et 9.4.
