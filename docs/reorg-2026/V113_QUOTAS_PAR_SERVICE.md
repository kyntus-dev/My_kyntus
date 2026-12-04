# v113 — Quotas de congés : chaque service indépendant

**Avant**
- L'écran « Quotas congés » ne proposait que les services où au moins un agent était rattaché.
- Dès qu'une cellule avait un quota, il s'appliquait à tous ses agents et le quota d'un service était ignoré.

**Maintenant**
1. **Tous les services de chaque cellule** de l'arbre Directory sont proposés, même sans agent rattaché. Les services archivés restent exclus.
2. **Un service qui a son propre quota est indépendant** : ses agents suivent ce quota, et seules les absences de ce service comptent.
3. Les agents des services **sans** quota propre suivent le quota de la cellule. Il est compté sur toute la cellule, comme avant.
4. Sans aucun quota : 1 absent par jour au niveau de la cellule (inchangé).

Les mêmes règles s'appliquent à la demande, à la validation, à la modification, au calendrier des jours pleins et à la réactivation.

**Service reconstruit** : conge-backend et planning-frontend (textes de l'écran des quotas). Aucune table modifiée.
**Tests** : `V113_le_quota_du_service_remplace_celui_de_la_cellule` et `V113_tous_les_services_de_la_cellule_sont_proposes_meme_sans_agent`.
