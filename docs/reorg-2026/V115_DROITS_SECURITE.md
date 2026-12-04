# v115 — Droits d'accès et sécurité (régimes horaires, renforts, validation, compte connecté)

## 1. Régimes horaires — suppression réservée au Super Admin
- `DELETE /api/planning/regimes-horaires/{id}` : refusé (403 `SUPER_ADMIN_ONLY`) à tout compte qui
  n'est pas le Super Admin, Admin compris.
- « Supprimer » n'est plus réglable pour « Régimes horaires » dans les droits des administrateurs
  (`AdminRestrictionRules.ReserveesSuperAdmin`) ; il n'existe ni par rôle ni par compte.
- Écran Régimes horaires : le bouton « Supprimer » n'apparaît qu'au Super Admin. Créer, modifier,
  affecter et retirer une affectation : inchangés (Admin + « Régimes horaires › Configurer »).

## 2. Renforts du samedi
- Doublon : « Mes renforts samedi » (`planning.renforts-self`) et « Renforts samedi »
  (`planning.reinforcement`) étaient deux rubriques pour un même circuit. Une seule reste :
  **Consulter** = recevoir les appels et y répondre (pilotes) ; **Modifier** = créer et traiter les
  demandes de son périmètre (encadrement).
- Reprise au démarrage de l'annuaire (`FusionnerRubriquesAsync`, idempotente) : chaque « Consulter »
  accordé sur l'ancienne rubrique (par rôle, par compte) est reporté ; les rôles Pilote / Employee sans
  aucune ligne reçoivent « Consulter » ; aucun réglage existant de « Renforts samedi » n'est retiré.
  L'ancienne rubrique est ensuite effacée (RubriquesRetirees).
- Menu « Traiter les renforts samedi » et sa page : « Modifier » exigé. « Mes renforts samedi » :
  « Consulter ». API : répondre (`volunteer-accept` / `volunteer-decline`, `my`) = Consulter.
- Chaîne vérifiée : création (périmètre du créateur, pilotes éligibles v108) → appelés enregistrés →
  notification (cloche + temps réel) → page « Mes renforts » (Accepter / Refuser) → choix par
  l'encadrement. Un pilote sans lien de compte (AuthUserId) ne peut pas être notifié : le diagnostic
  de l'installateur les liste.

## 6. Validation des plannings par les chefs de projet
- Cause : la page du planning lisait les droits avant leur chargement ; « Valider » restait caché à
  tout compte autre qu'Admin / RH arrivé directement sur la page. Les droits sont relus une fois
  chargés. Le serveur valide uniquement les plannings du périmètre (inchangé).

## 7. Contrôles côté serveur
- **Compte connecté** (`CompteConnecteMiddleware`) : l'identifiant de compte de l'adresse
  (`?authUserId=`, `?userId=` des notifications) est remplacé par celui du jeton ; ajouté s'il manque
  pour les listes de demandes (renforts, changements, exceptionnelles, résumé). Avant, un compte
  pouvait agir au nom d'un autre en modifiant l'adresse.
- **Écritures sur la grille** (corrections, pauses, samedis, commentaires, groupes et modes du samedi,
  cas particuliers, suppression d'un planning…) : réservées à l'encadrement et à la cellule de son
  périmètre. Avant : aucun contrôle.
- **Lecture d'un planning de cellule** (`GET /api/planning/{id}`, `/subservice/{id}`) : périmètre, sa
  propre cellule ou vue globale (Admin, RH, Audit, formation, « Voir les périmètres des autres
  encadrants », portée « Toute l'entreprise »).

## Services
employee-directory-backend, planning-backend, planning-frontend.
