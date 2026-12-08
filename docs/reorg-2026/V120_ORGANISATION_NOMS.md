# v120 — Planning reprend les noms exacts d'Organisation RH

## Constat (diagnostic prod du 07/12/2026)
- Les 60 services d'Organisation RH existent bien dans Planning (aucun manquant, aucun en trop), mais 21 y
  portent un autre nom : ex. service 72 affiché « Pôle BTB › BTB › BTB » alors qu'il s'appelle
  « Bytel TISSEO › Pôle BTB › BtB › Support technicien » ; pôle affiché « Pôle pole-0c69151ee5a6 »
  (créé sans nom) au lieu de « Pôle technique ».
- La synchronisation « Organisation RH → Planning » réalignait identifiants et rattachements, jamais les noms :
  un renommage manqué restait affiché indéfiniment (Réaffectations, filtres, plannings).

## Correctif
- `PlanningOrgMirrorService.SyncFromPrimeTreeAsync(…, alignerNoms: true)` depuis Organisation RH : noms des
  pôles, cellules et services alignés (100 caractères au plus). La reprise Prime ne touche pas aux noms.
- Installateur : alignement immédiat listé puis appliqué après « OUI », anciens noms sauvegardés (SQL),
  restaurables. Identifiants, affectations et plannings inchangés.

## Automatique à chaque enregistrement (plus de synchronisation manuelle)
- Cause des renommages manqués : le message « nœud renommé » d'Organisation RH partait **sans son parent** ;
  Planning ignorait alors tout renommage de cellule ou de service (seuls les pôles suivaient).
- Organisation RH envoie désormais le parent avec chaque renommage (`RenameOrgNodeAsync`) ; Planning applique
  aussi un renommage sans parent (anciens messages) sans toucher au rattachement. Congés (qui effaçait le parent
  de ses nœuds à chaque renommage) et Prime en profitent aussi.
