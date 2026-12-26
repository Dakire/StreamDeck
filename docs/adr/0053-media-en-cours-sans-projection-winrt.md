# 0053 — Média en cours sans la projection WinRT de .NET

- **Statut** : acceptée (demande de l'utilisateur : installation plus légère).
- **Date** : 26 décembre 2026.

## Contexte

La cible `net10.0-windows10.0.19041.0` ajoute `Microsoft.Windows.SDK.NET.dll` à l'application : 55 Mo une fois précompilée, le plus gros fichier installé.
Une seule classe s'en servait, pour lire le média en cours (titre, artiste, lecture) et envoyer lecture / suivant / précédent.

## Décision

1. **Appels directs** des interfaces WinRT publiques `GlobalSystemMediaTransportControlsSession*` par le rang de leurs méthodes
   (`Platform/Windows/WinRtObject.cs`, `NativeMediaSession.cs`) ; rangs et identifiants repris de `windows.media.control.h` (SDK Windows).
   Une interface WinRT publiée ne change jamais.
2. **Mémoire** : chaque référence est un `SafeHandle`. Elle est libérée une seule fois, même après une erreur ou pendant un appel.
3. **Attente** d'une opération asynchrone en relisant son état toutes les millisecondes, 5 s au plus. Pas de rappel COM : aucun objet .NET n'est exposé.
   Appels sur le pool de threads, jamais sur celui de l'interface.
4. **Erreurs** : classe absente (Windows sans composants média), service redémarré ou application figée donnent une exception ordinaire ; le gestionnaire est
   redemandé à l'appel suivant et le relevé du processeur et de la mémoire continue.
5. Toutes les cibles passent à `net10.0-windows`. `ArchitectureTests` échoue si la projection revient.

Écarté : interfaces `[ComImport]` (.NET ne gère plus `IInspectable`), générateur CsWinRT réduit à ces types (dépendance de compilation de plus, et `WinRT.Runtime.dll` resterait).

## Conséquences

- Application publiée : 237,1 → 180,2 Mo (avec runtime), 46,0 → 20,5 Mo (sans runtime).
- Vérifié contre la projection sur un vrai média (mêmes titre, artiste, application et état), puis 2 000 lectures de suite sans hausse de mémoire ni de handles.
- `AllowUnsafeBlocks` dans `Platform/Windows/`. Une autre API WinRT s'ajouterait de la même façon ; au-delà de quelques méthodes, reconsidérer la projection.
