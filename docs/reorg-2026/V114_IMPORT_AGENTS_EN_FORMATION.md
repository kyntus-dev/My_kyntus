# v114 — Import des agents en formation (fichier RH)

Écran : Utilisateurs › Liaisons HTEL › « Importer des employés » (fichier RH).

## Ce qui change

- Le fichier « agents en formation » (Nom, Prénom, CIN / Identifiant, Date de naissance, Situation
  familiale, Nombre d'enfants, Adresse, Email, Téléphone, **Formation**, **TYPE DE FORMATION**,
  **Date de début de formation**…) est lu ligne par ligne :
  - « Formation » = Oui → la case **En formation** de la fiche est cochée (Non → décochée) ;
  - « Type de formation » → **contractuel** / **non contractuel** (« formation non contractuelle »,
    « hors contrat », « contractuelle »… reconnus) ;
  - « Date de début de formation » → **Date début formation** ;
  - **Date fin prévue = début + 1 mois** (sauf si le fichier a une colonne de fin prévue).
- Sans colonne « Formation », un type ou une date de début renseignés valent « en formation ».
  Une ligne sans indication suit la case du lot (« En formation (lignes sans indication) »), qui a
  désormais sa propre date de début (fin prévue un mois après). Avant, cocher « Tous en formation »
  faisait échouer chaque ligne (dates de formation obligatoires non envoyées).
- Le parcours de formation initiale est créé pour chaque agent créé en formation, comme à la
  création manuelle d'une fiche ; un échec est signalé sur la ligne sans annuler la fiche.
- Dates écrites mois/jour/année par Excel (« 11/18/2026 », « 3/17/1989 ») : reconnues colonne par
  colonne, seulement quand le fichier le prouve (un 2ᵉ nombre > 12 et aucun 1ᵉʳ nombre > 12).
  Sinon la lecture jour/mois habituelle est gardée.
- La date d'embauche proposée est le début de formation commun du fichier (modifiable).
- L'aperçu affiche une colonne « Formation » (type, du … au …).

## Ce qui ne change pas

- Fiches existantes (même CIN / nom) : vérifiées et mises à jour comme avant ; la formation ne
  s'applique qu'aux nouvelles fiches.
- Un fichier sans colonne de formation est lu exactement comme avant.
- Aucune table modifiée ; règles de validation des dates de formation inchangées.

## Services

planning-backend, planning-frontend.

## v114b — Délai de la passerelle

L'import de 23 agents dépassait le délai par défaut de la passerelle (90 s) : la page affichait
« Le service est temporairement indisponible » et la demande était interrompue. La route
`/api/users/import-employes` reçoit 10 minutes (comme `/api/users/import/v2`). Installateur
`installer_v114b_passerelle.sh` : diagnostic en lecture seule, puis ajout de la route (sauvegarde du
fichier, passerelle recréée). Relancer le même fichier ne crée aucun doublon (CIN reconnu).
