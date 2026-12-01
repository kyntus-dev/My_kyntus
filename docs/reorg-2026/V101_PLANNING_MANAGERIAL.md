# V101 — Planning managérial, filtre « Rôle » du tableau des présences

## 1. Planning managérial (ancien « Planning de l'encadrement », v100)

**Nouveau nom.** Le menu, la page et la rubrique d'Accès par rôle / par compte s'appellent désormais
« Planning managérial ». L'identifiant de la rubrique (`planning-encadrement`) ne change pas : les droits
déjà réglés restent tels quels.

**Liste des pôles « Contrat › Pôle ».** Chaque pôle est libellé avec son contrat (activité opérationnelle
de l'annuaire), par exemple « Orange › INEO ». Seuls les pôles où sont rattachés des RP, superviseurs,
référents techniques, formateurs ou qualiticiens (par leur service, leurs sous-services ou services gérés),
ou qui ont déjà des membres, sont proposés. Tri : contrat, puis pôle. Annuaire injoignable : le pôle
s'affiche sous son nom seul (rien d'autre n'en dépend).

**Une couleur par activité.** L'activité d'une personne est la ou les cellules qu'elle occupe ou encadre
dans le pôle (par exemple « INEO », « Appels post »). Sans cellule dans le pôle : sa cellule dans un autre
pôle, sinon une activité tirée de son rôle (Formation, Qualité, Pilotage du pôle). Chaque activité reçoit
une couleur distincte (ordre alphabétique) : nom de la personne dans le tableau, pastille dans l'onglet
Membres, légende au-dessus du tableau, et dans le fichier Excel.

**Heures saisies à la main.** Dans une case : « ✎ Saisir les heures… » ouvre deux champs début / fin et le
choix de l'horaire de rattachement :

- sur un horaire (par exemple « Journée » de 09:30 à 17:30) : l'horaire ajusté compte toujours pour son
  minimum et pour la rotation ;
- « Horaire libre » : la personne est présente sur ces heures, sans compter pour aucun minimum.

La case est marquée ✎ et gardée par les régénérations ; « ↺ Rendre à la génération » efface les heures.
Colonnes ajoutées : `EncadrementAffectations.Debut` / `Fin` (heures, vides par défaut), créées au démarrage.

**Rotation hebdomadaire garantie.** Chacun garde le même horaire du lundi au vendredi et passe à l'horaire
suivant la semaine d'après (ordre des horaires du pôle, en boucle : ouverture → … → fin de service →
ouverture). L'affectation de la semaine est calculée de façon optimale (méthode hongroise) :

1. le moins possible de personnes gardent l'horaire de la semaine passée — jamais quand une autre
   répartition le permet ;
2. puis le moins possible de personnes sautent un tour ;
3. à égalité, l'ouverture et la fin de service vont à qui les a eues le moins sur 8 semaines.

Les minimums restent prioritaires : si un congé fait tomber un horaire sous son minimum un jour donné, une
personne d'un horaire en surnombre le rejoint **ce jour-là seulement** ; le samedi, les minimums du
samedi sont tenus de la même façon. Une colonne « Rotation » montre « semaine passée → cette semaine » ;
elle est en rouge si une personne garde le même horaire (cas impossible à éviter, ou correction à la main).

*Simulation : 400 pôles × 8 semaines (2 à 15 personnes, 1 à 4 horaires, minimums et congés aléatoires) :
aucune case vide, aucun samedi hors groupe, aucun minimum manqué quand l'effectif le permet ; sans congé,
personne ne change d'horaire en cours de semaine, et le nombre de « même horaire que la semaine passée »
est exactement le minimum théorique (140 / 140).*

**Export Excel.** Bouton « ⤓ Excel » dès qu'une semaine générée est visible (consultation comprise) :
une feuille avec personnes, rôle, activité (en couleur), groupe du samedi, les six jours (couleurs
ouverture / fin de service / repos / congé / férié, * = corrigé à la main), la rotation, l'effectif /
minimum de chaque horaire (en rouge s'il manque du monde) et la légende. Fichier
`planning-managerial_<contrat-pôle>_S<nn>-<année>.xlsx`, paysage, une page en largeur.

## 2. Tableau des présences : filtre « Rôle », pilotes par défaut

Le travail fait pour l'export de paie (v97) s'applique au tableau : une liste « Rôle » — Pilotes (par
défaut), RP, Superviseurs, Référents techniques, Tous les rôles. Le tableau n'affiche donc plus, par
défaut, que les pilotes : un référent technique (ou un RP, un formateur, un qualiticien…) n'apparaît plus
à côté d'eux, quelle que soit l'orthographe de son rôle. Le compteur annonce « n / N pilotes ».
Les listes « Superviseurs » et « Référents techniques » (tableaux dédiés) fonctionnent comme avant et
passent avant ce filtre. « Réinitialiser » revient aux pilotes. Les rôles et postes ne changent pas.

## Ce qui ne change pas

- Planning des agents, présences saisies, export de paie, droits existants.
- Semaines du planning managérial déjà générées : affichées telles quelles ; la rotation hebdomadaire
  s'applique aux prochaines générations (une semaine en brouillon peut être régénérée).

## Tests

- `GenerateurEncadrementV100Tests.cs` : 46 tests (dont la rotation hebdomadaire sur 6 semaines, le minimum
  tenu un jour de congé, la méthode hongroise, l'activité par rôle, l'horaire de la semaine).
- Service rejoué hors base : 79 contrôles (libellés Contrat › Pôle, annuaire en panne, pôle sans
  encadrement écarté, activités, heures saisies gardées puis effacées, rotation d'une semaine à l'autre).
- Frontend : `planning-encadrement.util.spec.ts` (couleurs, heures, rotation, contenu Excel, nom du
  fichier) et `role-tableau.v101.spec.ts` (filtre « Rôle » du tableau des présences).
