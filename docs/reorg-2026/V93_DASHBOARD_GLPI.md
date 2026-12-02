# V93 — Dashboard GLPI (lecture seule)

Nouvelle rubrique **Support IT › Dashboard GLPI** (`/support-it/glpi`). L'écran suit les tickets GLPI : indicateurs, graphiques par étage, statut, temps, équipe Support IT et catégories d'incidents. Les filtres sont communs à tout l'écran, et un clic sur un chiffre ou un graphique ouvre la liste des tickets correspondants.

## Ce qui ne change pas

- **GLPI n'est jamais modifié.**
  - Le service n'exécute que des `SELECT`, et un garde-fou dans le code refuse toute autre requête.
  - La session MySQL est ouverte en `READ ONLY` : MySQL refuse alors toute écriture, quel que soit le compte.
  - Le compte MySQL doit en plus n'avoir que le droit `SELECT` (voir plus bas).
- **Aucun identifiant de base n'arrive dans le navigateur.** Seul le service `glpi-backend` lit GLPI. Le navigateur appelle `/api/glpi/...` avec son jeton MyKyntus habituel.
- **Aucune base MyKyntus n'est touchée** : pas de table, pas de migration, pas de donnée.
- **Aucune règle métier, aucun droit existant, aucun écran existant n'est modifié.** Les ajouts sont les suivants :
  - un nouveau service (`GlpiService/Glpi.API`), indépendant ;
  - deux routes passerelle `GET /api/glpi` ;
  - une rubrique de droits `glpi.dashboard` ;
  - une entrée de menu, une route et un écran.
- **Si GLPI est lent ou en panne, seul cet écran est concerné.**
  - Le service lit GLPI toutes les 5 minutes, une seule fois pour tous les utilisateurs, et garde la dernière lecture réussie.
  - L'écran affiche alors « GLPI ne répond pas » avec l'heure de la dernière lecture.
  - Aucun autre service ne dépend de `glpi-backend`.
- **Sans connexion configurée**, le service démarre normalement et l'écran affiche « connexion non configurée ».

## Droits

- Rubrique **« Dashboard GLPI »** (module « Support IT »), droit *Voir*.
- Par défaut, seul l'Admin y a accès. Pour l'ouvrir à d'autres :
  - à un rôle : *Accès par rôle* ;
  - à une personne : *Accès par compte*.
- Le contrôle se fait **côté serveur, à chaque appel** :
  - le service vérifie `glpi.dashboard.View` auprès de l'IAM, comme pour Planning IT ;
  - la règle `AdminFeatureRouteMap` `/api/glpi → glpi.dashboard` applique aussi les retraits du Super Admin.
- Sans le droit, l'API répond 403 et le menu masque l'entrée.

## Règles de calcul (validées le 30/11/2026)

| Élément | Règle |
|---|---|
| Population | Tickets hors corbeille (`is_deleted = 0`). |
| Non résolus | Statut actuel 1, 2, 3, 4 ou 10, à l'instant (hors période). |
| En cours | Statut actuel 2 ou 3, à l'instant. |
| En attente | Statut actuel 4 ou 10, à l'instant. |
| Résolus | `solvedate` dans la période, avec la mention « dont N pas encore clos » (statut 5 à l'instant). |
| Clôturés | `closedate` dans la période. |
| Durée de résolution | De la création à `solvedate`, en jours, moyenne et médiane, sur les tickets résolus dans la période. |
| Incidents / Demandes | Type des tickets créés dans la période. La classification a changé en juillet 2026 : les périodes antérieures ne sont pas comparables. |
| Étages | Voir la correspondance ci-dessous. « Étage non précisé » et « Sans lieu » sont toujours affichés. |
| Statut (graphique) | Statut actuel des tickets créés dans la période. Nouveau et Planifié sont listés même à 0. |
| Catégories d'incidents | Incidents créés dans la période. « Sans catégorie » est affiché, avec pourcentage et rang. |
| Support IT | Membres du groupe GLPI **« Groupe IT »**. Un ticket compte pour le membre qui l'a passé en « Résolu » (5) ou « Clos » (6) dans l'historique GLPI (`glpi_logs`), dans la période. Choix possibles : Résolus, Clôturés, ou les deux (tickets uniques). |
| Technicien (liste) | Auteur du dernier passage en « Résolu », sinon en « Clos », sinon premier technicien attribué. |

Correspondance des étages :

| Étage affiché | Lieux GLPI |
|---|---|
| Étage 1 | « Etage 1 » et « KYNTUS MOROCCO > Premier étage » |
| Étage 2 | « Etage 2 » et « … > Deuxième étage » |
| Étage 3 | « Etage 3 » et « … > Troisième étage » |
| Étage 4 | « Etage 4 » |
| Étage 5 | « Etage 5 » |
| Étage 6 | « Etage 6 » et « … > Sixième étage » |
| Étage non précisé | « KYNTUS MOROCCO » seul |
| Sans lieu | Aucun lieu |

La liste de détail affiche :

- numéro, dates, statut, type, catégorie, étage, technicien et titre ;
- le lien « Ouvrir dans GLPI » si `KYNTUS_GLPI_URL_WEB` est renseigné ;
- au plus 500 tickets, les plus récents d'abord ; le total exact est toujours indiqué.

Le demandeur n'est ni lu ni affiché.

## À faire avant la mise en service

1. **Créer un vrai compte MySQL en lecture seule.** Le compte `glpibd` a tous les droits : il ne doit pas être utilisé ici. Ces commandes sont à exécuter par l'administrateur MySQL du serveur GLPI :

   ```sql
   CREATE USER IF NOT EXISTS 'mykyntus_ro'@'10.10.10.25' IDENTIFIED BY '<mot de passe fort>';
   GRANT SELECT ON glpi.glpi_tickets        TO 'mykyntus_ro'@'10.10.10.25';
   GRANT SELECT ON glpi.glpi_tickets_users  TO 'mykyntus_ro'@'10.10.10.25';
   GRANT SELECT ON glpi.glpi_itilcategories TO 'mykyntus_ro'@'10.10.10.25';
   GRANT SELECT ON glpi.glpi_locations      TO 'mykyntus_ro'@'10.10.10.25';
   GRANT SELECT ON glpi.glpi_groups         TO 'mykyntus_ro'@'10.10.10.25';
   GRANT SELECT ON glpi.glpi_groups_users   TO 'mykyntus_ro'@'10.10.10.25';
   GRANT SELECT ON glpi.glpi_users          TO 'mykyntus_ro'@'10.10.10.25';
   GRANT SELECT ON glpi.glpi_logs           TO 'mykyntus_ro'@'10.10.10.25';
   SHOW GRANTS FOR 'mykyntus_ro'@'10.10.10.25';
   ```

   Si les conteneurs sortent avec une autre adresse que 10.10.10.25, remplacer l'hôte par cette adresse. `SHOW GRANTS` doit lister **uniquement** des `SELECT`.

2. **Ajouter la connexion dans le fichier `.env` du serveur MyKyntus**, jamais dans le code ni dans le frontend :

   ```
   KYNTUS_CONN_GLPI=Server=10.10.10.55;Port=3306;Database=glpi;User ID=mykyntus_ro;Password=<mot de passe>;SslMode=Preferred
   # Facultatif :
   KYNTUS_GLPI_URL_WEB=http://10.10.10.55/glpi
   KYNTUS_GLPI_GROUPE_SUPPORT=Groupe IT
   KYNTUS_GLPI_ACTUALISATION_MINUTES=5
   ```

3. **Vérifier le fuseau des dates GLPI.** Dans GLPI : *Configuration › Générale*. Ou en SQL (lecture) :

   ```sql
   SELECT name, value FROM glpi.glpi_configs WHERE name IN ('timezone', 'use_timezones');
   ```

   Si les fuseaux horaires sont activés, GLPI enregistre en UTC : mettre `KYNTUS_GLPI_DATES_UTC=true`. Sinon, ne rien changer.

## Déploiement

Ordre : test d'abord, puis production. Services reconstruits :

- `glpi-backend` (nouveau) ;
- `api-gateway` (routes) ;
- `employee-directory-backend` (rubrique de droits) ;
- `planning-frontend` (écran, menu).

L'installateur `installer_v93_complet.sh` applique le correctif, vérifie que GLPI n'est jamais en écriture dans le code livré, reconstruit ces services et contrôle `/health`.

## Vérifications faites

- Règles de calcul : tests unitaires `GlpiService/Glpi.Tests`, couvrant les étages, les statuts, la médiane, le technicien et les bornes de période. À lancer avec `dotnet test` (pas de SDK .NET dans l'environnement de préparation).
- Frontend : tests du module (`glpi-dashboard.util.spec.ts`, 12 réussis) ; vérification stricte des types.
- Aperçus clair, sombre et mobile. **Les aperçus utilisent des données d'exemple** : l'écran réel n'affiche que les chiffres lus dans GLPI.

## Compléments du 02/12/2026

- **v93b** :
  - Les routes `/api/glpi` sont ajoutées au fichier de routes que la passerelle lit réellement : `init/ocelot.gateway.json`, monté par docker-compose. C'est ce qui corrige l'erreur 404.
  - Le menu affiche « Dashboard GLPI » comme une **entrée directe**, dans la rubrique Pilotage : un clic ouvre la page.
- **v93c — tableau à chaud et filtre jour** :
  - GLPI est relu **toutes les 60 secondes** (réglage `Glpi__ActualisationSecondes`, de 15 à 3600). C'est toujours une seule lecture pour tous les utilisateurs, et toujours en lecture seule.
  - L'écran se met à jour **tout seul**, sans voile de chargement, tant que l'onglet est visible. Il est marqué « En direct ».
  - Le bouton **Actualiser** relit GLPI immédiatement, au plus une fois toutes les 10 secondes.
  - Nouveaux boutons de période **« Aujourd'hui »** et **« Hier »**. Pour une seule journée, la courbe d'évolution est **heure par heure**.
  - Les indicateurs « à l'instant » (non résolus, en cours, en attente) suivent donc GLPI à la minute près.

## v93d — Alertes mail sur les nouveaux tickets (02/12/2026)

**Déclenchement.** Un mail est envoyé pour chaque **nouveau** ticket GLPI qui remplit l'une des deux conditions :
- l'auteur ou un demandeur a le profil GLPI **« RH »** (nom réglable : `KYNTUS_GLPI_PROFIL_RH`) ;
- le titre ou la description contient un **mot-clé**. Par défaut : entrée collaborateur, arrivée, nouveau collaborateur, sortie, départ, formation.

Les mots-clés sont cherchés en mots entiers, sans tenir compte des accents ni des majuscules ; le pluriel est accepté.

**Délai.** Le contrôle se fait à chaque relecture de GLPI (toutes les 60 s). Le mail part donc moins d'une minute après la création du ticket.

**Contenu du mail :**
- numéro et titre du ticket ;
- date de création ;
- demandeur et catégorie ;
- motif détecté ;
- extrait de la description ;
- bouton « Ouvrir le ticket dans GLPI ».

**Un seul mail par ticket.**
- Le service retient le dernier numéro de ticket examiné.
- Au premier démarrage, il part du numéro le plus récent : aucun mail n'est envoyé pour les tickets existants.
- Un ticket créé depuis plus de 24 h ne déclenche jamais de mail, par exemple après un arrêt du service.
- Si l'envoi échoue, il est retenté au tour suivant, jusqu'à 10 fois.

**Réglage depuis l'écran.** Le bouton « Alertes mail » du Dashboard GLPI permet de :
- activer ou désactiver les alertes ;
- choisir les destinataires (10 au plus) et les mots-clés ;
- envoyer un mail de test ;
- voir les 20 derniers envois.

Il faut le droit **« Dashboard GLPI › Configurer »**, nouveau et accordé à l'Admin par défaut. Le droit « Voir » permet seulement de consulter.

**Stockage.** Les réglages sont gardés dans le volume `glpi_alertes_data`, fichier `/data/alertes-glpi.json`. Ils ne sont jamais écrits dans GLPI ni dans une base My Kyntus.

**Envoi.** Le service a son propre serveur d'envoi, réglé par les variables `KYNTUS_GLPI_SMTP_*` (Microsoft 365 : smtp.office365.com, port 587, TLS). Les réglages `KYNTUS_SMTP_*` du planning ne sont pas utilisés, pour ne pas activer par ricochet les mails du planning.

**Lectures GLPI ajoutées.** Toujours en session READ ONLY, en SELECT seulement, et uniquement pour les nouveaux tickets :
- `glpi_tickets.content` et `users_id_recipient` ;
- les demandeurs (`glpi_tickets_users`, type 1) ;
- leurs noms (`glpi_users`) ;
- leur profil (`glpi_profiles_users`, `glpi_profiles`).

**Sans incidence sur le tableau.** Une erreur d'alerte (structure GLPI inattendue, serveur de mails injoignable) est affichée dans le panneau « Alertes mail ». Le tableau continue de fonctionner.
