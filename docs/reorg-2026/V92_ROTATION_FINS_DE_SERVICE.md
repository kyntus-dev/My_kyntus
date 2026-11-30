# v92 — Rotation des plannings : fins de service équitables, samedi compris

## Remarque de départ

Support technicien, S49 (30/11 → 05/12/2026) : un agent a trois fins de service dans la semaine (mardi,
vendredi, samedi) et signale qu'il a la fin de service du samedi tous les mois.

## Causes trouvées

1. **Samedi bloqué sur le même horaire.** Le rang de l'horaire du samedi était
   `(rang de l'agent + numéro de semaine) % nombre d'horaires`. Un agent à temps plein travaille un samedi
   sur deux (G1 = semaines paires, G2 = impaires) : avec deux horaires le samedi, son rang était donc le même
   à chacun de ses samedis. Simulation sur 16 semaines et 40 agents : 20 agents avaient la fin de service à
   chaque samedi travaillé, 20 autres ne l'avaient jamais.
2. **Le samedi n'était pas compté** dans l'équilibrage des fins de journée (v64), qui ne regardait que le
   lundi → vendredi.
3. **Équilibrage sur la somme des écarts d'heures** : deux fermetures + deux ouvertures dans la même semaine
   « s'annulaient », alors que l'agent ressent bien deux fins tardives.
4. **Passage d'année** : 2026 compte 53 semaines ISO. La S53 (samedi 02/01/2027) et la S01 suivante (samedi
   09/01/2027) sont toutes deux impaires : G2 aurait travaillé deux samedis de suite, et G1 serait resté trois
   semaines sans samedi. La « semaine précédente » de 2027-S01 était aussi calculée à 2026-S52 au lieu de S53.

## Corrections

| Étape | Fichier | Effet |
|---|---|---|
| Rang du samedi | `AlternanceSamedi.RangHoraireSamedi` | avance d'un cran à chaque samedi travaillé, sans rupture en fin d'année |
| Rotation du samedi | `RotationSamedi.Equilibrer` | d'après les 26 dernières semaines, la fin de service du samedi va à qui l'a eue le moins (à égalité : à qui ne l'a pas eue au dernier samedi) |
| Semaine | `RotationFinJournee.Equilibrer` | la charge du samedi de la semaine est ajoutée à celle du lundi → vendredi |
| Cumul dans la semaine | `RotationFinJournee.LisserFinsDeService` | un agent qui a 2 fins de service de plus qu'un collègue de même niveau, le même jour, en cède une (échange sur un jour, ou sur deux jours voisins) |
| Groupes G1 / G2 | `AlternanceSamedi.GroupePourSemaine` | compteur de semaines continu : **identique à l'ancienne règle pour toutes les semaines jusqu'à 2026-S53 incluse**, puis l'alternance continue (09/01/2027 = G1) |
| Semaine précédente | `AlternanceSamedi.SemainePrecedente` | 2027-W01 → 2026-W53 (génération et demandes de renfort) |

Ordre d'exécution dans `EquilibrerFinsDeJourneeAsync` : rotation du samedi, puis équilibrage lundi → vendredi
avec la charge du samedi, puis lissage des fins de service. Les pauses sont calculées ensuite (inchangé).

## Règles respectées par chaque échange

Un échange se fait toujours entre deux agents **du même mode et du même niveau**, le même jour, et il est
annulé s'il enfreint une seule de ces règles :

- quotas par jour et par horaire (un échange ne change aucun effectif) ;
- composition des niveaux, donc la règle « débutant jamais seul » ;
- pas deux jours de suite sur le même horaire ;
- nombre maximal du même horaire dans la semaine ;
- samedi différent de l'horaire du vendredi quand le samedi réutilise les horaires de semaine ;
- agent en formation plateau jamais sur une ouverture ou une fermeture.

Journées jamais touchées : corrections du superviseur, demandes exceptionnelles, changements de mode,
renforts, demi-journées du samedi (débutants), congés, fériés.

## Résultats (simulation 16 semaines, 40 agents, horaires 08/09/11, samedi 08/11)

| Mesure | Avant | v92 |
|---|---|---|
| Fins de service du samedi par agent | 0 à 9 | 3 à 5 |
| Agents en fin de service à chaque samedi travaillé | 20 | 0 |
| Semaines-agent avec 3 fins de service ou plus | 108 | 28 |
| Fins de service cumulées par agent | 24 à 37 | 28 à 33 |

Les cas restants à 3 sont ceux où aucun collègue du même niveau ne peut échanger sans enfreindre une règle.

## Portée

- Seuls les plannings **générés ou régénérés après l'installation** sont concernés. Un planning déjà publié
  ne change pas ; pour en corriger un brouillon (ex. S49), régénérez-le.
- Aucune table, aucune donnée, aucun droit modifié. Seul planning-backend est reconstruit.
- Chemin historique `GeneratePlanningAsync` (non utilisé) laissé tel quel.

## Tests

`Planning.UnitTests/PlanningV92Tests.cs` : 14 tests (rotation du samedi 4/4/4/4 sur 8 samedis, départage,
niveaux et journées figées, règle du vendredi, formation plateau, cas S49 3 → 2 sans changer les quotas,
alternance G1/G2 identique jusqu'à fin 2026 et sans double samedi ensuite, semaine précédente après S53,
rang du samedi qui avance à chaque samedi travaillé).
