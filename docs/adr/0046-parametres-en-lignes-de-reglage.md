# 0046 — Paramètres en lignes de réglage

- **Statut** : acceptée (demande de l'utilisateur : améliorer encore l'interface et les paramètres).
- **Date** : 25 décembre 2026.
- Complète les ADR 0043 (une section à la fois) et 0044 (aplats, coins nets).

## Décision

1. **Une ligne par réglage** (`Controls/SettingRow`) : icône, titre et explication à gauche, commande à droite. Avant, les interrupteurs étaient empilés à gauche
   et leur explication, détachée, se lisait comme celle du réglage suivant. Toucher la ligne n'importe où bascule son interrupteur.
2. **Accessibilité** : la commande reprend le titre et l'explication de sa ligne (nom et aide UI Automation), sauf si elle a son propre nom.
3. **Section sans cadre** : un grand titre, puis des lignes et des cartes. Les cadres ne s'emboîtent plus. Même règle dans l'inspecteur du mode édition.
4. **`DeckCard`** : fond de ces cartes, blanc en thème clair (elles paraissaient grises et inactives), ton du panneau en sombre, fond du système en contraste élevé.
5. **Fenêtre étroite** : une liste déroulante passe sous le texte (`SettingRow.IsStacked`) au lieu de l'écraser.
6. **Coins** : 8 px pour les champs et boutons de WPF-UI (`ControlCornerRadius`), 10 px pour les pastilles de l'éditeur.

## Icônes que la bibliothèque ne sait pas dessiner

WPF-UI 4.3 coupe en deux le code des icônes placées au-delà de U+FFFF (577 icônes de 24 px) et affiche une lettre au hasard. `IconCatalog.CanDraw` les écarte du sélecteur ;
`TryResolve` montre la plus proche pour un bouton déjà enregistré (« Calendar24 », proposée par le catalogue pour la date et l'agenda, devient « CalendarLtr24 »). `config.json` n'est pas modifié.

## Conséquences

- Un nouveau réglage s'ajoute avec `controls:SettingRow` ; un test vérifie que les commandes ne débordent pas à 720 px et que les icônes sont dessinables.
- Les cibles tactiles ne changent pas (36 px au moins dans les paramètres, 48 px sur le deck).
