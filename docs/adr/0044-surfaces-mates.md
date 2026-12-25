# 0044 — Surfaces en aplat, coins nets, traits remplacés par le ton

- **Statut** : acceptée (demande de l'utilisateur : moderniser l'interface).
- **Date** : 25 décembre 2026.
- Complète l'ADR 0026 : la disposition, la couleur source et les tailles tactiles ne changent pas.

## Décision

1. **Aplats** : le corps d'une touche et sa pastille d'icône n'ont plus de dégradé. La pastille porte la couleur exacte choisie par l'utilisateur.
2. **Teinte selon la couleur** (`Theme.TileFillColor`) : 27 % en sombre, 17 % en clair, réduite jusqu'au cinquième pour une couleur presque grise. Une touche
   grise reste une surface neutre au lieu d'un gris terne.
3. **Liseré `DeckEdge`** au lieu de `DeckLine` autour des touches, du dock, des cartes et des panneaux : à peine visible, le ton sépare les surfaces.
   En contraste élevé, où toutes les surfaces ont la même couleur, c'est le trait plein du système. Les menus et les dialogues, posés au-dessus du reste, gardent `DeckLine`.
4. **Coins** : touches 12 à 24 (30 avant), dock et onglets en rectangle arrondi plutôt qu'en pilule, panneaux 16, menu 16, dialogue 20.

## Conséquences

- Aucune clé de `config.json` ne change ; les couleurs des boutons sont gardées telles quelles.
- Le contraste du titre sur le corps teinté reste testé (4,5 : 1) pour toutes les couleurs proposées.
