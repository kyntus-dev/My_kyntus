# v126 — Plusieurs chefs de projet, superviseurs et référents techniques sur une fiche

Demande : choix multiple dans la section « Responsables » de la fiche employé, sans casser l'existant.
Règle validée (07/12) : **« Voir et agir, principal inchangé »**.

- Le **principal** (liste déroulante actuelle) ne change pas : seul N+1, seul rattachement des primes, seul
  « manager » des congés comme aujourd'hui.
- Les **ajoutés** (« + Ajouter un autre … ») voient l'agent et agissent sur lui : ReBAC de l'annuaire
  (`GetManagedEmployeeIdsAsync` → file de validation des congés, contrôle « peut agir », périmètre des primes)
  et tableau des présences du Planning.
- Choix parmi tous les titulaires actifs du rôle dans l'Organisation RH ; le principal n'y figure jamais.

## Données (ajout seulement)
- Annuaire : `employees."ResponsablesSupplementaires"` (text, JSON) ; Planning : `user_hr_profiles."ResponsablesSupplementaires"`.
  Format : `{"chefsDeProjet":[…],"superviseurs":[…],"referentsTechniques":[…]}` ; vide = NULL.
- Requêtes : `responsablesSupplementaires` (null = inchangé). Message `DirectoryEmployeeChangedMessage` :
  3 listes (état complet ; absentes = message ancien, ignoré).
