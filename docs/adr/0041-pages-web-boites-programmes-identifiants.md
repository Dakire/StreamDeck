# 0041 — Pages web : boîtes JavaScript, programmes externes, identifiants, cadres internes

- **Statut** : acceptée (AUDIT-3 Q2 options 3 et 2, Q3 option 3, 2 décembre 2026 ; identifiants dans le deck, 3 décembre 2026).
  **Non vérifiée au doigt ni avec un vrai lien Teams** : le test lance de vraies boîtes dans WebView2 hors écran, le deck est simulé.
- **Date** : 3 décembre 2026.
- Complète l'ADR 0029 (aucun message page → application) et l'ADR 0018 (droits limités au site saisi).

## Contexte

WebView2 ouvrait ses propres fenêtres pour `alert` / `confirm` / `prompt`, pour confirmer l'ouverture d'un programme (`msteams:`, `ms-settings:`) et pour
demander un identifiant. Ce sont des fenêtres Win32 qui peuvent prendre le focus, ce que `WS_EX_NOACTIVATE` doit empêcher. Les cadres internes
n'avaient pas le filtre http/https du cadre principal.

## Décision

1. **Boîtes JavaScript** (cadres visibles) : `AreDefaultScriptDialogsEnabled = false`, puis `ScriptDialogOpening` affiche le texte dans
   `DeckDialogViewModel` (information, confirmation, saisie). Une boîte à la fois, **trois par minute** par cadre (`DialogRateLimiter`), au-delà refus
   silencieux. Le texte de la page est affiché, jamais interprété : aucune commande, aucun état de l'application modifié, ce n'est pas un pont page → application.
2. **Sessions cachées** (badges) : boîtes refusées sans rien afficher, aucun programme, aucune demande d'identifiant.
3. **Programmes externes** : WebView2 ne lance jamais rien (`Cancel = true`). Liste fermée (`WebPagePolicy.ExternalApps`), lien venu d'une page https du site
   saisi ou d'un sous-domaine ; confirmation dans le deck la première fois de la session, puis lancement par le lanceur de l'application. Rien n'est mémorisé.
4. **Authentification HTTP** : identifiant et mot de passe dans le dialogue du deck (champ masqué), remis à `BasicAuthenticationRequested`, jamais
   enregistrés ni journalisés ; annulée sans deck.
5. **Cadres internes** : `FrameNavigationStarting` refuse tout sauf http, https, `about:blank` et `about:srcdoc`.
6. **Certificats** : `ServerCertificateErrorDetected` n'est pas géré ; la page d'erreur de WebView2, sans contournement, est le comportement voulu.

## Conséquences

- Une page qui demande « Quitter sans enregistrer ? » peut toujours être confirmée, dans le deck.
- Saisir un identifiant demande le clavier : le dialogue du deck suspend `WS_EX_NOACTIVATE` comme pour toute saisie (ADR 0015).
