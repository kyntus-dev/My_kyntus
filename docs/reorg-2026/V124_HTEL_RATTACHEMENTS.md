# v124 — Congés HTEL rattachés au mauvais agent : replacés chez l'agent de la liaison HTEL

## Constat (diagnostic prod du 07/12/2026)
- HAJJI Imane (liaison HTEL 5318) portait 5 congés (26 j) de la fiche HTEL 2408 « KHALDI Imane » ;
  KHALDI Imane portait 2 congés (9 j) de la fiche 5318 « HAJJI Imane » : liaisons corrigées après la reprise.
- La reprise ne revenait jamais sur un rattachement : une liaison corrigée ensuite laissait les congés chez
  l'ancien agent (solde faux des deux côtés, absences au mauvais planning).
- Les 8 autres écarts de nom (DARFAF Smahane / ISMAHANE, EL HOR / EL HORR…) sont des graphies d'une même
  personne : rien à déplacer.

## Correctif
- À chaque synchronisation (automatique ou « Synchroniser maintenant », aperçu compris) : une période HTEL
  portée par un autre agent que celui que la liaison HTEL désigne (un seul agent) est retirée de cet agent
  (jours rendus, absence retirée du planning, de la présence et de la paie) puis reprise chez le bon agent
  dans la même synchronisation. Jamais sur un simple nom ; une fiche liée à plusieurs agents ne bouge pas.
- Fenêtre : congés terminés depuis le 1er janvier de l'an dernier (ceux que la synchronisation reprend) ;
  les plus anciens sont seulement signalés.
- Rapport : « À replacer / Replacés chez l'agent de la liaison HTEL ».
