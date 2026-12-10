# v119 — Congés : la date d'ancienneté suit la fiche RH

## Constat (diagnostic du 07/12/2026, prod)
- « Solde insuffisant … Disponible : −9,5 jours » (ADIN ACHIJA MARIEN) : Congés le croyait arrivé le 12/08/2026,
  alors que l'historique HTEL montre des congés dès janvier 2026. Acquis 4,5 j, pris 14 j.
- Les 302 fiches Congés prenaient la date du **compte** (jour de la synchronisation pour les comptes venus de
  l'annuaire), jamais la fiche RH : 26 employés ont des congés validés avant leur date Congés.
- Aucun double comptage HTEL ; la règle (1,5 j par mois complet depuis l'ancienneté) n'est pas en cause.

## Correctif
- `EmployeSnapshot.DateAncienneteFiche` : ancienneté de la fiche, sinon embauche, sinon entrée (même ordre que
  la consultation de l'annuaire déjà utilisée par Congés).
- `DirectoryEmployeeHrProfileCongeProjectionConsumer` : applique cette date à chaque changement de fiche RH.
- `DirectoryEmployeeCongeProjectionConsumer` : la date du compte ne remplace plus l'ancienneté d'une fiche existante.
- Installateur : réalignement des fiches existantes, listé puis appliqué après « OUI » ; anciennes dates
  sauvegardées en CSV, restaurables (`restaurer FICHIER.csv`).

## Reste aux RH
Les employés dont la fiche RH ne porte que la date de synchronisation (aucune date ne couvre leurs congés HTEL)
gardent un solde négatif tant que leur vraie date d'ancienneté n'est pas saisie dans la fiche : la saisie est
désormais reprise automatiquement par les Congés.
