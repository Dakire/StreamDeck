# 0050 — Secrets des requêtes web chiffrés dans `config.json`

- **Statut** : acceptée (changement de format validé par l'utilisateur pour la 2.2.0 ; TODO 11.1). Complète la décision d'export (AUDIT-3 7.4).
- **Date** : 26 décembre 2026.

## Contexte

L'adresse d'un webhook donne à qui la possède le droit d'écrire dans le canal. Elle était en clair dans `config.json`, dans ses sauvegardes et dans toute copie du dossier
(synchronisation, partage d'écran, envoi pour dépannage). Seul l'export la masquait.

## Décision

1. **Dans la même clé.** `Value`, `Headers` et `Args` d'une étape `http` contiennent `$protected$1$` suivi du texte chiffré. Aucune clé nouvelle : une version antérieure
   relit la valeur comme un texte et la réécrit telle quelle, alors qu'une clé inconnue serait perdue. Le préfixe n'a ni deux-points ni espace : une version antérieure
   n'y voit ni une adresse ni un en-tête et refuse la requête au lieu de l'envoyer.
2. **DPAPI, compte Windows courant**, comme `secrets.dat`. Core ne connaît que `ISecretProtector` ; `WindowsPlatform.CreateSecretProtector` le fournit. Un magasin
   séparé (`ISecretStore`) a été écarté : fichiers désynchronisés, sauvegardes inutilisables seules.
3. **En clair en mémoire, chiffré sur le disque.** `ConfigStore.SerializeForDisk` écrit la forme chiffrée, `Parse` la déchiffre. Éditeur, historique et moteur ne changent pas.
   La forme chiffrée est mémorisée par valeur : DPAPI donne un résultat différent à chaque appel, sans quoi chaque enregistrement réécrirait le fichier.
4. **Ce qui est chiffré** : toute adresse de requête web qui a un chemin, un paramètre ou un identifiant (un webhook inconnu ne se distingue pas d'une adresse ordinaire) ;
   les en-têtes, sauf `Accept`, `Accept-Language`, `Cache-Control`, `Content-Type` et `User-Agent` seuls ; le corps s'il contient ce qui ressemble à un jeton ou à un mot de passe.
5. **À la main** : une valeur en clair est acceptée, puis chiffrée environ 2 s plus tard. Une seule écriture, reconnue comme la nôtre : pas de boucle.
6. **Rien n'est perdu.** Le chiffrement est relu avant de remplacer la valeur ; s'il échoue, la valeur reste en clair et un message le dit. Une valeur indéchiffrable reste
   dans le fichier telle quelle ; la touche est en erreur, n'envoie rien et demande une ressaisie.
7. **Migration.** Avant le premier chiffrement, le fichier est copié dans `config.avant-chiffrement.json` ; si la copie échoue, rien n'est remplacé. Au démarrage suivant, si
   tout se relit, les sauvegardes automatiques sont chiffrées à leur tour puis la copie est supprimée.
8. **Retour arrière (ADR 0038).** Tant que le marqueur `update.pending` existe, aucune nouvelle valeur n'est chiffrée. Une 2.2.0 retirée avant l'affichage du deck laisse donc à
   la 2.1.6 un fichier intact.
9. **Export** : toujours masqué, jamais chiffré. Il masque désormais aussi les étapes de l'état B d'une bascule et les jetons du corps ; une valeur indéchiffrable devient `A_RESSAISIR`.

## Limites

- **Autre PC, autre compte Windows, Windows réinstallé, mot de passe d'un compte local réinitialisé par un administrateur** : les valeurs ne se déchiffrent plus, il faut les
  ressaisir. Cela vaut aussi pour les sauvegardes du dossier `Backups`. Pour changer de PC : exporter, puis ressaisir les valeurs masquées.
- **Retour volontaire à une 2.1.6** : elle s'ouvre normalement, mais ses requêtes web échouent. Les valeurs sont conservées et refonctionnent en 2.2.0. Pour rester en 2.1.6, les ressaisir.
- DPAPI ne protège pas d'un programme lancé sous le même compte : il peut déchiffrer comme StreamDak.
- Restent en clair : les adresses des pages web, des widgets et des actions « Lien web », un corps sans mot reconnu, et les copies `config.invalide-*.json` et
  `config.v1.backup.json`. La suppression de la copie n'efface pas physiquement le disque, et une copie déjà synchronisée ailleurs y reste : en cas de doute, renouveler le webhook.
