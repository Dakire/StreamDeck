# 0055 — Interface en aplat

- **Statut** : acceptée (direction « Aplat » choisie sur maquettes, avec l'aperçu en direct et le signal des touches actives de la direction « Studio »).
- **Date** : 26 décembre 2026.
- Remplace les couleurs et l'habillage des touches de l'ADR 0026 ; la disposition du mode édition n'est pas modifiée.

## Contexte

Touches teintées, pastilles d'icône, dégradés et surfaces bleutées : tout se ressemblait, et une touche allumée se distinguait mal d'une touche éteinte.

## Décision

1. **La couleur vient des touches** : fond plein, dans la couleur exacte choisie par l'utilisateur. L'encre (icône et titre) est blanche si elle atteint 4,5 : 1, sinon la plus lisible
   de blanc et presque noir (`Theme.InkOn`).
2. **Icône en haut à gauche, titre en bas à gauche**. Les positions de titre choisies par l'utilisateur et les images gardent leur disposition centrée.
3. **Touches calmes** : widgets, images, touches sans action et bascules éteintes utilisent une surface teintée. Une commande active a sa couleur pleine **et** un anneau de 3 px :
   l'état ne dépend jamais de la couleur seule.
4. **Neutres chauds et un seul accent**, l'orange `#FF5A3C` du logo, réservé au bouton de menu, au mode édition et aux commandes choisies. Texte sur l'orange : presque noir.
5. **Dock flottant centré** (étiré en mode édition), onglet actif en encre inversée. Les cases vides ne se dessinent qu'en édition.
6. **Menus clairs** sur le thème sombre (`Palette.Menu`), nuit en AMOLED ; ressources `DeckMenu*`.
7. **Paramètres** : une pastille de couleur par section (`SettingsSectionViewModel.Tint`), cartes arrondies, et un **aperçu en direct** des vraies touches du profil à droite dès 1100 px de large.
   En dessous, l'aperçu reste dans la section Apparence.
8. **Logo** : deux touches emboîtées qui dessinent un S.

## Conséquences

- Aucune clé de `config.json` ne change : boutons, couleurs et thèmes (sombre, clair, AMOLED, TIXIA) sont conservés.
- En contraste élevé, les touches gardent les surfaces du système.
- La page du téléphone reçoit le même fond et la même encre ; la clé `plate` a disparu de la vue envoyée, la page étant servie par la même version.
- Les couleurs de touche très claires passent en encre sombre : les contrastes sont vérifiés par `PackageAndThemeTests` et `VisualFinishTests`.
