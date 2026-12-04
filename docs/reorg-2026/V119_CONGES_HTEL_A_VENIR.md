# V119 — Congés HTEL à venir dans le planning et le tableau de présence

## Besoin

Un agent a un congé accordé depuis longtemps dans HTEL (calendrier de présence) pour la semaine prochaine,
mais il ne l'a jamais demandé dans MyKyntus. Ce congé doit apparaître dans le planning et le tableau de
présence.

## Source

`https://htel-groupe.fr/v2_api_conges.php?annee=AAAA` (déjà lue par la reprise de l'historique, v95) :
périodes « Congés payés » du calendrier de présence, avec un état `pris` ou `planifie` et `jours_total`
(jours de toute la période). L'API ne donne pas de statut « validé » : un jour déclaré dans HTEL est
considéré comme accordé. Elle ne donne que les congés payés (arrêts maladie et absences : autre source).

## Fonctionnement

Congés › Historique (Admin, RH) › **Congés HTEL à venir** :

- **Aperçu** : ne modifie rien ; liste ce qui serait ajouté ou retiré.
- **Synchroniser maintenant** : pour chaque agent rattaché (liaison HTEL ou nom), chaque période HTEL dont
  la fin n'est pas passée et qui n'est pas déjà dans MyKyntus devient un congé validé :
  - solde déduit (comme un congé validé), motif « Congé HTEL (calendrier de présence) » ;
  - absence envoyée au Planning : **tableau de présence** (congé), **plannings déjà générés** — seules les
    journées concernées passent en congé (comme un motif saisi dans Présence) : ni régénération, ni
    dépublication, le trou reste visible pour être couvert ; **semaines à générer** : l'agent n'est pas planifié ;
  - **personne n'est notifié** (le congé est déjà accordé dans HTEL).
- Une période **retirée de HTEL** (ou dont les dates ont changé) est retirée de MyKyntus : jours rendus,
  journées rendues au planning (sauf si un autre congé ou un motif de présence les couvre).
- **Synchroniser automatiquement** (case à cocher) : toutes les 4 heures. Désactivée tant que les RH ne l'ont
  pas cochée.

## Garde-fous

- Une demande MyKyntus (en attente ou validée) sur ces dates **fait foi** : la période HTEL est ignorée.
- Jamais de doublon : une période déjà reprise (historique ou synchronisation) n'est pas reprise une
  seconde fois (index unique HtelId + dates).
- Ne sont retirés que les congés posés par la synchronisation, pas encore terminés, dont la fiche HTEL a bien
  été lue dans la réponse ; jamais l'historique repris à la main. HTEL injoignable : rien n'est modifié.
- L'année suivante est lue à partir d'octobre ; si sa lecture échoue, ses congés ne sont pas retirés.
- « Annuler toute la reprise HTEL » et « Envoyer au tableau de paie » ne concernent que l'historique.
- Flux ordinaire inchangé : un congé validé dans MyKyntus régénère le planning et prévient l'agent comme avant.

## Technique

- `conges_htel_importes` : colonne `Synchro` (boolean, false par défaut) ajoutée au démarrage.
- `conges_parametres` : `htel_avenir_auto` (0/1), `htel_avenir_derniere` (bilan).
- Messages : `CongeValideMessage.SynchroHtel`, `CongeRefuseMessage.SynchroHtel` (false par défaut).
- Planning : `CongesHtelPlanning` (marquage des journées, sans régénération) ; e-mails et notifications ignorés.
- Tâche de fond (Conge.API) `SynchroCongesHtelHostedService` : annuaire lu sans utilisateur connecté par
  `GET /api/directory/htel/correspondance-conges/interne`, en-tête `X-Conges-Htel-Key` =
  `CongesHtel:CleInterne` (variable `KYNTUS_INTERNAL_SERVICE_API_KEY` déjà présente dans `.env`) ; clé absente
  = point d'accès fermé et synchronisation automatique impossible (le bouton reste disponible).
- Réglages facultatifs : `Htel__SynchroAVenir__Actif=false` (coupe la tâche), `…__IntervalleHeures` (4),
  `…__DelaiDemarrageMinutes` (5).
- API (Admin, RH) : `GET /api/conges/import-htel/a-venir/apercu`, `POST /api/conges/import-htel/a-venir`,
  `GET …/a-venir/etat`, `PUT …/a-venir/auto?actif=true|false`.
- Tests : `SynchroHtelAVenirV119Tests` (10), `CongesHtelPlanningV119Tests` (4), `synchro-htel-a-venir.util.spec.ts` (3).
