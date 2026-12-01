# V100 — Planning de l'encadrement (un par pôle)

## Le besoin

Un planning à part pour l'encadrement : RP, superviseurs, référents techniques, **et l'équipe formation
et qualité** (formateurs, équipe formation, qualiticiens). Il est :

- **séparé** du planning des agents (aucune table partagée, aucun effet sur les agents) ;
- **un par pôle** ;
- doté de **ses propres horaires et minimums** ;
- fondé sur **un samedi sur deux** (groupes G1 / G2) ;
- **généré** comme celui des agents, puis corrigeable à la main et publié ;
- ouvert par **Accès par rôle** et **Accès par compte** (rubrique « Planning de l'encadrement »).

## Où le trouver

Menu **Planification → Planning de l'encadrement** (`/planning-encadrement`).

## Les droits (Accès par rôle / par compte)

| Droit | Permet | Par défaut |
|---|---|---|
| Voir | consulter les semaines **publiées** de ses pôles | Admin, RH, Audit, RP, Superviseur, Référent technique, Formateur, Équipe formation, Qualiticien |
| Agir | générer, corriger une case, publier / repasser en brouillon (voit aussi les brouillons) | Admin, RH, RP |
| Configurer | horaires, minimums et membres du pôle | Admin, RH, RP |

Ces droits par défaut sont posés **une seule fois** au démarrage sur la base existante (rubrique ajoutée,
comme `presences.encadrement`) ; ce que l'Admin décoche ensuite n'est jamais réimposé. Un droit peut être
accordé à une personne précise par **Accès par compte**.

**Pôles visibles.** Admin, RH et Audit : tous les pôles. Les autres : le pôle de leur service, ceux de
leur périmètre (sous-services et services gérés) et ceux dont ils sont membres du planning
d'encadrement — un formateur sans rattachement voit donc le pôle où on l'a ajouté.

## Configuration d'un pôle

**Horaires et minimums** (jusqu'à 12) : libellé, début, fin, minimum en semaine, minimum le samedi.
L'horaire qui commence le plus tôt est l'**ouverture**, celui qui finit le plus tard la **fin de service**.
Un horaire retiré est désactivé (les semaines passées gardent leur affichage).

**Membres** : la liste propose toutes les personnes **actives** dont le rôle est RP (ou chef de projet),
superviseur (ou manager), référent technique (ou coach), formateur, équipe formation ou qualiticien ;
celles rattachées au pôle d'abord. Chaque membre a un **groupe du samedi** (G1 ou G2) ; à l'ajout, le
groupe le moins rempli est proposé. Les pilotes et autres rôles sont refusés.

## La génération d'une semaine (lundi → samedi)

Pour chaque jour, dans cet ordre :

1. une case **corrigée à la main** est gardée telle quelle (et comptée dans les effectifs) ;
2. **jour férié** français → « Férié » pour tous ;
3. **congé validé** (module Congés) → « Congé » ;
4. **samedi** : seuls les membres du groupe de la semaine travaillent, les autres sont en « Repos »
   (même alternance que les agents) ;
5. sans horaire configuré → « Présent » sans horaire ;
6. sinon chacun reçoit un horaire : d'abord les **minimums** (fin de service, puis ouverture, puis les
   autres), puis le reste réparti au plus juste. Le choix de la personne évite **le même horaire que la
   veille**, plafonne chaque horaire dans la semaine, et donne l'ouverture et la fin de service à ceux
   qui en ont eu le moins (**historique des 8 semaines précédentes** compris). Une dernière passe échange
   deux personnes d'un même jour quand cela supprime une répétition.

Un minimum qui ne peut pas être tenu (trop de congés, par exemple) est **signalé** : ligne de bas de
tableau en rouge et compteur « Minimums non atteints ».

**Régénérer** une semaine en brouillon garde les cases corrigées à la main (✎) et recalcule les autres.
« ↺ Rendre à la génération » efface la correction d'une case. Une semaine **publiée** se repasse en
brouillon avant d'être régénérée ; ses cases restent corrigeables.

**Vérification par simulation** (400 pôles aléatoires × 8 semaines) : aucune case vide, aucun samedi hors
groupe, aucun minimum manqué quand l'effectif le permet (sinon toujours signalé), répétitions
« même horaire que la veille » au minimum théorique, écart des fins de service entre les membres d'un pôle
de 1 en médiane et 2 au plus sur 8 semaines (sans congés).

## Données

Quatre tables créées au démarrage du Planning (`PlanningSchemaPatches.EnsurePlanningEncadrementAsync`,
sans migration EF) : `EncadrementHoraires`, `EncadrementMembres`, `EncadrementPlannings` (une ligne par
pôle et par semaine, statut Brouillon / Publie), `EncadrementAffectations` (une ligne par personne et par
jour). Suppression d'un pôle → ses données suivent ; suppression d'un horaire → les cases gardent leur
statut sans horaire.

## API (`/api/planning/encadrement`)

| Méthode | Chemin | Droit |
|---|---|---|
| GET | `poles` | Voir |
| GET | `semaine?pole=&lundi=` | Voir (brouillon : Agir) |
| POST | `generer` `{poleId, lundi}` | Agir |
| PUT | `case` `{poleId, lundi, userId, jour, horaireId, statut}` (statut `Auto` = rendre à la génération) | Agir |
| POST | `publier`, `depublier` `{poleId, lundi}` | Agir |
| GET | `config?pole=` | Voir |
| GET | `candidats?pole=` | Configurer |
| PUT | `horaires?pole=`, `membres?pole=` | Configurer |

## Ce qui ne change pas

- Le planning des agents, ses horaires, sa génération et ses exports : aucune table commune.
- Les superviseurs, référents techniques, RP, formateurs et qualiticiens restent exclus des plannings
  d'agents (v98) ; leur rôle et leur poste ne changent pas.

## Tests

- `Planning.UnitTests/GenerateurEncadrementV100Tests.cs` : générateur et règles (rôles, pôles, bilan).
- `EmployeeDirectory.UnitTests/PlanningEncadrementCatalogV100Tests.cs` : droits par défaut et rubrique ajoutée.
- `planning-encadrement.util.spec.ts` : affichage, requêtes, effectifs, groupes, contrôle des horaires.
- Service complet rejoué hors base (56 contrôles : visibilité, horaires, membres, congés, fériés,
  corrections gardées, publication, historique).
