# v108 — Demandes de renfort : publiées aux pilotes concernés

## Le problème
Pour une cellule dont le planning de la semaine était déjà généré, une nouvelle demande de renfort affichait « Aucun agent éligible (OFF ce samedi) dans cette cellule ». La demande n'était donc publiée à personne.

La cause :
- La génération du planning ne crée **aucune ligne** pour le samedi d'un pilote qui est OFF : seuls ceux qui travaillent, ou qui sont en congé ou en férié, ont une ligne.
- Le renfort ne comptait que des lignes « OFF » explicites. Il ne trouvait donc jamais personne dès que la grille existait.

## La règle, alignée sur la génération du planning
Une demande pour la cellule C et le samedi S est publiée aux pilotes qui remplissent toutes ces conditions :
1. Actif, rattaché à C, **poste de production**. C'est la même population que le planning : encadrement, RH, IT, formation et référents techniques en sont exclus.
2. S est **dans sa période sous contrat** (v64) : après sa date d'entrée, avant sa date de sortie.
3. **Pas en congé validé**, ni en absence saisie dans Présence, ce samedi.
4. **Ne travaille pas déjà ce samedi** :
   - si la grille du samedi est générée : il n'a pas d'horaire ce samedi. Un pilote présent dans la semaine sans ligne le samedi est OFF.
   - sinon, ou pour un pilote arrivé après la génération : on applique l'alternance prévue, avec la même priorité que la génération (groupe G1/G2, puis historique).
5. Règle inchangée : les pilotes « tous les samedis en demi-journée » travaillent déjà chaque samedi. Ils ne sont pas appelés.

## Message quand personne ne peut être appelé
Le message donne le décompte. Par exemple :

> « Aucun pilote OFF ce samedi 05/12 dans cette cellule (18 pilotes) : 9 travaillent déjà ce samedi, 8 travaillent tous les samedis en demi-journée, 1 est en congé ou absent. »

## Ce qui ne change pas
- Pas de table, de migration ni de droit modifiés.
- Le volontariat, la validation et la pose du shift sont inchangés.
- Le service reconstruit est planning-backend.
- Tests : `ReinforcementEligibiliteV108Tests` (nouveau) et `ReinforcementRequestTests` (inchangé).
