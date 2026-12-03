# 0038 — Mise à jour : tâches non rejouées, retour arrière au premier démarrage raté

- **Statut** : acceptée (décisions de l'utilisateur, 2 et 3 décembre 2026 : AUDIT-3 Q4 et lot 4). **Non vérifiée sur une vraie mise à jour** : les tests utilisent un faux
  installateur et un faux exécutable.
- **Date** : 3 décembre 2026.
- Complète l'ADR 0021 (mise à jour automatique).

## Contexte

1. L'installateur a `UsePreviousTasks=yes` ; la mise à jour le lançait en `/SILENT` sans `/MERGETASKS`. Les cases cochées à la première installation (démarrage avec Windows,
   raccourci du Bureau) étaient rejouées à chaque mise à jour, même après que l'utilisateur les avait retirées (AUDIT-3 8.1).
2. Le retour arrière n'avait lieu que si l'installateur échouait. Une version qui plante au lancement restait installée (8.2).
3. L'exécutable et les installateurs ne sont pas signés (Q4).

## Décision

1. La mise à jour silencieuse passe `/MERGETASKS="!autostart,!desktopicon"` : ces tâches ne sont pas exécutées, et ce qu'elles avaient créé n'est pas effacé
   (le réglage de l'utilisateur, écrit par l'application, fait foi).
2. **Premier démarrage surveillé.** Après l'installation, le script écrit `update.pending` (le tag) dans le dossier de travail, relance l'application et attend que le marqueur
   disparaisse. L'application l'efface quand le deck est rendu (`ContentRendered`, `UpdateService.ConfirmStarted`). Si le processus s'arrête avant, ou si le délai
   (90 s) passe, le script arrête la nouvelle version, restaure la sauvegarde, relance l'ancienne et écrit `update.failed` (raison) et `update.rejected` (tag).
   La sauvegarde n'est supprimée qu'après la confirmation.
3. Au démarrage suivant, l'ancienne version affiche l'échec et met le tag dans `IgnoredVersion` (`update-state.json`, pas `config.json`) : seule une version suivante
   est proposée, sans boucle installation / retour arrière. Un échec de l'installateur lui-même n'ignore pas la version (elle n'a pas été essayée).
4. **Signature** : `installer/sign.ps1` accepte Azure Trusted Signing (`TRUSTED_SIGNING_*`, identité Azure par l'environnement). Le workflow de publication signe
   seulement si la variable de dépôt `TRUSTED_SIGNING_ACCOUNT` existe. Rien n'est activé sans compte.

## Conséquences

- **Contrat entre versions** : toute version future doit continuer d'effacer `update.pending` au premier rendu du deck. Sinon le script d'une version antérieure
  la retirerait à chaque mise à jour. Un test le garde (`TheDeckConfirmsTheFirstStartByRemovingThePendingMarker`).
- Une version qui démarre mais met plus de 90 s à afficher le deck (machine très lente, disque saturé) serait retirée à tort. Le démarrage mesuré est de l'ordre
  de la seconde (`StartupMilliseconds`) ; la marge est large.
- La mise à jour depuis la 1.5.2 utilise encore l'ancien script (fourni par la version en place) : pas de surveillance du premier démarrage pour ce passage-là.
