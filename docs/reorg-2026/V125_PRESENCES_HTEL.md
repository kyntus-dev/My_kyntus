# v125 — Historique du calendrier de présence HTEL dans les tableaux MyKyntus

Source : `https://htel-groupe.fr/v2_api_commentaires.php?annee=AAAA` (une ligne par agent et par journée marquée :
absence, absence partielle, commentaires, élément de paie, autorisations, signalements, autres marques).

## Où va chaque information
| HTEL | MyKyntus |
|---|---|
| `absence.code` connu (P, ABS, ABS N, AM, AR, AT, CP, CSS, DF, ENF, F, MAT, PAT, REC) | Motif de la journée (tableau des présences) |
| `absence.code` inconnu | Non repris (jamais deviné) ; écrit dans le commentaire, listé dans le rapport |
| `autres: formation` sans absence | FOR (Formation) |
| `absence_partielle` | Case « Abs. partielle » |
| `autorisations: retard_autorise / retard_pause_autorise` | Cases Retard / Pause autorisés ; motif = texte après « autorisé : » |
| `commentaire`, `commentaire_production`, `commentaire_indicateur` | Commentaire de la journée (« Production : … », « Indicateur : … ») |
| `signalements` | Manquement « Avertissement (HTEL) » (texte : commentaire de production) |
| `element_paie` | Élément variable de paie « … (HTEL) », montant fourni |
| `saisi_par`, `saisi_le` | Auteur « HTEL · ideal · 01/10/2026 15:33 » |

## Garde-fous
- Journées passées seulement (jusqu'à hier) ; agent relié par sa **liaison HTEL** (un seul compte), jamais par le nom.
- Une **saisie MyKyntus n'est jamais modifiée** ; une **période de paie validée n'est jamais touchée**.
- Hors contrat (avant l'entrée, après la sortie) : ni motif ni autorisation (même règle qu'une saisie), commentaire gardé.
- Relançable (les lignes reprises suivent HTEL), annulable par année. Aucun événement, aucune notification.
- Aucune table créée : lignes reconnues par leur auteur « HTEL… » ; modifiées dans MyKyntus, elles deviennent des saisies MyKyntus.

## Écran
Présences et absences › bloc « Historique HTEL (calendrier de présence) » (Admin, RH, portée « Toute l'entreprise »
avec Modifier) : Aperçu (exemples avant / après), Reprendre, Annuler.
