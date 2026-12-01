# V96 — L'historique HTEL repris compte dans le tableau de paie

## Le besoin

La v95 reprend l'historique des congés HTEL dans le module Congés : soldes déduits, congés visibles dans
« Mes congés » et dans l'historique. Mais le **tableau de paie** ne les voyait pas. Il lit les absences du
Planning, et la v95 n'en posait aucune, volontairement (« les plannings et les présences ne sont pas
modifiés », décision du 30/11/2026). Les périodes passées apparaissaient donc en paie comme travaillées.

La v96 pose ces absences, pour que la paie des périodes passées tienne compte des congés repris.

## Ce que HTEL fournit, et ce qu'il ne fournit pas

Relevé du 30/11/2026 sur `v2_api_conges.php` (363 fiches, 660 périodes) : chaque période n'a que
`du`, `au`, `jours`, `jours_total` et `statut`. Le `statut` n'est **pas une nature** mais un état dans le
temps : `pris` (598), `a_venir` (49), `en_cours` (13).

**HTEL ne distingue donc ni arrêt maladie, ni accident de travail, ni absence.** C'est un calendrier de
congés. Tout ce qui en vient est posé en **congé payé (code `CP`)**, seule nature que la source permet
d'affirmer. Les arrêts maladie et les absences viendront d'une autre source, à fournir ; le câblage est
déjà prêt pour elle (voir « Extension »).

## Ce qui est ajouté

**Dans l'encadré « Reprise de l'historique HTEL »** (Congés › Historique des congés, Admin et RH), un
bouton **« Envoyer au tableau de paie »**. Il pose une absence par congé repris. Il est relançable : rien
n'est jamais posé deux fois. Il sert aussi de rattrapage pour les congés repris avant la v96.

À partir de la v96, un nouvel import pose les absences tout seul ; le bouton ne sert plus qu'au rattrapage
et aux reprises d'envoi.

**Règles appliquées à chaque absence posée**

- **Nature.** Congé payé, code `CP` dans le tableau de paie (voir ci-dessus).
- **Aucun planning n'est régénéré.** C'est le point critique : il s'agit de semaines déjà publiées. Le flux
  normal d'un congé validé régénère les plannings concernés (`SyncAfterAbsenceChangeAsync`) ; pour un
  historique, Planning enregistre l'absence et s'arrête là.
- **Personne n'est prévenu.** Ni notification dans l'application, ni e-mail — il s'agit de congés pris il y
  a des mois. Sans cela, la reprise aurait envoyé des centaines de messages.
- **Aucun doublon.** L'absence porte l'identifiant de la demande de congé (`SourceDemandeId`) : relancer
  l'envoi met à jour l'absence existante au lieu d'en créer une seconde.
- **Réversible.** « Annuler toute la reprise HTEL » retire aussi les absences du tableau de paie,
  silencieusement.
- **Un échec d'envoi ne remet rien en cause.** Si la file de messages est indisponible, l'import reste
  valide et le bouton rejoue les envois manquants.

## Ce qui ne change pas

- **Aucune table, aucune migration.** Le message existant entre les deux modules reçoit un drapeau ; rien
  d'autre.
- **Les congés ordinaires se comportent exactement comme avant** : planning régénéré, agent prévenu. Le
  drapeau vaut faux par défaut et n'est posé que par la reprise d'historique.
- **Les droits ne changent pas.** La règle `/api/conges/import-htel` est un préfixe : elle couvre déjà le
  nouveau point d'entrée, réservé à l'Admin et aux RH.
- **Les plannings publiés ne sont pas touchés.** À noter cependant : la génération de planning et l'export
  lisent les absences. Si quelqu'un **régénère** une semaine passée après la v96, l'absence HTEL sera prise
  en compte — ce qui est le comportement correct, l'agent était bien absent.

## Extension : la seconde source (arrêts maladie, absences)

Rien à changer dans Planning quand elle arrivera. Le message porte déjà un champ `TypeConge` et le
consommateur sait le traduire : « Maladie » → `AM`, maternité → `MAT`, paternité → `PAT`, décès → `DF`,
et le reste en `CP`. Les codes `AT`, `ABS`, `ABS N`, `CSS`, `ENF`, `REC` existent aussi côté paie. Il
suffira de lire la nouvelle source et de publier le bon type.

## Technique

- **Contrat** (`Messaging.Contracts/CongeMessages.cs`) : `HistoriqueImporte` sur `CongeValideMessage` et
  `CongeRefuseMessage`.
- **Planning** : `CongeValideConsumer` enregistre l'absence puis s'arrête avant la régénération ;
  `CongeNotificationEmailConsumer` ne notifie pas.
- **Congés** : `ICongeEventPublisher.PublishCongeHistoriqueAsync` et `PublishCongeHistoriqueRetireAsync`
  (méthodes par défaut, donc aucune implémentation existante n'est à modifier) ;
  `ImportCongesHtelService.EnvoyerAuTableauDePaieAsync` ; publication à la fin de l'import et de l'annulation.
- **API** : `POST /api/conges/import-htel/paie`.
- **Écran** : `features/conge/components/import-htel`.

## Vérifications

- `Planning.UnitTests/PaieHistoriqueHtelV96Tests.cs` : 8 cas. Un congé ordinaire n'est jamais marqué
  historique (garantie de non-régression), le marquage ne change aucun autre champ, et chaque nature donne
  le bon code paie, y compris celles de la future seconde source.
- Construction de l'interface Angular en configuration production : réussie.
- Les paquets NuGet n'étant pas accessibles depuis l'environnement de développement, la construction du
  serveur est faite par l'installateur, avant tout remplacement de service.
