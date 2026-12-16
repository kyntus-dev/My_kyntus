import { StatutDemande, normalizeStatutDemande } from '../../../core/models/conge.models';

/**
 * v166 — « Validation des congés » : qui peut agir sur quelle demande.
 *  - Admin : toutes les demandes à décider, à chaque étape (en attente du superviseur ou de la RH) ;
 *  - RH : les demandes qui lui sont adressées (en attente RH) ;
 *  - responsable (superviseur, chef de projet, référent) : les demandes en attente de son périmètre
 *    (le serveur n'envoie que celles-là et refuse les autres).
 */
export type ProfilValidation = 'admin' | 'rh' | 'responsable';

export function profilValidation(role: string | null | undefined): ProfilValidation {
  const r = (role ?? '').trim().toLowerCase();
  if (r === 'admin') return 'admin';
  if (r === 'rh') return 'rh';
  return 'responsable';
}

/** Statuts sur lesquels ce profil peut valider ou refuser. */
export function statutsAValider(profil: ProfilValidation): StatutDemande[] {
  if (profil === 'admin') return [StatutDemande.EnAttente, StatutDemande.EnAttenteRh];
  if (profil === 'rh') return [StatutDemande.EnAttenteRh];
  return [StatutDemande.EnAttente];
}

export function estAValider(profil: ProfilValidation, statut: StatutDemande | string | number): boolean {
  return statutsAValider(profil).includes(normalizeStatutDemande(statut));
}

/** Étape décidée par « Valider » : la RH pour une demande en attente RH, sinon le superviseur. */
export function etapeValidation(statut: StatutDemande | string | number): 'rh' | 'superviseur' {
  return normalizeStatutDemande(statut) === StatutDemande.EnAttenteRh ? 'rh' : 'superviseur';
}
