# Écrire un plugin

Un plugin ajoute une intégration (commandes, valeurs pour les titres, voyants) sans modifier StreamDak.
L'exemple complet est dans [`samples/HelloPlugin`](../samples/HelloPlugin).

## En bref

1. Créer une bibliothèque `net10.0` qui référence `StreamDak.Core` (`EnableDynamicLoading` activé, Core non copié).
2. Écrire une classe **publique**, avec un constructeur **sans paramètre**, qui dérive de `IntegrationBase`
   (ou de `PolledHttpIntegration` pour un appareil HTTP) : `Id`, `Name`, `Category`, `Help`, `Fields`, `Commands`,
   `ConnectCoreAsync`, `DisconnectCoreAsync`, `ExecuteAsync`.
3. Compiler, puis copier `NomDuPlugin.dll` (et son `.deps.json`) dans `%APPDATA%\StreamDak\plugins\NomDuPlugin\` : **le dossier et la
   bibliothèque portent le même nom**.
4. Ouvrir **Paramètres › Plugins** : le plugin y figure avec son état et son empreinte SHA-256. **Autoriser…**, relire la confirmation, accepter.
   Rien n'est autorisé d'office, même un plugin déjà présent (ADR 0051).
5. Relancer StreamDak : les plugins ne sont chargés qu'au démarrage. La même page dit ensuite « Autorisé et chargé » ou la raison du refus (aussi dans `streamdak.log`).
6. Activer l'intégration dans **Paramètres › Intégrations**. Ses commandes apparaissent dans le catalogue.

## Se présenter : `plugin.json` (facultatif)

Dans le dossier du plugin, à côté de la bibliothèque :

```json
{ "name": "Ma lampe", "author": "Moi", "version": "1.2.0", "description": "Allume la lampe du bureau." }
```

Quatre textes, tous facultatifs, fichier de 64 Ko au plus. StreamDak les lit comme une simple donnée avant l'accord et les montre comme
**déclarés par le plugin, non vérifiés**. Ils ne donnent aucun droit et n'entrent pas dans l'empreinte. Un fichier absent ou illisible n'empêche rien.

## Versions compatibles

StreamDak lit dans la bibliothèque, sans l'exécuter, la version de `StreamDak.Core` avec laquelle elle a été compilée :

- plus récente que le StreamDak installé : refusé, « mets StreamDak à jour » ;
- plus ancienne que la 2.0.0 (`PluginApi.Oldest`) : refusé, « il doit être recompilé » ;
- entre les deux : accepté. S'il manque quand même un type ou un membre au chargement, le message le nomme.

Pour toucher le plus d'utilisateurs, compiler avec la plus ancienne version qui a ce dont le plugin a besoin.

## Règles

- L'identifiant (`Id`) doit être unique : un identifiant déjà pris par StreamDak ou un autre plugin fait ignorer la classe.
- Publier l'état avec `SetValue` / `SetValues` ; signaler une panne avec `ConnectionLost` (StreamDak se reconnecte avec une attente croissante).
- Lever des exceptions à message clair (« Indique le nom de la scène ») : elles s'affichent telles quelles sur le deck.
- Les secrets passent par un champ `SettingKind.Secret` : chiffrés (DPAPI), jamais dans `config.json` ni dans le journal.
- Une dépendance NuGet du plugin se copie à côté de la bibliothèque ; elle est chargée dans le contexte du plugin, sans conflit avec StreamDak.

## Sécurité

**Un plugin s'exécute avec tes droits.** Ne pose dans `plugins` que du code que tu as écrit ou que tu as relu. StreamDak ne télécharge
rien, n'exécute rien venant du réseau, et journalise l'empreinte SHA-256 de chaque plugin chargé pour qu'un changement se voie.

L'accord (`plugins\trusted.json`, nom du dossier → empreinte) vaut pour les bibliothèques et les `.deps.json` exacts qui t'ont été montrés. Ils sont relus au
moment où tu acceptes : si un fichier a changé entre-temps, rien n'est autorisé. Tout changement ultérieur, même une mise à jour voulue, demande un nouvel accord.
**Retirer l'accord** prend effet au prochain démarrage : un plugin déjà chargé reste actif jusqu'à la fermeture de StreamDak.
