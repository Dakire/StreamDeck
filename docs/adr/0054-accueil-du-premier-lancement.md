# 0054 — Accueil du premier lancement

- **Statut** : acceptée (TODO 7.6 et 7.7).
- **Date** : 26 décembre 2026.
- Étend l'ADR 0039, où seul le choix de l'écran était proposé au premier lancement.

## Contexte

Un nouvel utilisateur ne voyait que la question de l'écran. Le thème, les pages prêtes à l'emploi et la télécommande restaient à découvrir seul.

## Décision

1. **Quatre étapes dans le deck** : écran (sautée s'il n'y en a qu'un), thème, modèle de page, téléphone. Ce sont des boîtes `DeckDialogViewModel.Step`, jamais une fenêtre : le reste
   du deck est bloqué comme pour toute boîte, et la fenêtre reste sans focus (`WS_EX_NOACTIVATE`).
2. **Rien n'est imposé** : « Passer » ou la croix à chaque étape. Tout passer laisse la configuration par défaut, à l'octet près.
3. **Effet** : l'écran et le thème s'appliquent au toucher. La page n'est ajoutée qu'avec « Ajouter la page », à la suite des autres, en une seule annulation.
4. **Téléphone** : une phrase et un raccourci vers Paramètres › Téléphone. L'accueil n'allume jamais la télécommande (ADR 0045).
5. **Quand** : config.json vient d'être créé **et** le dossier n'a jamais servi (`ConfigStore.WasUsedBefore` : sauvegarde, copie d'un ancien fichier ou d'un fichier abîmé). Un
   config.json effacé à la main ne ramène donc que la question de l'écran, comme avant.
6. **Aucune mémoire** : config.json existe dès le premier lancement, donc relancer ne ramène pas l'accueil. Ni clé dans config.json, ni entrée dans state.json.
7. **Après le premier rendu**, au premier moment calme : `UpdateService.ConfirmStarted` n'attend jamais l'accueil (ADR 0038).
8. **Revoir l'accueil** : Paramètres › À propos. Rien n'est effacé, un modèle choisi devient une page de plus.
9. **Modèles de page** (`PageTemplates`) : bureautique et multimédia sans intégration à activer, streaming repris du modèle de profil, page vide.
10. **Page de départ** : « Minuteur 5 min » remplace « Script PS ». Une configuration neuve ne contient plus aucun script.

## Conséquences

- Une étape doit tenir sans défiler dans la plus petite fenêtre (640 × 420) : hors édition, le deck ne fait pas défiler une boîte au doigt. `WelcomeTests` le vérifie.
- Une nouvelle étape s'ajoute à la liste de `MainViewModel.Welcome.cs`.
- Avec `--edit` au premier lancement, l'accueil peut être sauté ; il reste accessible par les paramètres.
