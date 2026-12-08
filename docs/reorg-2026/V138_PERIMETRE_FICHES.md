# v138 — Chaque responsable voit tout son périmètre, d'après les fiches (liste des collaborateurs)

Demande du 08/12/2026 : « chacun doit voir son périmètre complet, en se basant sur le fichier ». Exemple : Salima
DRIFF (chef de projet) ne voyait rien dans le tableau de présences filtré sur Bytel TISSEO, alors que l'Admin
voyait tout.

Règle : un responsable voit les agents de ses affectations (pôle, cellule, unité, comme avant), plus tous les
agents actifs dont la fiche le désigne comme chef de projet, superviseur ou référent technique, en principal ou
en ajouté. La v126 ne couvrait que les ajoutés.
- Planning (présences, plannings d'équipe, renforts, demandes exceptionnelles, Mon équipe) : le périmètre de
  PlanningPerimeterResolver inclut les unités de ces agents. Ce calcul n'est pas mis en cache.
- Annuaire (congés, ReBAC « managed-employees ») : ces agents sont ajoutés à l'ensemble géré.

L'aperçu de l'installateur (lecture seule) liste, par responsable, les agents confiés par les fiches que ses
affectations ne couvraient pas.
