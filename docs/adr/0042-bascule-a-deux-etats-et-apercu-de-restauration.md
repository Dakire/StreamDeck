# 0042 — Bascule à deux états et aperçu avant restauration

- **Statut** : acceptée (AUDIT-3 Q7, 2 décembre 2026 : clé facultative `States` ; 3 décembre 2026 : état hors `config.json`, valeur d'intégration suivie dès la v2.0).
- **Date** : 3 décembre 2026.

## Bascule à deux états

Format (clé facultative d'un bouton, jamais écrite si absente) :

```json
"States": {
  "Id": "3f9c2a1b7d04",
  "Alternate": { "Label": "Micro coupé", "Icon": "MicOff24", "Color": "#BE123C" },
  "Source": "discord.mute",
  "OnValue": "true"
}
```

- L'état A est le bouton lui-même ; `Alternate` remplace ce qu'il renseigne (titre, icône, couleur, couleur du texte, actions). Sans `Actions`, l'état B lance les mêmes
  actions : cas d'un raccourci qui bascule déjà le micro.
- **Sans `Source`** : chaque appui réussi passe à l'autre état. L'état est gardé dans `state.json` (identifiant → true), **hors de `config.json` et hors de
  l'historique d'annulation** : un appui n'écrit jamais la configuration et ne déclenche aucun rechargement à chaud.
- **Avec `Source`** (« intégration.clé », la même syntaxe que les valeurs d'un titre) : l'état B s'affiche quand la valeur vaut `OnValue` (sans casse ; à défaut
  `true`, `1` ou `on`). La touche est redessinée à chaque nouvelle valeur.
- `ConfigNormalizer` crée l'identifiant s'il manque, en donne un nouveau à une copie qui partage le sien, et retire `States` d'un dossier ou d'un widget.
- Réglage : inspecteur › *Bascule à deux états* (titre, icône, couleur de l'état B, valeur suivie). Lecteur d'écran : « actif » / « inactif ».

## Aperçu avant restauration

Restaurer une sauvegarde affiche d'abord, dans la fenêtre des paramètres, ce qui change (`ConfigDiff` : profils qui reviennent ou disparaissent, pages, boutons par
place) et la première page du profil actif de la sauvegarde, dessinée par `TileFace`. Une sauvegarde illisible est signalée sans rien remplacer.

## Conséquences

- Un ancien `config.json` reste lisible ; un `config.json` avec `States` lu par une version antérieure perd la bascule (clé ignorée) mais garde le bouton.
- Les différences de boutons sont comptées par place : insérer un bouton en tête décale les suivants, comptés comme « changent ».
