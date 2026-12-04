# V121 — Congés HTEL : tous les trous fermés

Suite de la v119 (« Congés HTEL à venir »). Objectif : toute personne qui a un congé validé dans HTEL apparaît
dans l'historique des congés, le tableau de présence et le planning, sans manipulation.

| Trou (v119) | v121 |
|---|---|
| Seuls les congés pas encore terminés étaient repris ; un congé HTEL de la semaine dernière (après la date de la reprise de l'historique) ne l'était par personne. | La synchronisation reprend **tout congé HTEL qui se termine depuis le 1er janvier de l'an dernier** (passé, en cours, à venir) : c'est aussi le départ du compteur cumulé, donc les jours pris sont bien déduits. Les plus anciens restent à « Reprise de l'historique HTEL ». |
| Synchronisation automatique désactivée tant que les RH ne la cochaient pas. | **Active par défaut** (toutes les 4 heures). Les RH peuvent la décocher. |
| En automatique, un agent sans fiche Congés était écarté (annuaire lu seulement avec le jeton d'un utilisateur). | La tâche de fond lit l'annuaire avec la clé du service Congés : la fiche Congés est créée, le congé repris. |
| Fiche HTEL sans liaison et nom différent dans MyKyntus : non rattachée. | Rattachement aussi par **l'e-mail** de la fiche HTEL quand il ne désigne qu'un agent sans autre liaison (vaut aussi pour la reprise de l'historique). |
| Absence perdue côté Planning (agent créé dans le Planning après coup, message perdu) : jamais rattrapée. | À chaque synchronisation, les congés HTEL déjà synchronisés, toujours validés et pas terminés sont **renvoyés au Planning** (sans effet s'ils y sont déjà). |
| Années lues : l'année en cours (+ la suivante dès octobre). | L'an dernier, l'année en cours, la suivante dès octobre ; une année illisible n'empêche pas les autres. |

Inchangé, volontairement :
- une demande MyKyntus (en attente ou validée) sur les mêmes dates fait foi : la période HTEL est listée « déjà
  demandée dans MyKyntus » ; si elle est en attente, l'agent apparaît en congé dès sa validation ;
- un congé HTEL retiré n'est retiré de MyKyntus que s'il n'est pas terminé et vient de la synchronisation ;
- personne n'est notifié ; les plannings ne sont ni régénérés ni dépubliés (journées concernées marquées en congé,
  comme un motif saisi dans Présence) ;
- une fiche HTEL qui ne correspond à aucun agent (ni liaison, ni e-mail, ni nom unique) reste listée « non
  rattachée », à relier dans « Liaisons HTEL ».

Technique : `GET api/directory/htel/employe-interne/{id}` et `…/employe-interne/par-email` (clé
`CongesHtel:CleInterne`, en-tête `X-Conges-Htel-Key`), `ContexteServiceInterne` (portée de la tâche de fond),
`htel_avenir_auto` absent = actif, `SynchroHtelAVenirRapport.DepuisLe` / `Reconfirmes`.
Services : employee-directory-backend, conge-backend, planning-frontend (et planning-backend si la v119 n'est pas
encore installée).
