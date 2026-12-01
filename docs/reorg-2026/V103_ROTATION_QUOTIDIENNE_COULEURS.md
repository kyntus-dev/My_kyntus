# V103 — Rotation au jour le jour (comme les agents) et couleurs visibles dans le planning managérial

## Rotation

La v101 / v102 gardait le même horaire toute la semaine (rotation d'une semaine à l'autre). C'était une
erreur d'interprétation : le planning des agents tourne **chaque jour**. La v103 revient à la rotation des
agents (celle de la v100) :

- jamais deux jours de suite sur le même horaire quand c'est évitable (samedi compris, voisin du vendredi) ;
- un même horaire au plus N fois dans la semaine ;
- l'ouverture et la fin de service vont à qui les a eues le moins (semaine en cours et 8 semaines
  précédentes) ;
- minimums par horaire tenus d'abord ; un minimum impossible est signalé.

Simulation (400 plannings × 8 semaines) : aucun minimum manqué quand l'effectif le permet, aucun samedi
hors groupe, répétitions « même horaire que la veille » au minimum théorique (1910 / 1910), écart des fins
de service entre membres : 1 en médiane sur 8 semaines.

La colonne « Rotation (semaine passée → cette semaine) » est retirée de l'écran et de l'Excel.

**À faire après l'installation** : régénérer les semaines en brouillon (« Régénérer ») pour qu'elles
prennent la rotation quotidienne ; les cases corrigées à la main restent.

## Couleurs

Les couleurs d'activité sont désormais posées avec une priorité qu'aucun style général de l'application
ne peut écraser (les listes déroulantes des cases restent transparentes par-dessus), et la palette est plus
soutenue que les pastels de la v101. Chaque case travaillée et chaque nom portent la couleur de l'activité ;
repos, congé et férié gardent leurs couleurs ; légende « Activités » au-dessus du tableau. Un test d'affichage
vérifie que chaque case travaillée et chaque nom reçoivent bien la couleur de leur activité.

## Ce qui ne change pas

Planning commun (v102), heures saisies à la main, export Excel (sans la colonne rotation), filtre « Rôle »
du tableau des présences, droits, planning des agents. Aucune table modifiée.
