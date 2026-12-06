# v123 — Réseau, sauvegardes, cache et stockage

Suite de l'audit du 06/12/2026 : trous C7, C9, H1, H9, H14 et M11 (cache). Aucune donnée métier n'est
modifiée ; les écrans ne changent pas.

## Réseau (C7)

Seuls trois ports restent ouverts au réseau : **8200** (application), **8201** (connexion) et **8500**
(passerelle, utilisée par les intégrations). Les autres (PostgreSQL 8433, Redis 6379, RabbitMQ 8672/18672,
pgAdmin 8505, backends 8520 à 8570) ne répondent plus que sur le serveur lui-même (`127.0.0.1`).

- pgAdmin depuis un poste : `ssh -L 8505:127.0.0.1:8505 o@10.10.10.25`, puis http://localhost:8505.
- Rouvrir au réseau (déconseillé) : `KYNTUS_BIND_INTERNE=0.0.0.0` dans `.env`, puis `docker compose up -d`.

## Sauvegardes (C9)

| Quand | Quoi | Script |
| --- | --- | --- |
| Chaque nuit à 2 h 15 | Toutes les bases PostgreSQL, MongoDB Qualité, fichiers envoyés (Planning, Formation, Parrainage, Documentation, Qualité, GLPI), `.env` ; 14 jours gardés | `scripts/exploitation/sauvegarde_nuit.sh` |
| Après la sauvegarde | Nettoyage du stockage Docker, alerte disque à 85 % | `scripts/exploitation/nettoyage_stockage.sh` |
| Le 1er du mois à 3 h 40 | Restauration de la dernière sauvegarde dans un PostgreSQL temporaire, comparaison base par base | `scripts/exploitation/test_restauration.sh` |

Dossier : `~/sauvegardes_kyntus/AAAA-MM-JJ_HHMM` (lisible par vous seul). État : `derniere_sauvegarde.txt`,
`dernier_test_restauration.txt`, journal : `journal.log`.

**Copie hors du serveur** : renseigner `KYNTUS_SAUVEGARDE_COPIE` dans `.env` (ex. `o@10.10.10.30:/sauvegardes/kyntus`
avec une clé SSH, ou un dossier monté). Sans elle, une panne du disque emporte aussi les sauvegardes.

Restaurer PostgreSQL : `gunzip -c postgres_toutes_bases.sql.gz | docker exec -i kyntus_db psql -U postgres`
(sur une base vide). MongoDB : `docker exec -i kyntus_kcq_mongo mongorestore --archive --gzip --drop < qualite_mongo.archive.gz`.

## Cache (M11)

- **Redis** : mot de passe (`KYNTUS_REDIS_PASSWORD`, généré dans `.env` par l'installateur), 256 Mo, éviction des
  clés les moins utilisées, plus d'écriture disque (c'est un cache : un redémarrage le vide sans perte).
- **Bibliothèque Kyntus.Caching** (tous les backends) :
  - Redis indisponible → cache partagé mis en pause 30 s au lieu d'attendre un délai à chaque requête ;
  - une seule lecture en base quand plusieurs requêtes demandent la même donnée absente du cache ;
  - délais Redis courts (2 s connexion, 1 s opération), jamais d'arrêt au démarrage si Redis manque ;
  - la liste des clés mémoire se vide à l'expiration (elle grossissait sans fin).
- **Navigateur** (planning-frontend) : fichiers à empreinte (`main-AB12CD34.js`…) gardés 1 an ; `index.html`
  toujours revalidé → après une mise à jour, plus besoin de Ctrl+F5.

## Stockage (H9, H14)

- Modèles de documents (`documentation_templates`) et fichiers Qualité (`kcq_uploads`) sur des volumes : ils
  survivent aux reconstructions. Les fichiers déjà présents sont recopiés par l'installateur.
- Journaux Docker : 5 fichiers de 20 Mo par service au plus.
- Plafond mémoire par service (2 Go Planning, 1 Go pour les autres backends, 128 à 768 Mo pour le reste) :
  un service qui s'emballe ne fait plus tomber le serveur. Réglable par `KYNTUS_MEM_<SERVICE>` dans `.env`.
- Nettoyage nocturne : images sans nom, cache de construction de plus de 7 jours, images de retour arrière
  au-delà des 3 plus récentes par service. Les volumes ne sont jamais touchés.

## Limite d'essais de connexion (H1)

La limite (30 essais par minute) est comptée par poste : l'adresse du poste est transmise par nginx et
auth-frontend (`X-Forwarded-For`) et lue par Auth derrière le réseau Docker privé.
