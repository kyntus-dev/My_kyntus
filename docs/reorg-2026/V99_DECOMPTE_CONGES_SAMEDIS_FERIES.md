# V99 — Décompte des jours de congé : dimanches, samedis non travaillés et jours fériés exclus

## Le besoin

Les jours d'un congé annuel se décomptent ainsi, pour chaque agent :

- le **dimanche** n'est jamais décompté ;
- le **samedi** n'est décompté que si l'agent le **travaille** ; un samedi « off » est exclu ;
- un **jour férié** (calendrier français) n'est jamais décompté.

Exemple demandé : du lundi au lundi suivant, samedi off → 6 jours ; samedi travaillé → 7 jours.

## Ce qui était fait avant

Le module Congés excluait **tous** les samedis et dimanches, et **comptait** les jours fériés (un
commentaire dans le code disait le contraire). Il ignorait tout des samedis de chaque agent : ces données
vivent dans le Planning.

## La règle appliquée

| Jour | Décompté |
|---|---|
| Lundi → vendredi | 1 |
| Samedi travaillé, journée complète (mode « un samedi sur deux », samedi de son groupe) | 1 |
| Samedi travaillé, demi-journée (mode « tous les samedis, 4 h », niveau 1 par défaut) | 0,5 |
| Samedi non travaillé | 0 |
| Dimanche | 0 |
| Jour férié français, quel que soit le jour | 0 |

**Quels samedis un agent travaille.** Exactement les règles de la génération du planning, lues dans le
Planning au moment du calcul :

- mode du samedi choisi par le superviseur, sinon défaut selon le niveau (niveau 1 → tous les samedis en
  demi-journée ; sinon un samedi sur deux) ;
- pour « un samedi sur deux » : son groupe G1 / G2 et l'alternance continue (v92, sans double samedi au
  passage d'année) ;
- **poste hors production** (superviseur, référent technique, RP, RH, IT…) ou agent sans service :
  aucun samedi — comme avant pour eux ;
- groupe non attribué : aucun samedi, comme avant.

La règle du mode du samedi est désormais **une seule fonction** (`CalendrierSamediAgent.ModeEffectif`),
partagée par la génération, les demandes de renfort et le décompte : elles ne peuvent plus diverger.

**Jours fériés.** Les onze jours fériés français, ceux qu'utilisent déjà les plannings et le pointage :
1er janvier, lundi de Pâques, 1er et 8 mai, Ascension, lundi de Pentecôte, 14 juillet, 15 août,
1er et 11 novembre, 25 décembre.

## Effet sur les soldes — à savoir

- **Un samedi travaillé compte désormais** : pour un agent qui travaille le samedi de son congé, le congé
  consomme un jour (ou un demi-jour) de plus qu'avant.
- **Un jour férié ne compte plus** : un congé qui contient un férié consomme un jour de moins.
- **Les congés déjà demandés ou validés ne sont pas recalculés** : leur nombre de jours reste celui de leur
  dépôt. La règle s'applique aux nouvelles demandes et aux modifications de dates.
- **Les congés repris de HTEL** (v95) gardent le nombre de jours donné par HTEL.

## Ce qui est ajouté à l'écran

- **Demande de congé** : sous la période choisie, le décompte exact du serveur, avec le détail de ce qui
  est exclu et la règle du samedi de l'agent. Par exemple :
  « 6 jour(s) décompté(s) — 1 dimanche, 1 samedi non travaillé exclus · samedis : un samedi sur deux,
  groupe G2 ».
- **Modification d'un congé** (historique) : le nombre affiché est maintenant celui du serveur. L'écran
  calculait jusque-là « lundi → vendredi » de son côté en annonçant le chiffre du serveur ; après cette
  version, il aurait affiché un chiffre faux.

## Sûreté

- **Le Planning injoignable ne bloque jamais un congé.** Si le calendrier des samedis ne peut pas être lu
  (Planning arrêté, refus, réponse illisible), aucun samedi n'est décompté — la règle d'avant — et l'aperçu
  l'indique : « planning indisponible : samedis non vérifiés ».
- **Droits.** Le Planning ne donne les samedis d'un agent qu'à cet agent lui-même (même identifiant ou même
  e-mail, comme le module Congés) ou à un profil au-delà du pilote (encadrement, RH, Admin). La route est
  ouverte dans la carte des droits, sinon la règle large `/api/planning` aurait refusé les pilotes et leur
  décompte serait retombé en silence sur l'ancien calcul.
- **Aucune table, aucune migration, aucune donnée existante modifiée.**

## Tests existants adaptés

Trois tests de modification (`ModifierCongeTests`) partaient du premier lundi de novembre de l'année
suivante. Leurs périodes traversaient chaque année le 11 novembre — et en 2027 commençaient le jour de la
Toussaint. Ils attendaient donc des durées « fériés compris ». Avec la v99 ils échouaient (« attendu 10,
obtenu 8 » : Toussaint et Armistice exclus), ce qui est exactement le changement demandé. Leur point de
départ est déplacé au premier lundi à partir du 15 novembre : du 15 novembre au 24 décembre il n'y a aucun
férié, quelle que soit l'année, et les tests vérifient à nouveau ce qu'ils doivent vérifier — le mécanisme
de modification.

La création d'un congé n'ajoute **pas** de refus pour une période sans jour décompté : ce n'était pas
demandé, et un test de quotas (9–11 novembre) n'aurait plus aucun jour décompté en 2030. Seule la
modification refuse une période vide, comme avant.

## Technique

- **Congés** — domaine : `JoursFeriesFrance`, `CalendrierSamedis`, `DecompteConge`,
  `PolitiqueConge.DecompterJours` ; `DemandeConge.CreerCongeAnnuel` et `Modifier` reçoivent le calendrier.
  Application : `ICalendrierSamedisProvider`, `DecompteCongeService`. Infrastructure :
  `PlanningCalendrierSamedisProvider` (jeton de l'utilisateur transmis, délai 5 s). API :
  `GET /api/conges/employe/{id}/decompte?du=&au=` (mêmes droits que le solde).
- **Planning** : `CalendrierSamediAgent` ; `GET /api/planning/samedis-travailles?employeId=&du=&au=`.
- **Droits** : `Kyntus.Iam/AdminFeatureRouteMap.cs`, une règle.
- **Réglage facultatif** : `Planning__BaseUrl` pour conge-backend (défaut `http://planning-backend:8080/`).
- **Écran** : `DecompteCongeDto`, `CongeService.getDecompte`, `resumeDecompte` ; formulaire de demande et
  dialogue de modification.

## Vérifications

- Congés, tests unitaires : **74 réussis, 0 échec** (61 avant la v99, + 13 nouveaux). Domaine et couche
  application réellement compilés et exécutés.
- Planning : 11 cas pour `CalendrierSamediAgent`, dont le passage d'année.
- Fournisseur HTTP : réponse lue, URL exacte, et trois cas d'échec (refus, Planning injoignable, réponse
  illisible) sans exception ni blocage.
- Écran : **601 tests réussis** (595 avant, + 6), aucun échec ajouté ; construction de production réussie.
- Le contrôleur Planning et la configuration de conge-backend dépendent de paquets non disponibles dans
  l'environnement de développement : syntaxe vérifiée, noms vérifiés un par un, construction complète par
  l'installateur avant tout remplacement.
