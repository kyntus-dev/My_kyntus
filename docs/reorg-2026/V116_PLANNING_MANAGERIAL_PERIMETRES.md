# v116 — Planning managérial par rôle et par périmètre

Décisions validées (AskUserQuestion, 04/12/2026) : Admin seul sur les lignes des chefs de projet et des
superviseurs ; référents modifiables par l'Admin, leur CP et leurs superviseurs ; Formation et Qualité
gérées par l'Admin et leur superviseur ; horaire fixe des superviseurs choisi par l'Admin ; RH en consultation.

## Trois plannings
- **Encadrement** (n° 0) : chefs de projet, superviseurs, référents techniques.
- **Formation** (n° -1) : formateurs, équipe formation. **Qualité** (n° -2) : qualiticiens.
- Reprise automatique, une seule fois (marqueur `v116-formation-qualite`) : les formateurs, l'équipe
  formation et les qualiticiens du planning commun passent dans leur planning, avec les horaires recopiés et
  leurs semaines déjà générées (mêmes cases, même état). Rien n'est supprimé d'autre.

## Qui voit quoi
- Admin, RH, Audit, et « Voir les périmètres des autres encadrants » : les trois plannings, toutes les lignes.
- Planning Encadrement : chacun voit sa ligne et celles de son périmètre (cellules / services en commun,
  d'après Organisation RH). Les effectifs par horaire ne s'affichent que sur la vue complète.
- Formation / Qualité : leurs membres et leurs responsables voient tout le planning de leur service.

## Qui modifie quoi (contrôlé par le serveur)
| | Admin | CP | Superviseur | Responsable F/Q | RH |
|---|---|---|---|---|---|
| Lignes CP / superviseurs | ✓ | | | | |
| Lignes référents | ✓ | périmètre | périmètre | | |
| Générer / publier Encadrement | ✓ | | | | |
| Formation / Qualité (tout) | ✓ | | | son planning | |
| Configurer (horaires, membres, horaire fixe) | ✓ | | | son planning | |
| Désigner les responsables F/Q | ✓ | | | | |

## Horaire fixe
Colonne « Horaire fixe » dans Membres : la génération place la personne sur cet horaire chaque jour
travaillé (hors rotation), en comptant dans les minimums ; fériés, congés et samedis s'appliquent.

## Droits (Accès par rôle)
Défauts du catalogue : Modifier = Admin, RP, Superviseur ; Configurer = Admin. Ajustement unique au
démarrage de l'annuaire : RH Modifier/Configurer et RP Configurer retirés, Superviseur Modifier accordé.

## Base de données
Colonne `EncadrementMembres.HoraireFixeId`, tables `EncadrementGestionnaires` et `EncadrementMigrations`
(ajouts uniquement).

## Services
employee-directory-backend, planning-backend, planning-frontend.
