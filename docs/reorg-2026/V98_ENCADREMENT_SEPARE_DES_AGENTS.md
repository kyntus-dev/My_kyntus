# V98 — Superviseurs et référents techniques séparés des agents

## Le besoin

Les superviseurs et les référents techniques ne doivent plus apparaître au milieu des agents. Ils gardent
leur rôle et leur poste, mais restent indépendants du rôle pilote.

## Ce que l'audit a montré

Les quatre endroits signalés n'étaient pas tous en cause. L'audit du code donne :

| Endroit | État avant la v98 |
|---|---|
| Bandeau « N poste(s) demandés par jour » et effectif planifiable | **déjà correct** — `PlanifiableEmployeeCount` applique `PostesProduction.Planifiable`, qui exclut superviseur, manager, chef de projet, RP, référent technique et coach |
| Génération du planning hebdomadaire | **déjà correct** — la même règle filtre les agents avant génération |
| Tableau des présences et effectifs | **en cause** — l'encadrement n'était écarté que pour les chefs de projet ; un Admin, un RH ou un superviseur le voyait mêlé aux agents |
| Périmètre superviseur | **en cause** — la liste mélangeait référents techniques et pilotes, l'écran l'annonçait même en toutes lettres |

La v98 corrige les deux cas réels. Les deux autres sont inchangés parce qu'ils étaient déjà justes.

## Ce qui change

**Tableau des présences.** Le tableau principal ne contient plus que des agents, pour tout le monde.
Superviseurs et référents techniques restent consultables par les listes **« Superviseurs »** et
**« Référents techniques »** déjà présentes au-dessus du tableau : en choisir une ouvre leur tableau
dédié, exactement comme avant pour les chefs de projet. Les droits ne changent pas : qui pouvait saisir
leurs présences le peut toujours.

Le compteur d'effectif suit la même règle : il annonce le nombre d'agents, en cohérence avec ce qui est
affiché. Avant, il comptait l'encadrement placé dans une cellule.

**Périmètre superviseur.** Un menu **« Rôle »** à côté de la recherche, réglé sur **Agents** par défaut.
Les autres choix sont **Encadrement** et **Tous les rôles**. Le compteur « N / N » et le décompte des
sortis suivent le filtre.

## Ce qui ne change pas

- **Les rôles et les postes ne sont pas modifiés.** Personne ne change de rôle en base ; seul l'endroit
  où la personne s'affiche change. Un test le vérifie.
- **Aucun droit modifié.** Les règles de visibilité et de saisie de l'encadrement (v61, v62) sont
  intactes ; la v98 ne fait que cesser de le mêler aux agents.
- **Aucune donnée, aucune table, aucun calcul.** Seul `planning-frontend` est reconstruit.
- **Les autres filtres** (activité, pôle, cellule, contrat, formation, recherche, tri) sont inchangés.

À noter : le tableau des présences et le périmètre s'ouvrent désormais sur les agents seuls. Pour
retrouver l'ancienne vue du périmètre, choisissez « Tous les rôles » ; pour les présences de
l'encadrement, utilisez les listes « Superviseurs » et « Référents techniques ».

## Technique

- `presences/pages/presences-tableau.component.ts` : la séparation de l'encadrement s'applique à tous les
  profils, plus seulement au chef de projet ; `totalAgents` ne compte plus l'encadrement.
- `prime/pages/superviseur-scope-page.component.ts` : signal `filtreRole` et son menu.
- `presences/lib/encadrement-separe.v98.spec.ts` : 7 tests.

## Vérifications

- Suite de tests du frontend : **595 réussis**, dont les 7 nouveaux. **Aucun échec ajouté** par rapport à
  la même base sans la v98 (588 réussis, mêmes 5 échecs antérieurs aux versions récentes).
- Construction Angular en configuration production : réussie, filtre présent dans le bundle.
