# 0051 — Plugins autorisés depuis les paramètres

- **Statut** : acceptée. Remplace la règle « Compatibilité » de l'ADR 0028 (accord d'office au premier démarrage) ; le reste de l'ADR 0028 tient toujours.
- **Date** : 26 décembre 2026.

## Contexte

Pour autoriser un plugin, il fallait lire le journal et recopier une empreinte dans `plugins\trusted.json`. Un plugin compilé pour une autre version échouait avec une erreur de type introuvable.
Le code d'un plugin s'exécute avec les droits de l'utilisateur : le rendre plus simple à autoriser ne doit pas le rendre plus simple à autoriser par erreur.

## Décision

- **Paramètres › Plugins** liste les dossiers de `plugins\`, leur état et leur empreinte (`PluginInventory`). Rien n'y est chargé : seuls des octets sont lus.
- **Autoriser** passe par une confirmation qui dit ce que le code pourra faire et montre l'empreinte. L'accord porte sur l'empreinte **montrée** : `PluginTrust.Authorize` relit le dossier et refuse si
  le contenu a changé entre l'affichage et l'accord. Le chargement vérifie de nouveau, et charge les octets vérifiés.
- **Aucun accord d'office.** L'ancienne règle autorisait tout plugin présent quand `trusted.json` n'existait pas. Un fichier vide est écrit au démarrage pour qu'un retour à une version antérieure ne l'applique pas.
- `trusted.json` illisible : rien n'est chargé et l'interface ne le réécrit pas ; elle demande de supprimer le fichier.
- **Version** (`PluginApi`) : la version de `StreamDak.Core` référencée est lue dans les métadonnées, avant le chargement. Plus récente que l'application, ou plus ancienne que `PluginApi.Oldest` (2.0.0) :
  refus, avec la raison. `Oldest` se relève à la main quand le contrat (`IIntegration`) change de façon incompatible.
- **Manifeste** facultatif `plugin.json` (nom, auteur, version, description) : donnée bornée et nettoyée (une ligne par texte, sans caractère de contrôle ni d'inversion), présentée comme déclarée et non vérifiée.
  Il n'entre pas dans l'empreinte, car il ne s'exécute pas : le titre de la ligne et la confirmation n'utilisent donc que le nom du dossier.

## Conséquences

- Qui avait un plugin sans `trusted.json` (jamais démarré depuis l'ADR 0028) doit l'autoriser une fois. Les accords déjà enregistrés restent valables.
- Autoriser ou retirer ne prend effet qu'au prochain démarrage : un plugin chargé ne se décharge pas.
- Un plugin compilé avec une version corrective plus récente que l'application est refusé, même s'il aurait pu marcher.
