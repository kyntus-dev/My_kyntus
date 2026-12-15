# v140 — Tableau des présences : chefs de projet et superviseurs consultent tout

Décision métier (8 décembre 2026) : partout, chacun reste limité à son périmètre. Seule exception, l'écran
« Tableau des présences » : les chefs de projet (RP) et les superviseurs y voient tous les agents de
l'entreprise, mais ne saisissent que pour les agents de leur périmètre.

- `GET api/planning/presences?vue=tableau` : seul l'écran Tableau des présences envoie `vue=tableau`.
  Retards et autorisations, export paie et autres écrans : périmètre inchangé.
- Lignes hors périmètre : `Modifiable = false` (cases désactivées, info-bulle « Hors de votre périmètre »).
- `SaisirAsync` refuse toujours une saisie hors périmètre (403), quel que soit l'écran.
- `ConsultationEtendue` n'ouvre pas les outils réservés à Admin / RH / portée globale (historique HTEL…) :
  `ToutesActivites` reste faux.
- Référents techniques et autres rôles : inchangés.
