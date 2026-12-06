# v122 — Contrôle des rôles sur les actions sensibles

Suite de l'audit complet du 06/12/2026 (trous C1 à C6, H13). Jusqu'ici, tout compte connecté pouvait
appeler directement certaines actions réservées, même si l'écran ne les montrait pas. La v122 ferme ces
accès côté serveur. Rien ne change pour les personnes qui utilisent les écrans prévus pour leur rôle.

## Ce qui est réservé désormais

| Service | Action | Rôles autorisés | Règle reprise de |
| --- | --- | --- | --- |
| Prime | Organisation : création de structures, nominations et retraits (21 actions d'écriture de `api/prime/org`) | Admin, RH | Écran Organisation RH (Admin, RH) |
| Prime | Paramètres des primes (`api/prime/config`), circuit de validation (`api/prime/admin/workflow`, `api/prime/admin/global-pool-workflow`) | Admin | Menus « Paramètres du module » et « Circuit de validation » (Admin) |
| Prime | Validations, rejets, paiements, ajustements (pool global, fiches de service) | Le compte connecté | — voir ci-dessous |
| Formation | Créer, modifier, supprimer une formation (`api/formations`) | Admin, RH, Formateur, Équipe formation | Choix validé le 06/12 |
| Formation | Valider une formation | Admin, RH | — |
| Parrainage | Règles, configuration, changement de statut d'un parrainage | RH, Admin | Circuit RH existant (`ParrainageRoleGuard`) |
| Documentation | Créer, modifier, changer le statut, importer, générer (IA ou règles), versionner un modèle | RH, Admin | Suppression d'un modèle (déjà RH, Admin) |
| Planning | `PUT api/Users/{id}/new-employee`, `GET api/Users/managers-by-subservice/{id}` | Admin, RH, Manager | — (aucun écran actuel ne les appelle) |

Les lectures (listes, détails) ne changent pas.

## Acteur des validations Prime

Plusieurs actions de validation recevaient l'identité de l'acteur dans la requête (`UserId`, `Role`) et s'y
fiaient : un compte pouvait y écrire l'identifiant d'un RH et valider à sa place. Le filtre
`ActeurPrimeFilter` ramène ces deux champs au compte connecté :

- identifiant d'une autre personne → remplacé par celui du compte connecté (une autre fiche Prime de la
  même personne, même e-mail, est gardée) ;
- rôle différent de celui du compte (alias Coach/Référent technique, RP/Chef de projet, Comptable/Comptabilité
  acceptés) → remplacé par le rôle du compte ;
- compte non reconnu dans Prime → 403 ;
- l'Admin n'est pas concerné, comme avant.

L'écran envoie déjà l'identifiant et le rôle du compte connecté : rien ne change pour un usage normal.

## Aperçus de documents

Les aperçus HTML (modèles HTML, documents Word convertis) étaient insérés sans nettoyage. Ils passent
désormais par `sanitizeDocumentPreviewHtml` : scripts, cadres, formulaires, attributs `on…` et liens
`javascript:` sont retirés ; tableaux, styles et images intégrées sont gardés.

## Refus

Un appel refusé reçoit `403` avec `code = "ROLE_REQUIS"` (ou `ACTEUR_INCONNU` dans Prime).

## Tests

- `Prime.Tests/SecuriteV122GoldenTests.cs` : 21 + 11 actions protégées, comparaison des rôles, décisions du filtre d'acteur.
- `Formation.CharacterizationTests/SecuriteV122GoldenTests.cs`, `Parrainage.Tests/SecuriteV122GoldenTests.cs`,
  `Planning.CharacterizationTests/SecuriteV122Tests.cs`.
- `document-preview-html.util.spec.ts` : nettoyage des aperçus.

## Retour arrière

`patch -p1 -R` du correctif, puis réétiquetage des images sauvegardées (commandes affichées par l'installateur).
Aucune donnée n'est modifiée par cette version.
