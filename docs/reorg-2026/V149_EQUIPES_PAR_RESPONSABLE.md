# v149 — Planning managérial : chaque RP ou superviseur crée son équipe

- **Plannings automatiques retirés** : les onglets « Encadrement », « Formation » et « Qualité » ne sont plus
  proposés ni ouverts (l'API répond « Ce planning a été retiré »). Leurs données restent en base (rien n'est
  effacé) ; leurs membres ne comptent plus nulle part (ni appartenance, ni tour du samedi).
- **« + Nouvelle équipe »** : Admin, RP (chef de projet) et superviseur. Un RP ou un superviseur qui crée une
  équipe en devient responsable : il génère, corrige, publie et configure son planning.
- **Membres** : un RP ou un superviseur n'ajoute que des personnes de **rang inférieur** (RP : superviseurs,
  référents, formateurs, qualiticiens ; superviseur : référents, formateurs, qualiticiens) et **de son périmètre** :
  placées dans ses unités, dont la fiche le désigne, ou désignées sur la fiche d'un agent de ses unités. Une
  personne n'est que dans une équipe active : un responsable ne la prend pas à une autre équipe (message avec le
  nom de l'équipe) ; l'Admin la déplace. L'Admin ajoute n'importe qui (dont les RP).
- **Responsables** : les responsables d'une équipe (et l'Admin) la renomment, la suppriment et désignent des
  co-responsables (RP ou superviseurs) ; un responsable ne se retire pas lui-même.
- **Visibilité** : inchangée (v147) — Admin / RH : toutes les équipes ; responsables : leur équipe ; membres :
  leur ligne et les rangs inférieurs.

Fichiers : `DroitsManagerial.cs` (EstRetire, CreeEquipe, GereEquipe, PeutAjouter, AccepteMembre, DesigneResponsables),
`PlanningEncadrementService.cs`, `PlanningEncadrementController.cs` (PeutDesignerResponsables = CreeEquipe), écran
`planning-encadrement` ; tests `PlanningManagerialV149Tests.cs`, `PlanningManagerialV147Tests.cs`.
