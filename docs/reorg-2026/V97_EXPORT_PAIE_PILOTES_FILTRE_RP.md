# V97 — Export de paie : les pilotes seuls, et un filtre par rôle

## Le besoin

L'export de paie mélangeait tous les rôles. Il doit porter sur les **pilotes** — ce sont eux qui sont
planifiés en production — et permettre de consulter les autres rôles à la demande, dont les **RP**.

## Ce qui est ajouté

Un **filtre « Rôle »** dans la barre de filtres de l'export (Présences › Export paie), entre les cellules
et les contrats. Cinq choix :

| Choix | Ce qu'il montre |
|---|---|
| **Pilotes** *(par défaut)* | les agents de production, et eux seuls |
| RP | les responsables de pôle (« chef de projet » dans certaines bases) |
| Superviseurs | les superviseurs |
| Référents techniques | les référents techniques (« coach » dans certaines bases) |
| Tous les rôles | l'ancien comportement, tout le monde |

Le filtre agit sur le tableau affiché, sur les indicateurs du haut (agents exportés, jours travaillés,
pénalités, EVP) **et sur le fichier téléchargé** : ils lisent tous la même liste filtrée.

## Reconnaissance des rôles

Les rôles portent plusieurs noms selon leur ancienneté en base. Le filtre les reconnaît tous, sans tenir
compte des accents, des espaces ni des tirets bas :

- **Pilote** : `Pilote`, `Employee` (ancien nom du même rôle) ;
- **RP** : `RP`, `Chef de projet` ;
- **Référent technique** : `Référent technique`, `Coach` ;
- **Superviseur** : `Superviseur`.

Les quatre ne se recouvrent jamais : un agent tombe dans un seul filtre. C'est vérifié par un test.

## Ce qui ne change pas

- **Aucune donnée, aucune table, aucun calcul de paie.** Seul l'affichage est filtré ; les montants, les
  jours travaillés et les éléments variables d'un agent sont identiques à avant.
- **Aucun droit modifié.** Qui voyait l'export le voit toujours, avec le même périmètre.
- **Les autres filtres** (activité, pôle, cellule, contrat, formation, alertes, recherche, tri) sont
  inchangés et se combinent avec celui-ci.
- **Seul `planning-frontend` est reconstruit.** Aucun service serveur n'est touché.

À noter : l'export s'ouvre désormais sur les pilotes. Pour retrouver exactement l'ancienne vue, choisissez
« Tous les rôles ».

## Deux tests cassés, réparés au passage

La suite de tests du frontend ne **compilait plus** avant cette version, donc personne ne pouvait la lancer.
Deux causes, sans rapport avec la paie, corrigées ici :

- `tsconfig.spec.json` ne déclarait pas les types `node`, alors qu'un test lit des fichiers
  (`node:fs`, `node:path`, `__dirname`, `process`) ;
- un test de `paie.util` construisait une pénalité sans son champ `occurrences`, devenu obligatoire.

Après correction : **588 tests passent**. Les 5 tests et 29 fichiers encore en échec sont antérieurs à cette
version (composants sans fournisseurs de test) et ne sont pas traités ici.

## Technique

- `presences/lib/presence.util.ts` : `estPilote`, `estRp` (à côté de `estSuperviseur` et
  `estReferentTechnique` qui existaient déjà).
- `presences/lib/paie.util.ts` : `LignePaie.role`, repris de l'agent.
- `presences/pages/presences-export.component.ts` / `.html` : signal `roleFiltre` et son menu déroulant.
- `presences/lib/role-paie.v97.spec.ts` : 5 tests.

## Vérifications

- Suite de tests du frontend : 588 réussis, dont les 5 nouveaux. **Aucun échec ajouté** par rapport à la
  même base sans la v97 (583 réussis, mêmes 5 échecs antérieurs).
- Construction Angular en configuration production : réussie.
