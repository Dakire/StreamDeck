# 0049 — Répétitions et conditions des étapes

- **Statut** : acceptée (clés facultatives validées par l'utilisateur pour la 2.2.0 ; TODO 9.1).
- **Date** : 26 décembre 2026.

## Contexte

Une macro enchaînait ses étapes toujours de la même façon. Il manquait de quoi répéter une étape et de quoi n'en exécuter une que si c'est utile, sans faire de
`config.json` un langage de programmation : le fichier s'importe d'ailleurs et ses étapes s'exécutent avec les droits de l'utilisateur.

## Décision

Trois clés facultatives sur une étape, omises quand elles valent leur défaut :

```json
{ "Type": "hotkey", "Value": "ctrl+z", "Repeat": 3, "RepeatDelay": 200,
  "Condition": { "Type": "foreground", "Value": "photoshop" } }
```

- **`Repeat`** (2 à 100) : l'étape s'exécute autant de fois, avec une pause de `RepeatDelay` ms entre deux passages (50 par défaut, 10 000 au plus). Le délai maximal
  du type d'action vaut pour **chaque** passage. L'annulation est vérifiée avant chaque passage et interrompt la pause. Un échec arrête la macro.
- **Types jamais répétés** : programme, script, lien, fenêtre, page, profil, minuteur. Ils s'exécutent une fois, avec un avertissement dans l'éditeur : cent programmes
  ouverts seraient un accident, un minuteur s'arrêterait au second passage.
- **`Condition`** : une seule par étape, dans une liste fermée. `Not` l'inverse.

  | `Type` | `Value` | Vraie quand |
  |---|---|---|
  | `foreground` | programme, sans `.exe` | il est au premier plan |
  | `running` | programme, sans `.exe` | il est lancé, même sans fenêtre |
  | `data` | donnée d'intégration (`discord.mute`) | elle vaut `Expected` (absent : `true`, `1` ou `on`) |
  | `toggle` | identifiant d'une bascule ; absent : la touche elle-même | elle est dans l'état B |

- La condition est évaluée **quand vient le tour de l'étape**, une fois, avant ses répétitions. Une étape sautée n'est pas un échec : les suivantes s'exécutent.
- **Dans le doute, rien ne part.** Donnée inconnue (intégration déconnectée, bascule supprimée) : étape sautée, même avec `Not`. Condition inconnue ou incomplète :
  l'étape échoue avec un message. `ConfigNormalizer` garde une condition inconnue : la retirer rendrait l'étape inconditionnelle.
- Le moteur borne lui-même les répétitions : l'API locale lui passe des étapes qui n'ont pas été normalisées.
- Une étape à risque le reste, avec ou sans condition : le compte affiché à l'import ne change pas.

- **Réglage** : bloc « Options de l'étape » de l'inspecteur, replié tant que rien n'est réglé. Changer pour un type jamais répété retire la répétition ; une condition écrite
  par une version plus récente est montrée et gardée. Les étapes de l'état B d'une bascule ne s'éditent toujours que dans `config.json`.
- **Aucune condition remplie** : ni coche ni « action réussie », un message sobre ; une bascule sans source garde son état.
- **Arrêter une macro** (plusieurs étapes, ou une étape répétée) : un nouvel appui sur sa touche l'annule, une fois le carré « arrêt » affiché dans l'anneau, soit après une seconde
  sans appui. Tout appui plus tôt est ignoré et repousse ce délai : un double appui n'arrête jamais rien. Une action simple garde son comportement (second appui ignoré). Même règle pour
  le raccourci global et le téléphone, qui n'envoie qu'un appui ordinaire (ADR 0045). L'API locale n'est pas concernée.

## Écarté

- Expressions, variables, « sinon », boucles « tant que » : un langage, donc des erreurs, des boucles sans fin et une surface d'attaque à l'import.
- Répéter toute la macro ou un groupe d'étapes : demande une structure imbriquée. À reconsidérer si le besoin se confirme.

## Conséquences

- Un fichier de la 2.1.6 se relit et se réécrit à l'identique.
- **Une 2.1.6 qui ouvre un fichier de la 2.2.0 ignore ces clés** : l'étape s'exécute une fois et **sans sa condition**, et les clés disparaissent au premier enregistrement.
  Après un retour à une version antérieure, revoir les touches dont une étape conditionnelle a un effet important.
- Un profil importé dont une bascule reçoit un nouvel identifiant (doublon) garde des conditions `toggle` qui visent l'ancien : la touche elle-même (sans `Value`) n'a pas ce défaut.
