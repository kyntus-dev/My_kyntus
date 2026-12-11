# v148 — Tableau des présences : vue commune stricte par rôle

Règle (vue « Tableau des présences » d'un RP / chef de projet ou d'un superviseur) :

| Lecteur      | Pilotes                | Hors pilotes                                              |
|--------------|------------------------|-----------------------------------------------------------|
| Superviseur  | toute l'entreprise     | seulement les **référents techniques** de son périmètre   |
| RP           | toute l'entreprise     | seulement les **superviseurs et référents** de son périmètre |
| Admin, RH    | tout (inchangé)        | tout (inchangé)                                           |

Changements par rapport à la v146 :

- Règle par rôle et non plus par rang : un superviseur ne voit plus qualiticiens, formateurs ni équipe
  formation ; un RP non plus.
- Un RP ou un superviseur doté d'une « portée globale » (Accès par rôle) suit la même règle : son
  périmètre propre est recalculé pour ce tableau (avant : il voyait tout l'encadrement de l'entreprise).
- Encadrement du périmètre = placé dans ses services **ou désigné sur la fiche de ses agents**. Un
  superviseur voit ainsi ses référents même s'ils n'ont pas de cellule, et un RP voit ses superviseurs et
  référents même si la rubrique « Présences des superviseurs et référents › Consulter » lui a été retirée
  (en consultation : la saisie reste régie par cette rubrique et par le serveur).
- Saisie : inchangée (seulement son périmètre ; SaisirAsync contrôle côté serveur).
- Export paie, retards, autres écrans : inchangés. Référents techniques et autres rôles : inchangés.

Fichiers : `VueCommunePresences.cs`, `PresenceService.cs` (GetGrilleAsync, ConsulteTout), tests
`VueCommunePresencesV148Tests.cs`, `VisibiliteRangV146Tests.cs` (ligne qualiticien).
