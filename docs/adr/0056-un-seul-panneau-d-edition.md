# 0056 — Un seul panneau d'édition, menu à côté de la case

- **Statut** : acceptée (propositions A et D choisies sur maquettes).
- **Date** : 26 décembre 2026.
- Remplace la disposition des panneaux de l'ADR 0026 et la place du menu de l'ADR 0013 (le menu reste dans le deck, jamais une fenêtre séparée).

## Contexte

Le mode édition entourait la grille : catalogue à droite, propriétés en dessous. Les touches rétrécissaient, le regard passait d'un panneau à l'autre, et deux paires de boutons
(*Annuler / Enregistrer* pour la case, *Tout annuler / Terminer* pour l'édition) se confondaient. Le clic droit ouvrait une feuille en bas du deck, loin de la case visée.

## Décision

1. **Un seul panneau, à droite**. Rien de choisi ou case vide : le catalogue. Une touche choisie : ses réglages, en trois onglets *Action*, *Apparence*, *Options*.
2. **Plus de bouton *Enregistrer***. Une saisie est écrite quand on quitte le champ, change de case ou d'onglet ; *Annuler* et *Rétablir* du dock couvrent les erreurs.
3. **Catalogue par catégories** : recherche, actions récentes, puis une tuile par catégorie qui s'ouvre à la place de la liste.
4. **Étapes en cartes** : une seule ouverte à la fois.
5. ***Tester*** exécute la touche affichée sans quitter l'édition : la fenêtre redevient non activable le temps de l'essai (ADR 0015), un second appui arrête une longue macro.
6. **Menu à côté de sa case** (`Controls/MenuHost`, règle pure `MenuPlacement.Near`) : à droite, sinon à gauche, toujours dans la fenêtre et sous la barre du haut. Touche existante : titre,
   couleur, copier, couper, dupliquer, supprimer. Case vide : recherche, actions récentes ou courantes, dossier, coller. La case visée est entourée.
7. **Champ du menu** : hors édition, le deck ne devient activable que si l'on touche un champ, et rend le clavier à la fermeture du menu.
8. **Petite fenêtre** (moins de 800 px) : le panneau se pose sur la grille, seulement quand une case est choisie ; *Revenir à la grille* le referme.

## Conséquences

- Les clés `InspectorHeight`, `CatalogCollapsed` et `InspectorCollapsed` restent lues et conservées, mais n'ont plus d'effet. Aucune clé n'est ajoutée ; `CatalogWidth` garde la largeur du panneau.
- *Tout annuler* passe dans le menu « … » du dock, avec les options de la page.
- Placement, tailles et débordements sont vérifiés par `SinglePanelTests` dans les quatre thèmes et à 640, 1024 et 1280 px de large.
