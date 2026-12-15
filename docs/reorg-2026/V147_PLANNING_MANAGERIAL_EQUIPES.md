# v147 — Planning managérial par responsable : équipes, pause, samedi, alternance

Demande du 10–11/12/2026 (règles validées par AskUserQuestion) :
- un planning par responsable : l'Admin planifie les RP (planning Encadrement), chaque RP et son superviseur
  planifient leur équipe (superviseurs et référents), Faycal (responsable) la Formation et la Qualité ;
- un horaire = arrivée, début de pause et fin, réglables ; la case affiche l'arrivée et le début de pause ;
- formateurs / qualiticiens : 9:00 ou 9:30 → 19:00 ou 19:30, réglables, repos le samedi ;
- samedi : une personne parmi neuf à tour de rôle + Nouhayla KERKOUR tous les samedis ;
- CHERRAQ, SKOULI, Ghita, MAKHOUKH, BEANDERAHMANE couvrent l'ouverture, la fin de prod et les pauses
  (arrivées décalées, au moins un par horaire) — planifiés par leur RP et leur superviseur ;
- Orange : Hajar et Jamal alternent ; Idealisoa fixe à 10:00, Aymane fixe à 9:00.

## Ce qui change
- **Équipes** (`EncadrementEquipes`, n° -10, -11…) : créées, renommées, supprimées par l'Admin. Responsables : RP ou
  superviseurs (désignés par l'Admin) — ils génèrent, corrigent, publient et configurent. Membres : chefs de projet,
  superviseurs, référents ; une personne n'a qu'un planning parmi Encadrement et les équipes (l'Admin la déplace).
  Un membre voit sa ligne et celles de rang inférieur ; responsables, Admin et vue globale : tout.
- **Horaire** : début de pause facultatif (`EncadrementHoraires.DebutPause`), entre l'arrivée et la fin.
- **Membre** : samedi (`ModeSamedi`) = un sur deux (groupe G1 / G2, comme avant), tous, à tour de rôle (une personne
  par samedi parmi tous les « à tour de rôle » de tous les plannings, hors congé validé ce samedi), jamais ;
  « alterne avec » (`AlterneAvecUserId`) : deux personnes à horaire fixe échangent leurs horaires une semaine sur deux.
- Couverture ouverture / fin / pauses : horaires décalés avec un minimum de 1 chacun (rotation existante).

## Données
Table `EncadrementEquipes`, colonnes `EncadrementHoraires.DebutPause`, `EncadrementMembres.ModeSamedi` (défaut
« Groupe ») et `EncadrementMembres.AlterneAvecUserId`. Ajouts seulement ; rien n'est déplacé tant que l'Admin ne
compose pas les équipes.
