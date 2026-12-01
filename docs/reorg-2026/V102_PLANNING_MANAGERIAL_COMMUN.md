# V102 — Un seul planning managérial, cases aux couleurs des activités

## Le besoin

- Plus de liste déroulante des pôles (« Bytel Kyntus › Pôle client ») : **un seul planning managérial
  commun** pour tout l'encadrement (RP, superviseurs, référents techniques, formateurs, qualiticiens), toutes
  activités confondues.
- Les couleurs des activités **dans le planning lui-même**, à l'écran, et pas seulement sur les noms.

## Ce qui change

**Un planning commun.** Horaires, minimums, membres et semaines sont communs à tous. La page s'ouvre
directement sur ce planning ; la liste des pôles a disparu. Toute personne qui a le droit « Voir » le
consulte (semaines publiées) ; « Agir » et « Configurer » restent ceux de la v100.

**Reprise automatique de ce qui était déjà saisi** (une seule fois, au démarrage, si le planning commun
est encore vide) :
- tous les membres déjà ajoutés pôle par pôle deviennent membres du planning commun (une ligne par
  personne, avec le groupe du samedi qu'elle avait) ;
- les horaires du pôle qui en avait le plus deviennent les horaires communs — **les minimums sont à
  revoir** dans l'onglet « Horaires et minimums », puisqu'ils portent désormais sur tout l'encadrement.

Les anciennes semaines générées par pôle restent en base, simplement plus affichées.

**Activité de chacun** (sa couleur) : sa cellule ; à défaut la cellule qu'il encadre, ou le pôle s'il en
encadre plusieurs (cas du RP) ; sinon Formation, Qualité… selon son rôle.

**Couleurs dans le planning.** Chaque case travaillée prend la couleur de l'activité de la personne. Repos,
congé et férié gardent leurs couleurs (gris, orange, bleu). L'ouverture et la fin de service sont marquées
par un trait sur le bord de la case (orange à gauche, violet à droite). Légende des activités au-dessus du
tableau. Dans le fichier Excel, mêmes couleurs ; « (O) » ouverture, « (F) » fin de service.

## Données

Au démarrage du Planning : les liens « pôle » des trois tables `EncadrementHoraires`,
`EncadrementMembres`, `EncadrementPlannings` vers `Floors` sont retirés (le planning commun porte le
n° 0, qui n'est pas un pôle), puis la reprise ci-dessus. Aucune autre table n'est touchée. Script vérifié
sur PostgreSQL 16 : rejouable sans effet, reprise faite une seule fois.

## Ce qui ne change pas

Rotation hebdomadaire, heures saisies à la main, export Excel, filtre « Rôle » du tableau des présences
(v101), droits, planning des agents.
