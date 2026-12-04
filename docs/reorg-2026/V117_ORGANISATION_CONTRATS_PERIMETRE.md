# v117 — Organisation et contrats : chacun son périmètre

Décision (04/12/2026) : Admin et RH gardent la vue globale ; les autres voient leur périmètre, sauf le droit
« Voir les périmètres des autres encadrants ». **Exception** : le tableau des présences et la paie gardent
leur accès commun à tous les périmètres (aucun changement).

## Organisation (« Organisation », « Contrats, pôles et cellules », harmonisation, effectifs)
- Nouvelle route `GET /api/directory/org/overview/perimetre`, filtrée **par le serveur** :
  - périmètre = responsabilités en cours dans Organisation RH (chef de projet, superviseur, référent :
    pôles, cellules, services) et contrats dont le compte est responsable, étendus à tout leur contenu ;
  - les parents d'un nœud du périmètre restent affichés comme conteneurs (nom seulement) ;
  - agents : ceux des nœuds du périmètre, et le lecteur lui-même.
- Ces écrans lisent désormais cette route. La vue d'ensemble générale (`/overview`) reste le
  référentiel partagé des autres écrans (libellés, listes).
- Écritures (`[OrgWriteAccess]`) : un compte qui n'a que « Organisation › Modifier » (hors Admin, RH,
  `users:manage`, vue globale) ne modifie que les nœuds de son périmètre ; sans nœud dans l'adresse
  (créer un pôle, regrouper…) : refusé.

## Contrats de travail (`/api/contract`)
- Avant : aucun contrôle (tout compte connecté lisait, créait, modifiait, supprimait tous les contrats).
- Lecture : contrats des agents de son périmètre et les siens ; Admin, RH, vue globale : tous ; appels
  internes entre services (Parrainage) : inchangés.
- Écriture : « Contrats › Modifier » (nouveau verbe ; défaut Admin, RH, Superviseur — comme l'écran
  jusque-là), dans le périmètre. Boutons et pages de création / modification masqués sans ce droit.
- Le verbe est posé une seule fois au démarrage de l'annuaire (`VerbesAjoutes`).

## Services
employee-directory-backend, planning-backend, planning-frontend.
