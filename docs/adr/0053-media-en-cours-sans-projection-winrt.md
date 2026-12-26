# 0053 — Projection WinRT de .NET réduite, média en cours sans elle

- **Statut** : acceptée (demande de l'utilisateur : installation plus légère).
- **Date** : 26 décembre 2026.

## Contexte

La cible `net10.0-windows10.0.19041.0` ajoute `Microsoft.Windows.SDK.NET.dll` à l'application : 55 Mo une fois précompilée, le plus gros fichier installé.
Deux usages seulement : lire et commander le média en cours, et afficher les pages web. Le contrôle `WebView2CompositionControl` (ADR 0036) reçoit l'image de la
page par quelques types WinRT : sans ce fichier, ouvrir une page web **arrête l'application**.

## Décision

1. **Appels directs** des interfaces WinRT publiques `GlobalSystemMediaTransportControlsSession*` par le rang de leurs méthodes
   (`Platform/Windows/WinRtObject.cs`, `NativeMediaSession.cs`) ; rangs et identifiants repris de `windows.media.control.h` (SDK Windows).
   Une interface WinRT publiée ne change jamais.
2. **Mémoire** : chaque référence est un `SafeHandle`. Elle est libérée une seule fois, même après une erreur ou pendant un appel.
3. **Attente** d'une opération asynchrone en relisant son état toutes les millisecondes, 5 s au plus. Pas de rappel COM : aucun objet .NET n'est exposé.
   Appels sur le pool de threads, jamais sur celui de l'interface.
4. **Erreurs** : classe absente (Windows sans composants média), service redémarré ou application figée donnent une exception ordinaire ; le gestionnaire est
   redemandé à l'appel suivant et le relevé du processeur et de la mémoire continue.
5. **Projection réduite** : `installer/TrimWindowsProjection.targets` passe le fichier dans l'éditeur de liens officiel de .NET (ILLink, version fixée), qui ne garde que
   les types atteints par `Microsoft.Web.WebView2.Wpf.dll`. Aucun autre fichier n'est modifié ni recopié. Fait à **chaque compilation** : les tests, Visual Studio et
   l'installation utilisent le même fichier, et une mise à jour de WebView2 refait la réduction.
6. **Garde-fous** : `ArchitectureTests` échoue si le fichier manque ou s'il est entier ; `WebTouchTests.ThePageIsReallyDrawnInTheFrame` vérifie la couleur de la page affichée.

Écarté : interfaces `[ComImport]` (.NET ne gère plus `IInspectable`), générateur CsWinRT réduit à ces types (dépendance de compilation de plus) ; publication entièrement réduite (`PublishTrimmed`), non prise en charge par WPF ; retrait complet du fichier, essayé : les pages web plantent.

## Conséquences

- `Microsoft.Windows.SDK.NET.dll` : 24,9 → 0,14 Mo avant précompilation. Application publiée : 237,1 → 182,1 Mo (avec runtime), 46,0 → 21,3 Mo (sans runtime).
- Contrôle WebView2 comparé avec le fichier entier et le fichier réduit : affichage, 30 redimensionnements, masquage, zoom, retrait et retour, cinq recréations, mêmes résultats.
- La compilation télécharge `Microsoft.NET.ILLink.Tasks` (nuget.org), qui n'est ni référencé ni livré.
- Vérifié contre la projection sur un vrai média (mêmes titre, artiste, application et état), puis 2 000 lectures de suite sans hausse de mémoire ni de handles.
- `AllowUnsafeBlocks` dans `Platform/Windows/`. Une autre API WinRT s'ajouterait de la même façon ; au-delà de quelques méthodes, reconsidérer la projection.
