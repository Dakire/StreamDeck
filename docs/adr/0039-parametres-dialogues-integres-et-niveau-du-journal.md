# 0039 — Paramètres : navigation, dialogues dans la fenêtre, niveau du journal ; choix de l'écran dans le deck

- **Statut** : acceptée (AUDIT-3 Q6 option 1, 2 décembre 2026 ; clé `LogLevel` et carte d'écran, 3 décembre 2026).
- **Date** : 3 décembre 2026.
- Complète l'ADR 0016 (édition sans fenêtre) : les paramètres restent une fenêtre, mais n'ouvrent plus de fenêtre modale.

## Décision

1. **Fenêtre des paramètres gardée** (Q6) : on l'ouvre rarement ; la déplacer dans le deck coûterait la même suspension de `WS_EX_NOACTIVATE`
   que le mode édition. Elle gagne une liste des sections à gauche (36 px), une recherche (mots-clés par section, accents ignorés) et un défilement
   jusqu'à la section choisie.
2. **Confirmations dans la fenêtre** : `DeckDialogViewModel` affiché par-dessus le contenu, Échap annule ; `PromptWindow` est retirée.
3. **Clé facultative `LogLevel`** (`debug`, `warning`, absente = information) : réglée dans Paramètres › Diagnostic, appliquée sans redémarrer
   (`LoggingLevelSwitch`), suivie au rechargement à chaud. Une valeur inconnue est ramenée à l'absence par `ConfigNormalizer` (jamais un journal muet).
   `STREAMDAK_LOG_LEVEL` reste prioritaire et grise le choix.
4. **Choix de l'écran dans le deck** : au premier lancement (`config.json` absent) avec au moins deux écrans, et quand l'écran enregistré (identifiant
   ou numéro) a disparu alors qu'un autre est branché, la feuille de menu du deck propose les écrans. Une fois par situation ; jamais une fenêtre.

## Conséquences

- Aucune clé renommée ni supprimée ; un ancien `config.json` reste lisible, et `LogLevel` n'est écrite que si elle change.
- La proposition d'écran n'est pas vérifiée sur un vrai poste multi-écran (le harnais utilise des écrans simulés) : point de la liste de contrôle
  de publication.
