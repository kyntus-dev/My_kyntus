# v139 — Périmètre par les fiches : jamais vers le haut

La v138 ajoute au périmètre d'un responsable les agents dont la fiche le désigne. L'aperçu de production a
montré des fiches de chefs de projet (ZEMMOURI Salaheddine, DRIFF Salima) qui nomment leurs propres
superviseurs ou référents. Ces liens ne viennent pas de la liste des collaborateurs (ces lignes n'y ont aucun
responsable). Sans garde-fou, ces subordonnés auraient vu, et pour les congés traité, leur chef de projet, et
en planning toute l'unité de celui-ci.

Règle v139 : une fiche n'élargit le périmètre que vers un rang strictement inférieur.
0 agent (pilote, qualiticien…) < 1 référent technique < 2 superviseur / manager < 3 chef de projet
< 4 direction / RH / admin.

- Planning (`PlanningPerimeterResolver.AvecFichesAsync`) et Directory (`OrgResponsibilityResolver`, ajout v138).
- Le v126 (responsables ajoutés côté Directory) n'est pas modifié.
- L'installateur liste à part les liens « vers le haut ou entre égaux » qui ne sont pas appliqués, pour
  correction éventuelle des fiches.
