# V95 — Reprise de l'historique des congés depuis HTEL

## Le besoin

Les congés pris avant MyKyntus sont dans HTEL (`v2_api_conges.php`, calendrier de présence). Depuis octobre 2026, les congés se saisissent dans MyKyntus. L'API HTEL sert donc **uniquement à alimenter l'historique**, pour la période d'avant. Elle n'est pas relue chaque nuit.

Décisions prises le 30/11/2026 :
- les congés HTEL deviennent de **vrais congés validés** ;
- **MyKyntus fait foi** en cas de doublon ;
- le rattachement se fait **par la liaison HTEL, puis par le nom exact** ;
- les **soldes sont déduits**, et un solde peut devenir **négatif** (on le traite ensuite) ;
- **les plannings et les présences ne sont pas modifiés** ;
- **sont inclus** : les salariés actifs, les agents inactifs, et les sous-traitants qui ont une fiche MyKyntus.

Audit de production du 30/11/2026 (`audit_conges_htel.sh`) :
- 363 fiches HTEL et 660 périodes, uniquement des jours entiers ;
- 290 fiches rattachées (258 par liaison, 32 par nom), 1 ambiguë, 16 sans agent ;
- 26 périodes recouvrent un congé déjà présent dans MyKyntus.

## Ce qui est ajouté

**Écran.** Dans « Historique des congés », un encadré **« Reprise de l'historique HTEL »**, visible seulement par l'Admin et les RH :
- on choisit l'année et la date de fin de l'historique. Par défaut, c'est le 1er du mois précédent, soit 01/10/2026 : les congés commencés avant cette date sont repris ;
- **« Aperçu »** affiche le bilan sans rien modifier : ce qui sera repris, déjà repris ou ignoré, les fiches non rattachées et les soldes qui deviendront négatifs ;
- **« Reprendre N congé(s) »** puis **« Confirmer »** importe les congés ;
- **« Annuler toute la reprise HTEL »** retire exactement les congés repris et rend leurs jours aux soldes.

**Règles appliquées à chaque période HTEL**
- **Rattachement.** On cherche d'abord l'agent par l'identifiant HTEL (« Liaisons HTEL »), puis par le nom exact, sans tenir compte des accents ni de la ponctuation. Un nom porté par plusieurs agents n'est jamais deviné : la fiche est listée pour les RH.
- **Date.** Seules les périodes commencées avant la date choisie sont reprises. Une période commencée en 2025 démarre au 01/01/2026, avec le nombre de jours 2026 donné par HTEL (champ `jours`).
- **Doublon.** Une période qui recouvre un congé MyKyntus en attente ou validé est ignorée : MyKyntus fait foi.
- **Création.** Le congé est créé « Validée », de type annuel, avec exactement le nombre de jours HTEL (pas de recalcul). Le motif est « Historique HTEL (calendrier de présence) » et la décision est tracée « ImportHtel », avec la personne qui a importé.
- **Solde.** Les jours sont déduits du solde de l'année. S'il n'existe pas, il est créé selon le barème d'ancienneté existant. Le solde peut devenir négatif : ces congés ont réellement été pris, et les cas sont listés pour les RH.
- **Fiche Congés.** Si l'agent n'a encore jamais utilisé le module Congés, sa fiche est créée depuis l'annuaire, comme à une première demande.
- **Rien n'est envoyé** : pas d'absence dans le planning, pas de présence, aucune notification, aucun e-mail.
- **Relancer l'import ne crée jamais de doublon**, grâce à la table de liaison qui retient chaque période reprise.

**Où apparaissent les congés repris** : partout où le module Congés montre des congés validés.
- Mes congés.
- L'historique des congés et les congés de l'équipe, selon le périmètre de chacun : un superviseur voit son équipe, un RP son pôle, les RH toute l'entreprise.
- Les soldes.
- La disponibilité par mois.

## Ce qui ne change pas

- Aucune table existante n'est modifiée. Une seule table est ajoutée : `conges_htel_importes` (liaison « période HTEL → congé MyKyntus »).
- Aucune règle de saisie ne change. Une demande normale reste soumise au solde suffisant, à l'ancienneté, aux dates futures, etc. Seuls les congés repris de HTEL y échappent, parce qu'ils sont déjà pris.
- Le planning, les présences et la paie ne lisent pas les congés du module Congés : ils ne sont pas touchés.
- Les droits ne changent pas. Les API sont réservées à l'Admin et aux RH, et passent aussi par la rubrique « Historique des congés ».

## Technique

- **Congés** (`conge-backend`) :
  - `ImportCongesHtelService` ;
  - API `GET /api/conges/import-htel/apercu`, `POST /api/conges/import-htel`, `POST /api/conges/import-htel/annuler` ;
  - `DemandeConge.ImporterHistoriqueHtel` et `SoldeConge.DeduireJoursDejaPris`.
- **Annuaire** (`employee-directory-backend`) : `GET /api/directory/htel/correspondance-conges`, lecture seule, Admin et RH. Renvoie toutes les fiches avec leur identifiant HTEL.
- **Écran** (`planning-frontend`) : `features/conge/components/import-htel`.
- **Réglages facultatifs** (`.env`) :
  - `HTEL_CONGES_URL` (par défaut `https://htel-groupe.fr/v2_api_conges.php`) ;
  - `HTEL_API_KEY` (déjà utilisée pour les techniciens).

## Vérifications

- Écran : tests de `import-htel.util.spec.ts`, 4 réussis ; vérification stricte des types.
- Serveur : `Conge.CharacterizationTests/ImportHtelV95Tests.cs`. Ils couvrent le congé repris validé sans événement, un solde négatif autorisé seulement pour les jours déjà pris, la comparaison des noms, et l'accès refusé sans jeton. À lancer avec `dotnet test`.
