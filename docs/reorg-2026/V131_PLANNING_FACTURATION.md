# v131 — Planning Facturation saisi à la main, première connexion avec mot de passe commun

## Planning Facturation (règles validées le 08/12/2026)
- Équipes concernées : cellules nommées dans `PlanningManuel__Cellules` (virgules), « Facturation » par défaut.
- Écran Planification › « Planning Facturation » (`/planning-facturation`) : grille du mois comme le modèle Excel
  (« 9h30 », OFF, Férié), import et export du modèle Excel.
- Saisie : référent technique, superviseur et chef de projet de l'équipe (périmètre ou désignés sur la fiche d'un agent),
  Admin et RH. L'équipe voit tout le planning en lecture.
- « 9h30 » = 9h30 → 18h30, pause 1 h (8 h de production). Le dimanche ne peut être que OFF.
- Enregistrement dans les plannings habituels : semaines publiées, une journée par agent. OFF = aucune journée,
  Férié = journée fériée. Congés validés et motifs de Présence (arrêt maladie…) mettent la journée en absence,
  la journée prévue est gardée. Retards, heures, présences, paie et « Mes plannings » fonctionnent comme partout.
- Ces équipes ne sont jamais générées ni régénérées automatiquement. La génération, la synchronisation de l'effectif
  et l'impact des congés passent par un marquage simple, sans régénération.
- Une journée déjà déclarée, ou planifiée dans une autre équipe (renfort), n'est pas modifiée.

## Première connexion (mot de passe commun)
- Base Auth : colonne `Users.DoitChangerMotDePasse` (fausse par défaut), validée par l'utilisateur.
- Utilisateurs › « Régénérer par groupe » : case « Mot de passe commun de première connexion ». Admin / RH saisit le
  mot de passe ; il n'est ni stocké ailleurs, ni renvoyé, ni affiché. Il fait 12 à 64 caractères (règle Auth inchangée).
- À la connexion, le jeton porte `kyntus_doit_changer_mdp` : toutes les pages ramènent à « Changer mon mot de passe ».
  Une fois le mot de passe changé, l'indicateur est retiré, puis on se reconnecte.

## v135 — « Mot de passe oublié » : changement imposé
Le mot de passe envoyé par e-mail après « Mot de passe oublié » est provisoire : à la connexion, l'application
impose « Changer mon mot de passe » (même mécanisme que le mot de passe commun, indicateur Auth v131).
Les réinitialisations faites par Admin / RH (bouton « Régénérer ») ne changent pas.

## v137 — Facturation Orange, affichage du modèle, enregistrement
- Une seule équipe « Facturation » regroupe toutes les unités dont la cellule ou le nom commence par « Facturation »
  (Facturation, Facturation Bytel, Facturation Orange…), comme le planning Excel partagé.
- Grille au format du modèle : cases lisibles (9h30, OFF, Férié) en couleurs pleines, semaines S-49… sur toute leur
  largeur, en-têtes et noms figés, sans la barre de recherche automatique des listes.
- « Enregistrer » refusé (« fonctionnalité retirée ») : la route tombait sous une rubrique générale du Planning
  retirée à certains rôles. `/api/planning/planning-manuel` est désormais « core » dans la table des droits :
  les droits sont ceux de l'équipe, vérifiés par le service.
