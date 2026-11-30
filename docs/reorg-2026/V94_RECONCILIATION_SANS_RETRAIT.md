# V94 — La réconciliation ne retire plus de responsables, et on peut réinscrire ceux qu'elle avait retirés

## Le problème

Le bouton **Administration › Synchro organisation › « Lancer la réconciliation »** ne gardait qu'**un seul** responsable par pôle, cellule ou service (le dernier inscrit). Il retirait les autres sans le dire, alors que l'application autorise plusieurs responsables sur un même nœud.

Effets d'un clic :
- un RP retiré de son pôle ne voit plus rien dans Planification (Membres de mon équipe, Planning de l'équipe, etc.) ;
- il est aussi retiré dans Prime ;
- il repasse au rôle « Employé » dans Congés ;
- un référent ou un superviseur perd ses liens dans le Planning ;
- un pilote resté sans affectation perd son service.

Le rapport `liste_effets_reconciliation.sh` (30/11/2026, production) recense 5 clics : 17/11 (deux fois), 25/11, 26/11, et **30/11 à 09:36, avec 40 retraits**.

## Ce qui change

1. **Le bouton ne retire plus aucun responsable.** Ses autres étapes ne changent pas :
   - fiches en double par e-mail ;
   - import depuis Prime ;
   - pôle et cellule recalés d'après le service ;
   - envoi des fiches et des départs aux modules.
2. **Nouvel encadré dans Synchro organisation : « Responsables retirés par la réconciliation ».**
   - Les retraits sont listés par clic, avec la personne, la responsabilité, le nœud, qui est resté en place, et l'état actuel.
   - On coche les lignes à réinscrire, puis « Réinscrire la sélection », puis « Confirmer ».
   - Au premier affichage, **seules les lignes du clic le plus récent sont cochées** (décision du 30/11 : restaurer seulement le clic du jour). Les clics plus anciens restent affichés, décochés.

## Comment se fait la réinscription

- **La ligne fermée par le clic est rouverte telle quelle**, avec ses dates d'origine. Rien n'est retiré à personne, et ceux qui étaient restés en place le restent.
- **Le même message que le circuit normal d'Organisation RH est envoyé**, donc le Planning, Prime et les Congés se remettent à jour. Les périmètres en cache sont rafraîchis dans la minute.
- **Une fiche vidée par le clic est ré-ancrée sur la responsabilité rouverte**, comme le fait l'application après tout retrait. Une fiche vidée, c'est une fiche passée en « Employee », sans pôle ni service. Pour un pilote, cela lui rend son service, donc sa place dans le Planning. Une fiche qui n'a pas été vidée n'est pas modifiée.
- **Une ligne n'est jamais réinscrite si la situation a changé depuis.** Elle est affichée et ignorée si :
  - elle a déjà été réinscrite à la main ;
  - l'agent est inactif ;
  - le nœud est archivé ;
  - le pilote a été placé sur un autre service ;
  - la personne a reçu une autre responsabilité.
- **Chaque réinscription est tracée** dans l'historique : « Restauration après réconciliation du jj/mm/aaaa hh:mm ».
- **Tout est enregistré en une fois** : en cas d'erreur, rien n'est modifié.

## Ce qui ne change pas

- Aucune table, aucune migration.
- Aucun droit, aucune règle métier, aucun autre écran.
- La réinscription ne se fait **jamais automatiquement** : seulement après votre confirmation, ligne par ligne.
- Droits : la page Synchro organisation et les deux nouvelles API sont réservées à l'Admin et aux RH, comme le bouton existant.

## Fichiers

- `EmployeeDirectory.Infrastructure/Services/DirectoryReconciliationService.cs` : plus de dédoublonnage des responsables.
- `EmployeeDirectory.Infrastructure/Services/DirectoryWriteService.cs` : `ListerRetraitsReconciliationAsync` et `RestaurerRetraitsReconciliationAsync`.
- API : `GET /api/directory/reconcile/retraits` et `POST /api/directory/reconcile/retraits/restaurer`.
- Écran : `features/platform/pages/admin-org-sync.component.ts` et `admin-org-sync.util.ts` (avec ses tests).
- Tests serveur : `EmployeeDirectory.UnitTests/RestaurationReconciliationV94Tests.cs`.

## Vérifications

- Tests de l'écran : 3 réussis ; vérification stricte des types.
- Tests serveur (xUnit, base en mémoire) : RP co-responsable réinscrit sans retirer l'autre, seconde réinscription sans effet, pilote vidé qui retrouve son service, pilote déplacé et agent inactif ignorés. À lancer avec `dotnet test`. La construction de l'installateur compile le service.
