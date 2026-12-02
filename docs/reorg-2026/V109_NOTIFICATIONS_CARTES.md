# v109 — Notifications en cartes (modèle Outlook) et nom « My-Kyntus »

## À l'arrivée d'une notification
Une **carte** apparaît en bas à droite, comme les notifications d'Outlook. Elle contient :
- l'en-tête **My-Kyntus**, l'heure, et une croix pour masquer ;
- la **personne qui a fait l'action**, avec une pastille à ses initiales et son nom en gras. C'est « Vous » si c'est soi-même. Pour une notification automatique (rappel, alerte), c'est le module avec son icône ;
- le **titre** (par exemple « Congé validé ») et le **message**, sur 3 lignes au plus ;
- trois boutons :
  - **Supprimer** : la notification quitte la cloche ;
  - **Marquer lu** ;
  - **Masquer** : elle reste dans la cloche, non lue.

Un clic sur la carte ouvre la page concernée. La carte disparaît au bout de 9 s ; elle reste affichée tant que la souris est dessus. Trois cartes au plus sont empilées.

Toutes les rubriques passent par ces cartes : planning publié, congés (demande, validation, refus, annulation), demandes exceptionnelles, changements, renforts, présences, documents, formations, PRIME, parrainage, contrats et communications.

## Cloche et centre de notifications
Chaque notification y a la même présentation : pastille, nom, date, titre, message et module. Au survol apparaissent « Marquer comme lu » et « Supprimer ». La cloche est plus large (400 px) pour être plus lisible.

## Auteur des notifications (serveur Planning)
- La table `PlanningNotifications` reçoit **2 colonnes vides**, ajoutées au démarrage du service : `AuteurNom` et `AuteurAuthId`. Aucune donnée existante n'est modifiée.
- Une notification créée pendant l'action d'une personne connectée enregistre son nom au format « Prénom NOM », lu dans le Planning. Cela couvre : publier un planning, traiter une demande, saisir une présence, etc.
- Les décisions de congé, qui arrivent du service Congés, portent le nom du valideur.
- Une notification automatique reste sans auteur.
- Les demandes de congé à valider sont relues chaque minute au lieu de 5 : la carte arrive presque aussitôt.

## Supprimer
- Une notification enregistrée est supprimée de la base, et seulement pour son destinataire : `DELETE /api/planning/notifications/{id}`.
- Les notifications calculées par l'écran sont mémorisées comme supprimées.

## Nom de l'application
« **My-Kyntus** — Espace collaborateurs » remplace « Kyntus — Morocco — Plateforme RH ». C'est le cas à côté du logo, dans le titre de l'onglet et en bas du module Parrainage.

## Ce qui ne change pas
Les droits, les destinataires des notifications et les e-mails restent les mêmes. Les services reconstruits sont planning-backend et planning-frontend.
