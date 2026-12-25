# 0045 — Télécommande du deck depuis un téléphone, sur le réseau local

- **Statut** : acceptée (demande de l'utilisateur, conditions validées avant de commencer).
- **Date** : 25 décembre 2026.
- Exception encadrée à l'ADR 0012, qui écartait tout serveur HTTP. L'API locale reste un canal nommé, sans port.

## Contexte

L'utilisateur veut piloter le deck du PC depuis son téléphone. L'ADR 0012 refusait un serveur web pour deux raisons : la surface réseau, et l'attaque depuis un navigateur
(un site ouvert ailleurs qui enverrait des ordres au serveur local, ou « DNS rebinding »). Un téléphone n'a pas d'autre chemin vers le PC sans application à installer
ni service en ligne : il faut donc un serveur, et traiter ces deux raisons.

## Décision

1. **Une page web servie par StreamDak**, miroir de la page affichée par le deck. Rien à installer, Android et iPhone, ajout possible à l'écran d'accueil.
2. **Éteinte par défaut** (`RemoteEnabled`, `RemotePort`). Rien n'écoute tant qu'elle n'est pas activée. Seules les adresses privées (RFC 1918, 169.254/16) sont acceptées, en IPv4.
   Un import ou une restauration garde les réglages du PC : un fichier reçu ne peut pas l'allumer.
3. **Le téléphone ne peut qu'appuyer** : bouton affiché, page, profil, sous-page, retour (`RemoteCommand`, liste fermée). Ni action libre, ni édition, ni curseur, ni page web.
   Un bouton est désigné par une identité liée à l'objet, jamais par sa case : un appui en retard ne tombe pas sur le bouton qui a pris la place. La vue envoyée ne contient
   aucune action, adresse ni secret. Les appuis sont refusés pendant l'édition ou devant un dialogue.
4. **Association** par un code de 8 signes à usage unique (5 minutes, 5 essais), dans un QR code ou recopié. Le code suit `#` dans l'adresse : il n'est pas envoyé dans la requête.
   Chaque téléphone reçoit sa clé de 256 bits (cookie `__Host-`, `Secure`, `HttpOnly`, `SameSite=Strict`) ; le PC n'en garde que l'empreinte, chiffrée par DPAPI. « Retirer » coupe aussitôt.
5. **TLS obligatoire**, avec une autorité propre au PC. Elle est bornée aux adresses privées (« name constraints » critiques) : même volée, elle ne peut imiter aucun site d'Internet.
   Le certificat du serveur est gardé tant qu'il couvre les adresses, pour ne pas faire revenir l'avertissement. Il n'a pas de `CN` : Windows le lirait comme un nom de domaine, interdit par l'autorité.
6. **Attaques depuis un navigateur** : `Host` doit être l'adresse réellement jointe (421 sinon), `Origin` est exigée sur chaque ordre (403), JSON seulement (415), CSP sans script en ligne.
7. **Serveur écrit pour cet usage** (`HttpWire`, `RemoteServer`) : HTTP/1.1, tailles, délais et nombre de connexions bornés, toute requête ambiguë refusée.

## Alternatives écartées

- **ASP.NET Core** : ajoute une dépendance d'exécution à l'installateur léger pour une dizaine de routes.
- **WebSocket** : Safari le refuse souvent avec un certificat local ; les événements serveur (SSE) suffisent, les ordres passent par `POST`.
- **HTTP sans chiffrement** : la clé du téléphone circulerait en clair sur le Wi-Fi.
- **Application mobile ou service en ligne** : boutiques, comptes et serveur tiers pour un usage personnel.

## Conséquences et limites

- **Avertissement du navigateur** au premier accès, sauf si l'autorité (Paramètres › Téléphone › Réglages avancés) est installée sur le téléphone. C'est facultatif.
- L'avertissement accepté sans comparer l'empreinte, quelqu'un déjà présent sur le même réseau pourrait s'interposer **pendant l'association**. D'où le conseil d'éviter un Wi-Fi public.
- La clé est liée à l'adresse du PC : si la box lui en donne une autre, il faut associer de nouveau (une adresse réservée dans la box l'évite).
- Sur iPhone, l'icône de l'écran d'accueil peut redemander un code : elle ne partage pas toujours les cookies de Safari.
- Windows demande l'accord du pare-feu à la première activation ; StreamDak n'ajoute aucune règle lui-même.
- Quiconque tient un téléphone associé et déverrouillé peut appuyer sur les boutons, donc lancer leurs scripts.
- QRCoder (licence MIT) est ajouté pour dessiner le QR code ; aucun service en ligne n'est appelé.
