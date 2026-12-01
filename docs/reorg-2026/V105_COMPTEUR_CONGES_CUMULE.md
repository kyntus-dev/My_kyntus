# V105 — Compteur de congés cumulé (1,5 j par mois depuis l'ancienneté, historique HTEL)

## La règle

Les congés annuels s'acquièrent **mois par mois depuis la date d'ancienneté**, sans remise à zéro au
1er janvier : 1 an = 18 j, 1 an et 1 mois = 19,5 j, 1 an et 2 mois = 21 j…

| Élément | Calcul |
|---|---|
| Acquis | 1,5 j par mois complet (mineur : 2 j), + bonus d'ancienneté de 1,5 j par an et par tranche de 5 ans, acquis lui aussi mois par mois ; 30 j par an au plus |
| Pris | tous les congés annuels validés depuis le départ du compteur (MyKyntus et historique HTEL) |
| Restant | acquis − pris (négatif possible si l'historique HTEL montre plus de jours pris qu'acquis) |
| Accès | inchangé : 6 mois après la date d'ancienneté |

Exemple — Omar, ancienneté 10/08/2025, au 01/12/2026 : 15 mois complets → **22,5 j acquis**, moins ses
congés pris depuis (8 j en 2026, plus ceux de 2025 s'il y en a dans HTEL).

## Le départ : l'historique de l'API HTEL

L'application ne connaît les congés pris que par l'historique repris de l'API HTEL (puis par MyKyntus).
Le compteur part donc de la **date d'ancienneté, au plus tôt du 1er janvier de la plus ancienne année
reprise de l'API**. Sans cette limite, un salarié arrivé en 2015 aurait environ 210 jours acquis face à
quelques congés connus.

- À l'installation : départ = 1er janvier de la plus ancienne année déjà reprise de HTEL.
- Écran « Reprise de l'historique HTEL » : nouveau champ **« Depuis l'année »** pour reprendre plusieurs
  années d'un coup (les années passées en entier, l'année choisie jusqu'à la date indiquée). Le départ
  recule au 1er janvier de la plus ancienne année reprise (il n'avance jamais).
- La liste « Compteurs négatifs » de l'aperçu suit le compteur cumulé.
- « Annuler toute la reprise HTEL » referme le compteur : on revient au solde annuel d'avant.
- Tant qu'aucun historique n'est repris, le solde annuel d'avant la v105 s'applique (rien ne change).

## Où il s'applique

Affichage (« Mes congés » : Acquis / Pris / Restant / Compteur cumulé, avec le nombre de mois et la date
de départ ; suivi de pointage), et toutes les vérifications de solde : nouvelle demande, modification,
validation. Une correction de la date d'ancienneté (fichier RH, v104) est prise en compte dès la lecture
suivante.

## Données

Une table ajoutée au démarrage du service Congés : `conges_parametres` (début de l'historique). Aucune
table existante modifiée. Les lignes de solde par année restent ; celle de l'année en cours porte le
compteur cumulé.

## Tests

- `CompteurCumuleV105Tests.cs` : 1 an / 1 an et 1 mois / 1 an et 2 mois, cas d'Omar (22,5 j), départ à
  l'historique pour un ancien (bonus compris), mineur, mois complets (fins de mois), restant porté par la
  ligne de l'année, négatif possible.
- Script SQL vérifié sur PostgreSQL 16 (table vide sans historique, départ = plus ancienne année reprise,
  jamais avancé).

## V106 — Départ du compteur réglable, année HTEL vérifiée prise en compte

Constat après la v105 : le compteur partait du 01/01/2026 (seule année reprise de HTEL), d'où 16,5 j
acquis pour une ancienneté au 10/08/2025 au lieu de 22,5 j.

- **Départ réglable** : dans « Reprise de l'historique HTEL », un encadré « Compteur cumulé des congés »
  montre le départ actuel et permet aux RH de le fixer (ex. 01/01/2025). Les soldes suivent dès leur
  prochain affichage. API : `GET` / `PUT /api/conges/import-htel/compteur?debut=aaaa-mm-jj` (Admin, RH).
- **Reprise « Depuis l'année »** : une année dont l'API HTEL renvoie des congés recule le départ au
  1er janvier une fois appliquée, même si toutes ses périodes étaient déjà reprises (avant : seulement si
  de nouvelles périodes étaient importées). Une année sans aucune période dans HTEL ne compte pas.

## V107 — Départ automatique : au plus tard le 1er janvier de l'année précédente

Constat après la v106 : tant que les RH n'avaient pas fixé le départ à la main, le compteur restait au
01/01/2026 (16,5 j pour Omar au lieu de 22,5 j).

- Le départ effectif du compteur est désormais **au plus tard le 1er janvier de l'année précédente**
  (cumul sur deux années consécutives), sans action des RH. Une date plus ancienne (reprise HTEL ou
  saisie RH) reste prise en compte.
- Chacun cumule donc depuis son ancienneté si elle date de l'an dernier ou de cette année : ancienneté
  10/08/2025 → 22,5 j acquis au 01/12/2026, restant 22,5 − 8 = 14,5 j.
- Les congés de l'an dernier ne sont déduits que s'ils sont dans l'application : reprendre HTEL
  « Depuis l'année » = année précédente.
- Tests : `CompteurDebutEffectifV107Tests.cs`.
