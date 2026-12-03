# 0040 — Sélection multiple en mode édition

- **Statut** : acceptée (AUDIT-3 Q5 option 2, 2 décembre 2026 ; actions et absence de glisser de groupe, 3 décembre 2026). **Non vérifiée au doigt.**
- **Date** : 3 décembre 2026.
- Complète l'ADR 0014 et l'ADR 0033 : le toucher simple, le glisser et l'appui long gardent leur sens.

## Décision

1. **Entrée** : bouton *Sélectionner* du dock en mode édition (chaque toucher ajoute ou retire un bouton) ; à la souris, Ctrl / Maj + clic fait de même
   sans entrer dans le mode. Un toucher simple hors du mode vide la sélection. Échap quitte la sélection avant de terminer l'édition.
2. **Portée** : une grille (page ou dossier) ; changer de page ou de dossier vide la sélection.
3. **Actions** : barre du dock par-dessus les onglets pendant la sélection : *Déplacer vers…* (autres pages du profil, dossiers de la grille hors
   sélection, dossier parent ; premières cases libres, dans l'ordre), *Couleur* (palette des boutons), *Copier* (le collage pose le groupe à partir de la
   case choisie), *Dupliquer* (cases libres après le dernier), *Supprimer* (bandeau *Annuler*).
4. **Une étape d'annulation par action**, libellée avec le nombre : « Supprimer 3 boutons » (`DeckDocument.ClearButtons`, `RecolorButtons`,
   `MoveButtonsTo`, `CopyButtons`, `DuplicateButtons`). Un dossier ne peut pas être déplacé dans lui-même.
5. **Pas de glisser de groupe** : faire glisser une touche ne déplace qu'elle (pas de cas ambigu quand le groupe ne tient pas dans la grille).

## Conséquences

- Aucune clé de `config.json` ; le presse-papiers interne garde soit un bouton, soit un groupe.
- Le panneau des propriétés reste celui d'un seul bouton ; la barre du dock porte les actions groupées.
