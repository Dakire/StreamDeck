# 0043 — Paramètres : une section à la fois

- **Statut** : acceptée.
- **Date** : 25 décembre 2026.
- Complète l'ADR 0039 : la fenêtre, la recherche et les dialogues restent ; seul le défilement jusqu'à la section est remplacé.

## Contexte

Toutes les sections se suivaient dans une seule page. Les intégrations, toutes dépliées, en occupaient la plus grande part : la liste de gauche faisait
défiler une page très longue, et l'on ne voyait pas où une section finissait.

## Décision

1. **Une section à la fois** : la liste choisit la section affichée. Une désélection garde la dernière, la page n'est jamais vide.
2. **La recherche affiche toutes les sections qui correspondent**, à la suite ; l'effacer ramène à la section choisie. Ctrl + F y place le curseur.
3. **Dix sections** : Apparence, Écran et grille (avec les appareils), Toucher, Intégrations, Démarrage et économie, Sauvegardes, Mises à jour, Raccourcis clavier,
   Diagnostic, À propos. L'ordre des cartes suit celui de la liste.
4. **Intégrations repliées** : l'en-tête garde le nom, l'état et l'interrupteur ; le détail s'ouvre par le chevron, ou à l'activation.
5. **Ouverture sur une section** : `IAppWindows.OpenSettings(section)` sert aux entrées qui visent un réglage précis (mise à jour, diagnostic, intégrations).
   Un identifiant inconnu est ignoré.

## Conséquences

- Aucune clé de `config.json` ne change.
- Un test qui parcourt toute la fenêtre passe par `SettingsNavigationTests.WithEverySection` : sinon il ne verrait que la section affichée.
