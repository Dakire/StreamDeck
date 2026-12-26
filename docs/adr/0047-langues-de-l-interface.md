# 0047 — Langues de l'interface

- **Statut** : acceptée (demande de l'utilisateur : traduire l'application en plusieurs langues).
- **Date** : 25 décembre 2026.

## Contexte

Tous les textes (plus de 2 000) étaient écrits en français dans le code, le XAML et la page du téléphone.

## Décision

1. **Le texte français reste dans le code et sert de clé** : `Loc.T("Fermer")`, `Loc.F($"Page {n}")`, `{l:Tr 'Fermer'}` en XAML, `[[Fermer]]` dans la page du téléphone.
   Le code reste lisible, aucun identifiant n'est à inventer, et un texte sans traduction (celui d'un plugin, par exemple) s'affiche en français.
2. **Une langue = un fichier** `Core/Languages/<code>.json` (`"texte français": "traduction"`), incorporé, et une ligne dans `Loc.Languages`.
   Les fichiers `.resx` ont été écartés : une clé par texte à nommer, et le texte français sorti du code.
3. **Choix** : variable `STREAMDAK_LANGUAGE` (essais), puis clé facultative `Language` de `config.json`, puis langue de Windows ; anglais si elle n'est pas proposée.
   Réglage dans Paramètres › Apparence.
4. **Fixée au démarrage** : beaucoup de textes sont lus une seule fois (catalogue, sections, widgets). Un changement s'applique au lancement suivant.
5. **Dates et nombres** : `Loc.Culture`, celle de Windows si elle est dans la langue de l'interface.
6. **Un mot français à deux sens** porte une précision jamais affichée : « Annuler » (Undo) et « Annuler##fermer » (Cancel).
7. **Restent en français** : le journal, le rapport de plantage et les commentaires du code. Les titres déjà enregistrés dans `config.json` appartiennent à l'utilisateur et ne changent pas.

## Conséquences

- `TranslationTests` refuse un texte sans traduction, un trou `{0}` inconnu, une traduction devenue inutile et un nouveau texte accentué hors de `Loc`.
- Un texte affiché ne doit pas servir d'identité ni être comparé, sauf au même `Loc.T`.
- Un mot reconnu dans une valeur enregistrée (« entrée:Focusrite ») reste reconnu en français dans toutes les langues ; sa traduction s'y ajoute.
- Dans les tests, la langue est toujours le français, quelle que soit celle de la machine.
