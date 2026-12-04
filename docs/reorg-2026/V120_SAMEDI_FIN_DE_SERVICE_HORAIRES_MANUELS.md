# V120 — Samedi des pilotes : fin de service toujours tenue, horaires saisis à la main

## 1. Personne en fin de service le samedi

**Constat** : à la génération, le samedi répartit les agents selon les quotas de chaque horaire, puis fait
tourner les horaires entre agents (v92). Rien ne garantissait qu'un agent soit sur l'horaire de fin de service :
avec peu d'agents le samedi, ou des quotas qui passent d'abord aux premiers horaires, la fermeture restait vide.

**Règle (comme le planning managérial)** : la fin de service passe en premier. Après la répartition du samedi et
avant la rotation, si aucun agent qui travaille ce samedi (même mode) n'est sur l'horaire de fin de service, un
agent y est placé (`RotationSamedi.GarantirFinDeService`) :

- horaire de fin de service : ceux typés « Fermeture », sinon celui qui finit le plus tard (même définition que v92) ;
- l'agent est pris sur l'horaire le plus fourni : d'abord un horaire qui garde au moins une personne,
  l'ouverture en dernier ;
- jamais une case corrigée à la main, une demande exceptionnelle, un renfort, un switch de mode, une demi-journée
  débutant, un congé, un férié, ni un agent en formation plateau sur une fermeture ; une case corrigée à la main
  sur la fin de service compte comme fin de service tenue ;
- à choix égal : celui qui a le moins fermé le samedi (26 semaines d'historique) ;
- la rotation des samedis passe ensuite et peut échanger cette fin de service avec un collègue du même niveau.

S'applique aux plannings générés ou régénérés après l'installation (un planning déjà publié n'est pas modifié :
le régénérer pour en profiter).

## 2. Horaires saisis à la main sur une case du samedi

Planning › clic sur la case du samedi d'un pilote :

- **il travaille** : « Ou modifier ses horaires de ce samedi » — Début, Fin, « Enregistrer les horaires » ;
  « Revenir à l'horaire prévu » efface la saisie ;
- **il est OFF** : choisir un shift et/ou cocher « Saisir les horaires à la main ». Sans shift choisi, le shift du
  samedi le plus proche de ces heures est retenu pour les effectifs et la pause.

La case affiche « 09:00–13:30 · Manuel ». Elle est considérée comme corrigée à la main (protégée lors d'une
régénération partielle, jamais déplacée par la rotation). Contrôles : début et fin obligatoires, fin après le
début, entre 30 minutes et 12 heures. La pause est gardée si elle tombe dans les heures saisies, sinon la première
plage de pause du shift comprise dedans, sinon aucune.

Les heures saisies sont reprises par : la vue planning (manager et agent), l'export du planning (début, fin,
minutes = amplitude − pause du shift), le pointage (heure d'arrivée prévue et production prévue) et l'e-mail du
planning personnel.

## v120.1 — Retours après installation

- **Pilote qui travaille ce samedi** : la fenêtre propose maintenant « Ou modifier son samedi » avec la liste des
  shifts (« Garder le shift actuel » par défaut), la case « Saisir les horaires à la main » et un seul bouton
  « Enregistrer » : changer de shift, saisir des heures, ou les deux. Décocher la saisie revient à l'horaire du shift.
- **Liste des shifts** : les shifts du samedi d'abord, puis ceux de la semaine (ex. le shift de 10h, marqué
  « · semaine »), avec l'heure de fin.
- **Heures saisies sans shift choisi** : le shift retenu est le plus proche de ces heures parmi tous les shifts de
  la semaine (10h-18h → shift de 10h), et non plus celui que la case avait déjà.
- **« Faire travailler » sur une case en congé** : la journée redevient travaillée (avant, elle restait affichée
  en congé). La case suit le mode du shift choisi.

## Technique

- Colonnes `ShiftAssignments."HeureDebutManuelle"`, `"HeureFinManuelle"` (time, nulles) ajoutées au démarrage
  (`PlanningSchemaPatches.EnsureHorairesManuelsAsync`, patch « samedi-horaires-manuels »).
- `PUT api/planning/override-saturday` : champs facultatifs `heureDebut`, `heureFin` (« HH:mm »),
  `effacerHorairesManuels` ; `newSubServiceShiftConfigId` = 0 permis avec des heures saisies. Mêmes droits qu'avant.
- `DayAssignmentDto.HorairesManuels`.
- Tests : `SamediFinDeServiceV120Tests` (16 cas avec les variantes de saisie).
- Service reconstruit : planning-backend, planning-frontend.
