# v112 — Validation des renforts : le détail reste affiché

**Avant**
- Après « Valider la sélection » ou « Annuler la demande », la fenêtre de détail se fermait.
- En la rouvrant, le tableau ne montrait que les volontaires « Accepté ». Les agents retenus passent « Sélectionné » et les autres « Non retenu » : la liste semblait vide (« Aucun accepté pour le moment »).

**Maintenant**
- La fenêtre reste ouverte et se met à jour sur place, sans clignoter. Elle ne se ferme qu'avec « Fermer ».
- Le tableau « Volontaires » montre, dans cet ordre, les agents **retenus**, ceux qui ont **accepté** (avec une case à cocher tant que la demande est ouverte) et ceux qui sont **non retenus**.
- Une ligne d'état résume la demande : statut, nombre de retenus sur le nombre de postes, sans réponse, ont décliné.

Aucune règle ni donnée modifiée. Service reconstruit : planning-frontend.
