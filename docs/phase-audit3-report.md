# Bilan de l'audit 3 : StreamDak prêt pour la production (v2.0)

Branche `mission/production-v2`, du 2 au 3 décembre 2026. Point de départ : `main` en 1.5.2. Constats et décisions : [AUDIT-3.md](AUDIT-3.md).
Au départ : compilation Release sans avertissement, **1 698 tests** au vert, aucun paquet vulnérable. Le résultat final est dans la dernière section.

## Ce qui est mesuré, et ce qui ne l'est pas

Tout a été vérifié **hors écran**, dans le harnais (`UiHarness`, `STREAMDAK_DATA_DIR` temporaire) : je n'ai ni affiché l'application sur le bureau de l'utilisateur ni simulé
de clic. Rien n'a donc été vérifié **au doigt, sur un écran tactile réel, sur un vrai poste multi-écran, ni par une vraie mise à jour depuis la 1.5.2**. Ces points sont
dans la liste de contrôle de [RELEASING.md](RELEASING.md), à faire avant de publier.

| Quoi | Mesure (harnais, Release) | Avant | Après |
|---|---|---|---|
| Changement de page (32 touches, 1920×1080, mise en page comprise) | `BenchmarkTests.DeckNavigationBenchmark` | 38,4 ms médiane, 89,0 ms au pire | 21,9 ms médiane, 38,2 ms au pire |
| Appui au doigt jusqu'à la mise en page | `TouchFeedbackTests` | rien avant le relâchement | 0,2 ms médiane |
| Session longue (1 000 pages, éditions, rechargements, veille, écrans) | `LoadTests` | +16 Mo, une vingtaine d'erreurs de liaison par case et par page | +0,5 Mo, aucune erreur de liaison |
| Temps jusqu'au premier rendu du deck | journal et diagnostic (`StartupMilliseconds`) | non mesuré | mesuré à chaque lancement, pas relevé sur la vraie machine |

## Corrigé et ajouté, lot par lot

| Lot | Contenu | Constats | ADR |
|---|---|---|---|
| 1. Toucher et navigation | État « appuyé » dès le contact du doigt, tuiles et onglets réutilisés, onglet actif visible, fondu des onglets cachés, défilement des onglets au doigt, fil d'Ariane, transition de 180 ms, réglage d'animations de Windows suivi, thème TIXIA dans le cycle | 1.1-1.10 | — |
| 2. Édition sans friction | Suppression sans confirmation, avec *Annuler* ; catalogue tolérant aux fautes, classé, intégrations non prêtes signalées ; icônes en français, emoji, recadrage ; flèches et Échap ; poignées de 36 DIP | 2.2-2.8 | — |
| 3. Stabilité | Message d'erreur lisible, rapport de plantage local, `Mount` protégé, désabonnements, disque plein ou en lecture seule, tests de charge étendus, temps de démarrage | 4.1, 4.2, 6.1-6.7 | — |
| 4. Mise en production | La mise à jour ne recoche plus le lancement avec Windows ni le raccourci du Bureau ; retour arrière si la nouvelle version n'affiche pas son deck en 90 s, et version alors ignorée ; liste de contrôle de publication ; signature Azure Trusted Signing préparée, inactive | 8.1-8.3, Q4 | 0038 |
| 8. Paquets (avancé) | WebView2 1.0.4370.26, DI et Serilog.Extensions.Logging 11, ProtectedData et PerformanceCounter 11, xunit 2.9.3, Test.Sdk 18.12, runner 4.0.1 (un commit par paquet) | — | — |
| 7. Finition visuelle | Six tailles de police nommées ; voiles de survol et d'appui de la couleur du contenu (ils étaient blancs, donc invisibles en thème clair) ; cases *Retour* et touches neutres aux couleurs du thème ; icône lisible sur une touche très claire ; paramètres avec liste des sections, recherche, confirmations dans la fenêtre, niveau du journal ; choix de l'écran dans le deck ; matrice de captures des touches | 3.1-3.6, 4.3, 4.4, Q6 | 0039 |
| 5. Sélection multiple | *Sélectionner* au doigt ou Ctrl / Maj + clic ; déplacer, recolorer, copier, dupliquer, supprimer en une seule annulation | 2.1, Q5 | 0040 |
| 6. Pages web | `alert`, `confirm`, `prompt` et identifiants affichés dans le deck (trois boîtes par minute au plus) ; liens Teams, Zoom, Slack, Discord et Spotify confirmés dans le deck, tout autre programme refusé ; iframes filtrées ; sessions cachées : tout est refusé | 7.1-7.3, Q2, Q3 | 0041 |
| 8. Sécurité et documentation | Webhooks et jetons masqués à l'export, signalés à l'import, action bloquée tant qu'ils ne sont pas ressaisis ; `SECURITY.md` et `FEATURE_PARITY.md` à jour | 7.4-7.6, Q1 | — |
| 9. Fonctionnalités | Bascule à deux états (clé `States`, état gardé dans `state.json` ou suivi d'une valeur d'intégration) ; aperçu avant restauration (différences et première page) | Q7 | 0042 |

Défaut trouvé en chemin, déjà présent en 1.5.2 : une case qui passait de touche à case vide gardait un instant le gabarit d'une touche, ce qui produisait des erreurs
de liaison et du travail perdu à chaque changement de page (6.7). Il est corrigé. Il en va de même de l'icône blanche illisible sur une touche de couleur très claire,
corrigée et repérée par la matrice de captures.

## Format de `config.json`

Deux clés facultatives ont été ajoutées, toutes deux validées : `LogLevel` à la racine et `States` sur un bouton. Aucune clé n'a été renommée ni supprimée, et un ancien
fichier reste lisible. `ConfigNormalizer` ramène une valeur inconnue de `LogLevel` à « absent », crée l'identifiant d'une bascule et retire `States` d'un dossier.
Deux fichiers sont nouveaux, à côté de la configuration : `state.json` (état des bascules) et, dans le dossier de mise à jour, `update.pending` et `update.rejected`.

## Choix sensibles

Ces points n'ont pas été modifiés : `WS_EX_NOACTIVATE` et `WM_MOUSEACTIVATE`, le plein écran par `SetWindowPos`, le toucher traité par le deck, la séparation
des projets (Core sans WPF ni Win32), et les cibles tactiles (48 px dans le deck, 36 px en édition et dans les paramètres).

Les pages web n'ont toujours aucun pont page → application. Le texte d'une boîte JavaScript est affiché, jamais interprété. Un programme externe n'est lancé
qu'après confirmation, dans une liste fermée.

## Non fait, et pourquoi

| Point | Raison |
|---|---|
| Vérifications au doigt, multi-écran, mise à jour réelle | Interdit de piloter le vrai bureau ; ces vérifications sont dans la liste de contrôle de `RELEASING.md` |
| Signature activée | Pas de compte Azure Trusted Signing (Q4 : préparée, non activée) |
| Secrets de `config.json` en DPAPI | Changerait le format (Q1 : export seulement pour la v2.0) ; proposé pour la v2.1 |
| Répétition et conditions dans les macros, plugins par manifeste | Hors périmètre retenu (Q7) ; proposés pour la v2.1 |
| Glisser plusieurs touches à la fois | Écarté par décision (lot 5) |
| Chargement paresseux de WebView2 et des intégrations au démarrage (6.5) | La mesure existe désormais ; décision à prendre avec des chiffres relevés sur la vraie machine |
| Tag `v2.0.0` et release | Version passée à 2.0.0 (`Directory.Build.props`, `CHANGELOG.md`) ; tag et publication à faire par l'utilisateur, après la liste de contrôle |

## Résultat final

3 décembre 2026, version 2.0.0 : compilation Release **0 avertissement, 0 erreur** ; **1 848 tests, tous au vert** (1 698 au départ), suite complète en 10 min.
Les 1 848 tests passent aussi dans l'ordre d'exécution du nouveau lanceur xUnit 4, après deux corrections de tests qui dépendaient de l'ordre ou du moment
(thème imposé dans le test de contraste, nombre d'échecs d'écriture « au moins 3 »).
