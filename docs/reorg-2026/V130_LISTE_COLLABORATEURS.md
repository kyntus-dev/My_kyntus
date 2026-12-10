# v130 — Mise à jour de l'organisation depuis la liste des collaborateurs

Écran : Organisation RH › « Mise à jour depuis la liste des collaborateurs » (`/organisation/liste-collaborateurs`),
mêmes droits que l'écran Organisation (Admin / RH, `admin.organisation`).

Endpoint : `POST /api/directory/org/reorganisation-collaborateurs` `{ lignes, appliquer, correspondances }`.
`appliquer = false` : aperçu, aucune écriture.

## Règles validées (08/12/2026)
- Colonnes : Nom, Fonction, Contrat, Pole, Cellule, Référent technique, Superviseur, Chef de projet.
- L'arbre contrat › pôle › cellule du fichier fait foi, **par contrat** : les mêmes noms sont permis sous des contrats différents.
- Un pôle ou une cellule existant est repris (et renommé) si la majorité de ses agents du fichier y sont déjà, dans le même contrat.
  Sinon c'est le nom le plus proche dans ce contrat, sinon il est créé. Sous un contrat à créer (INEO, SFR), tout est créé.
- Fautes évidentes corrigées (« Ticekts » → « Tickets », « acitivité » → « activité »).
- 1 cellule = 1 unité : un agent qui change de cellule va dans le service le plus nombreux de la cellule, créé s'il n'existe pas.
  La fusion des services et la suppression du champ Service relèvent de la version suivante.
- Fonction → rôle : Pilote, Référent technique, Superviseur, Chef de projet, Controleur de qualité → Qualiticien, Formateur.
  Les rôles Admin, RH, Audit, Support IT, Ingénieur, Manager, RP et Comptable ne sont jamais changés.
- Responsables : le 1er nom de la case est le principal, les suivants sont ajoutés (v126). Les doubles superviseurs passent par là.
- Affectation structurelle (chef de projet sur le pôle, superviseur sur la cellule, référent sur l'unité) seulement si la personne
  est citée sur au moins la moitié des lignes du nœud et que son rôle correspond. Aucun titulaire en place n'est retiré.
- Case vide ou « - » : rien ne change. Rien n'est supprimé ni archivé.
- Noms non reconnus : ils sont signalés et non appliqués. L'écran propose les comptes proches ; une confirmation vaut pour le calcul.
  Prénoms en initiales reconnus (« QERRECH FZ » = QERRECH Fatima Zahra).

Écritures : uniquement via `IDirectoryWriteService` (mêmes événements que l'écran Organisation et la fiche). Elles sont
reprises par le Planning, les Congés, les Primes et Auth. Les fiches sont mises à jour sans appel HTEL ni profil RH.

## Responsables ajoutés visibles partout
- Fiche employé (Responsables hiérarchiques) : le principal puis les ajoutés (« Asmae RAMDANI, Salah Eddine ZEMMOURI »),
  avec le libellé au pluriel quand ils sont plusieurs.
- Planning : « Mon équipe » (liste des agents du responsable) et l'ouverture de la fiche en lecture incluent les agents
  dont la fiche le désigne comme responsable ajouté. Les droits de modification ne changent pas.
- Déjà couverts par la v126 : congés (équipe, validation) et présences.
