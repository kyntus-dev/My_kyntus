# v141 — Planning Facturation : grille lisible, au format du modèle Excel

- Cases illisibles (« 9 », « ( », « O ») : les styles globaux des champs (.ks-content input … !important)
  et le remplissage des cellules réduisaient la case à ~20 px. Règles renforcées (comme le planning IT) :
  la case occupe toute la cellule, texte centré.
- Lignes regroupées comme le modèle : unité Bytel (bleu marine), l'autre unité (orange, Orange dans le
  modèle), puis l'encadrement (référents, superviseurs) en gris ; libellé = nom réel de l'unité.
- En-têtes bleu marine / texte blanc ; OFF en jaune pâle (#FFF2CC) comme le modèle.
- Export Excel dans l'ordre de la grille. `PlanningManuelLigneDto.Unite` (nom de l'unité de l'agent).
- Aucune règle de saisie, de droits ni de calcul modifiée.
