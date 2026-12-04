# v118 — Validation des congés par le chef de projet (RP) et droits de l'interface

## Constat
- Le serveur autorisait déjà un chef de projet (« Valider les congés › Valider ») à valider les congés de
  son périmètre (contrôle ReBAC : ses pôles et les contrats dont il est responsable).
- Mais sa **file « Validation des congés »** ne reprenait que les demandes adressées à un superviseur
  (cellules) ou à un référent (services) : les demandes de ses pôles n'y figuraient pas → rien à valider.
- Les routes valider / valider-superviseur / refuser portaient une **liste de rôles figée** : un rôle à qui
  « Valider les congés » était accordé dans « Accès par rôle » (autre que Admin, RH, Superviseur, RP)
  recevait quand même un refus. De même pour « Congés de l'équipe ».

## Corrections
- File de validation : en plus des demandes adressées au responsable, toutes les demandes **en attente**
  des collaborateurs de son périmètre (Organisation RH) — le même périmètre que le contrôle de validation.
- Valider / refuser : plus de liste de rôles ; « Valider les congés › Valider » (rôle ou compte) et le
  périmètre décident. L'étape RH (valider-rh) reste à l'Admin et à la RH.
- Congés de l'équipe : ouverts aussi à un rôle qui a « Congés de l'équipe » ou « Valider les congés ».
- Écran : le chef de projet est reconnu avant même le chargement des droits.

Inchangé : circuit à deux étapes, étape RH, quotas, soldes, notifications.

## Services
conge-backend, planning-frontend.
