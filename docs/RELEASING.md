# Publier une version

Dernière publiée : **2.2.0** (26 décembre 2026, pas de 2.1.4).

1. Mettre à jour `<Version>` dans `Directory.Build.props` et ajouter la section `## [x.y.z]` du `CHANGELOG.md` (elle devient le texte de la release).
2. Vérifier en local : `./build.ps1` (tests + installateurs + `checksums.txt`).
3. Commiter, puis poser le tag et le pousser :

   ```powershell
   git tag v2.1.3
   git push origin v2.1.3        # v2.2.0-beta.1 : publiée comme pré-version (canal bêta)
   ```

Le workflow `.github/workflows/release.yml` (sur un tag `vX.Y.Z` ou `vX.Y.Z-préversion`) compile, lance les tests (sauf si la CI de `main` les a déjà passés sur ce commit), construit les deux installateurs avec Inno Setup,
calcule les SHA-256 (`checksums.txt`, relus et recontrôlés), puis crée la release avec ces fichiers :

| Fichier | Rôle |
|---|---|
| `StreamDak-<version>-self-contained-Setup.exe` | installateur par défaut, runtime .NET embarqué |
| `StreamDak-<version>-framework-dependent-Setup.exe` | installateur léger |
| `checksums.txt` | `<sha256>  <fichier>` ; **obligatoire** : la mise à jour automatique refuse une release sans lui |

`build.ps1` pose `LICENSE.txt` et `THIRD-PARTY-NOTICES.txt` à côté du programme, et l'installateur affiche la licence (page sautée en mode silencieux : mise à jour
intégrée et winget). Si un fichier manque, l'installateur est construit sans lui, avec un avertissement.

Les noms de fichiers sont ceux que la mise à jour attend (`InstallFlavor.SetupName`) : ne pas les changer. L'application compare le tag à sa propre version (SemVer) ;
une pré-version (tag avec `-`) n'est proposée qu'au canal bêta.

**Signature de code** : sans certificat les installateurs ne sont pas signés (SmartScreen avertit). Pour signer en CI, importer le certificat dans le magasin du runner
et définir `SIGN_CERT_THUMBPRINT` ; remplacer la commande de construction par `./build.ps1 -Version … -Sign` (voir `docs/INSTALLATION.md`).
Une fois les releases signées, la mise à jour exige le même éditeur et refuse toute release qui perdrait sa signature.

**Dépôt des mises à jour** : `update.defaults.json` (livré avec l'application) désigne `Dakire/StreamDeck` ; un utilisateur ou un fork le change dans `%AppData%\StreamDak\update.json`
(`{ "owner": "…", "repo": "…" }`), sans toucher au code.

**Signature Azure Trusted Signing** (préparée, ADR 0038) : créer le compte et un profil de certificat « Public Trust », une application Entra avec le rôle
« Trusted Signing Certificate Profile Signer », puis dans le dépôt les variables `TRUSTED_SIGNING_ENDPOINT`, `TRUSTED_SIGNING_ACCOUNT`, `TRUSTED_SIGNING_PROFILE` et
les secrets `AZURE_TENANT_ID`, `AZURE_CLIENT_ID`, `AZURE_CLIENT_SECRET`. Le workflow signe dès que `TRUSTED_SIGNING_ACCOUNT` existe. À partir de la première release
signée, une release non signée ou d'un autre éditeur est refusée par la mise à jour : ne jamais revenir en arrière.

## winget

Seulement pour une version stable déjà publiée. Modèles dans `installer/winget/`, identifiant `Dakire.StreamDak`, installateur « self-contained ».

1. `./installer/winget.ps1 -Version 2.2.0` : lit la release, compare `checksums.txt` à la somme calculée par GitHub, écrit
   `artifacts/winget/manifests/d/Dakire/StreamDak/2.2.0/` et lance `winget validate`. N'envoie rien.
2. Vérifier que `LICENSE.txt` est sur `main` : les manifestes pointent dessus.
3. Copier ce dossier `manifests/…` dans un fork de `microsoft/winget-pkgs`, une branche par version, puis ouvrir la demande de fusion à la main.

Les versions suivantes se font de la même façon. Une installation faite par winget garde la mise à jour intégrée de StreamDak.

## Liste de contrôle avant de poser le tag

Automatique (le workflow refait les deux premiers) :

- [ ] `dotnet build -c Release` sans avertissement, `dotnet test tests/StreamDak.Tests` au vert.
- [ ] `./build.ps1` : deux installateurs et `checksums.txt`.
- [ ] `CHANGELOG.md` : section `## [x.y.z] — AAAA-MM-JJ` complète ; `<Version>` à jour dans `Directory.Build.props`.

À la main, sur un vrai poste (les tests rendent hors écran et ne remplacent pas ces vérifications) :

- [ ] **Focus** : ouvrir le Bloc-notes, toucher une touche « raccourci » du deck : le texte arrive dans le Bloc-notes, le deck ne prend pas le focus. Idem pendant
      qu'une page web est affichée dans le deck.
- [ ] **Toucher** : appui (état « appuyé » visible), appui long (menu), balayage de page, défilement des onglets, glisser en mode édition. Le curseur de la souris ne bouge pas.
- [ ] **Multi-écran** : deck en plein écran sur l'écran choisi ; débrancher puis rebrancher cet écran ; agrandir par Windows (Win+Haut).
- [ ] **Édition** : entrer et sortir du mode édition au doigt et au clavier ; saisie dans l'inspecteur ; le focus revient à l'application précédente.
- [ ] **Rechargement à chaud** : modifier `config.json` à la main, le deck suit sans redémarrer.
- [ ] **Installation neuve** (self-contained et framework-dependent) sur un compte sans `%AppData%\StreamDak` : profil d'exemple, choix de l'écran s'il y en a plusieurs.
- [ ] **Sans runtime .NET 10** (machine virtuelle neuve, installateur framework-dependent) : la question s'affiche, *Oui* ouvre la page de Microsoft ; avec
      `/VERYSILENT`, rien ne s'affiche et le code de retour n'est pas 0.
- [ ] **Pages web et média** sur la version installée : une page web s'affiche et répond au doigt ; lecture, suivant et précédent agissent sur le média en cours (ADR 0053).
- [ ] **Mise à jour depuis la version précédente** : *Installer maintenant* ; l'application se ferme et se relance dans la nouvelle version ; profils intacts ;
      démarrage avec Windows et raccourci du Bureau dans l'état choisi avant (pas rejoués). Consulter `%LocalAppData%\StreamDak\updates\update.log`.
- [ ] **Désinstallation** : le dossier d'installation disparaît, `%AppData%\StreamDak` reste.
- [ ] **SmartScreen / signature** (si signé) : propriétés du fichier › Signatures numériques, éditeur attendu.
- [ ] Release publiée : télécharger `checksums.txt` et un installateur, `Get-FileHash` concorde.
