# 0052 — Deck au repos, démarrage et gestes sans fenêtre

- **Statut** : acceptée (demande de l'utilisateur : démarrage, changement de page, consommation deck masqué, découpage des gros fichiers).
- **Date** : 26 décembre 2026.

## Contexte

Une page web animée continuait à se dessiner sous un deck réduit (90 images par seconde, environ 0,36 s de processeur par seconde). La session verrouillée comptait comme un
deck visible. À l'inverse, un minuteur lancé par l'utilisateur ne sonnait pas tant que le deck était masqué. Au démarrage, les pages cachées des badges s'ouvraient
avant le premier affichage. Les gestes du doigt étaient mêlés aux appels Win32 et ne se testaient qu'avec une fenêtre.

## Décision

1. **Au repos** : fenêtre réduite ou masquée, ou session verrouillée (`SessionLock`), sans téléphone connecté. `MainViewModel.Activity.cs` décide seul ; `IsActive` est notifié.
2. **S'arrêtent** : pages web (masquées, donc suspendues), horloges, relevés des widgets, suivi du programme au premier plan, chien de garde (il ne mesure plus rien d'utile).
   **Continuent** : raccourcis globaux, minuteurs lancés par l'utilisateur, badges de la barre des tâches, télécommande, vérification quotidienne des mises à jour.
3. **Au retour**, tout est relu avant que l'utilisateur ne regarde ; un minuteur terminé pendant l'absence est annoncé de nouveau.
4. **Démarrage** : les pages cachées des badges attendent le premier moment calme après l'affichage du deck.
5. **Changement de page** : `LayoutMetrics` se compare par valeur. À grille égale, plus aucune liaison de dimension n'est réévaluée ; une touche identique n'est pas redessinée.
6. **Gestes** : `TouchGestures` reconnaît appui, appui long, soulèvement, balayage, onglets et barre, sans WPF affiché ni Win32. La fenêtre fournit l'élément sous le doigt et
   réalise les effets (`ITouchSurface`, `MainWindow.TouchSurface.cs`). Comportement inchangé.

## Mesuré, puis écarté

- Charger les intégrations éteintes à la demande : environ 11 ms au total sur un démarrage de plus de 500 ms, compilation comprise.
- Charger WebView2 à la demande : la bibliothèque coûte 0,6 ms, et le navigateur ne s'ouvre déjà que pour une page.
- Retarder la page web visible : aucun gain (778 ms contre 776 ms).

## Conséquences

- Une nouvelle minuterie du deck doit suivre `IsActive`, ou justifier qu'elle continue. `HiddenDeckTimerTests` surveille les minuteries.
- Un nouveau geste s'écrit dans `TouchGestures`, avec un test sur une surface fictive.
- `HiddenDeckBenchmarks` et `DeckNavigationBenchmark` refont les mesures (variable `STREAMDAK_BENCH`).
