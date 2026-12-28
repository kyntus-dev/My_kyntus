/**
 * v64.2 — Modification des dates d'une demande de congé (historique, Admin / RH).
 * Aperçu et contrôles avant l'envoi : mêmes règles que DemandeConge.Modifier côté serveur,
 * qui reste l'arbitre (mois interdits, quota, chevauchement et solde n'y sont vérifiés que là).
 */
import { DecompteCongeDto, StatutDemande, TypeConge, TypeCongeExceptionnel } from '../../../core/models/conge.models';

/** Durées fixes des congés exceptionnels (PolitiqueConge côté serveur). */
export const DUREES_EXCEPTIONNELLES: Record<TypeCongeExceptionnel, number> = {
  [TypeCongeExceptionnel.Mariage]: 4,
  [TypeCongeExceptionnel.DecesConjoint]: 3,
  [TypeCongeExceptionnel.DecesParent]: 2,
  [TypeCongeExceptionnel.Naissance]: 3,
  [TypeCongeExceptionnel.Maternite]: 98,
};

export interface DemandeModifiable {
  typeConge: TypeConge;
  typeExceptionnel: TypeCongeExceptionnel | null;
  statut: StatutDemande;
  dateDebut: string;
  dateFin: string;
}

const iso = (v: string | null | undefined) => (v ?? '').slice(0, 10);
const fr = (v: string) => v.split('-').reverse().join('/');

function utc(isoDate: string): number {
  const [y, m, d] = isoDate.split('-').map(Number);
  return Date.UTC(y, m - 1, d);
}

function versIso(ms: number): string {
  return new Date(ms).toISOString().slice(0, 10);
}

/** Statuts dont les dates se modifient : en attente (superviseur ou RH) et validée. */
export function estModifiable(d: Pick<DemandeModifiable, 'statut' | 'typeConge' | 'typeExceptionnel'>): boolean {
  const statutOk = d.statut === StatutDemande.EnAttente
    || d.statut === StatutDemande.EnAttenteRh
    || d.statut === StatutDemande.Validee;
  const typeOk = d.typeConge === TypeConge.Annuel
    || (d.typeConge === TypeConge.Exceptionnel && d.typeExceptionnel != null);
  return statutOk && typeOk;
}

/** Jours ouvrables (samedi et dimanche exclus), bornes comprises. */
export function joursOuvrables(debut: string, fin: string): number {
  const a = iso(debut);
  const b = iso(fin);
  if (!a || !b || a > b) return 0;
  let n = 0;
  for (let t = utc(a); t <= utc(b); t += 86_400_000) {
    const j = new Date(t).getUTCDay();
    if (j !== 0 && j !== 6) n++;
  }
  return n;
}

/** Fin d'un congé exceptionnel : début + durée − 1 (jours calendaires). */
export function finExceptionnelle(debut: string, type: TypeCongeExceptionnel): string {
  const duree = DUREES_EXCEPTIONNELLES[type] ?? 1;
  return versIso(utc(iso(debut)) + (duree - 1) * 86_400_000);
}

/**
 * Nouvelle période et durée estimée (lundi → vendredi). v99 : le décompte exact (samedis travaillés,
 * jours fériés) est demandé au serveur et c'est lui que l'écran affiche ; cette estimation ne sert
 * plus qu'aux contrôles de forme avant l'envoi.
 */
export function apercuModification(
  d: DemandeModifiable,
  debut: string,
  fin: string,
): { debut: string; fin: string; jours: number } {
  const a = iso(debut);
  if (d.typeConge === TypeConge.Exceptionnel && d.typeExceptionnel != null && a) {
    return { debut: a, fin: finExceptionnelle(a, d.typeExceptionnel), jours: DUREES_EXCEPTIONNELLES[d.typeExceptionnel] ?? 0 };
  }
  const b = iso(fin);
  return { debut: a, fin: b, jours: joursOuvrables(a, b) };
}

/**
 * Message d'erreur, ou null si la modification peut être envoyée.
 * v199 — debutPasseAutorise : droit « Modifier un congé à une date passée ».
 */
export function controlerModification(
  d: DemandeModifiable,
  debut: string,
  fin: string,
  aujourdhui: string,
  debutPasseAutorise = false,
): string | null {
  if (!estModifiable(d)) return 'Cette demande ne peut plus être modifiée.';
  const p = apercuModification(d, debut, fin);
  if (!p.debut) return 'La date de début est obligatoire.';
  if (!p.fin) return 'La date de fin est obligatoire.';
  if (p.fin < p.debut) return 'La date de fin doit être postérieure ou égale à la date de début.';
  if (p.jours <= 0) return 'La période ne contient aucun jour ouvrable.';
  if (!debutPasseAutorise && p.debut !== iso(d.dateDebut) && p.debut < iso(aujourdhui)) {
    return 'La nouvelle date de début ne peut pas être dans le passé.';
  }
  if (p.debut === iso(d.dateDebut) && p.fin === iso(d.dateFin)) {
    return `Les dates sont identiques (du ${fr(p.debut)} au ${fr(p.fin)}) : rien à modifier.`;
  }
  return null;
}

/** v99 — « 6 », « 6,5 » : nombre de jours à la française. */
export function nombreJours(n: number): string {
  return new Intl.NumberFormat('fr-FR', { maximumFractionDigits: 1 }).format(n);
}

/**
 * v99 — Détail d'un décompte en une ligne : ce qui a été exclu et pourquoi.
 * « 6 jour(s) décompté(s) — 1 dimanche, 1 samedi non travaillé exclus · Noël exclu ».
 */
export function resumeDecompte(d: DecompteCongeDto): string {
  const exclus: string[] = [];
  if (d.dimanchesExclus) exclus.push(`${d.dimanchesExclus} dimanche${d.dimanchesExclus > 1 ? 's' : ''}`);
  if (d.samedisOffExclus) exclus.push(`${d.samedisOffExclus} samedi${d.samedisOffExclus > 1 ? 's' : ''} non travaillé${d.samedisOffExclus > 1 ? 's' : ''}`);
  const morceaux = [`${nombreJours(d.jours)} jour(s) décompté(s)`];
  if (exclus.length) morceaux.push(`${exclus.join(', ')} exclu${exclus.length > 1 || d.dimanchesExclus + d.samedisOffExclus > 1 ? 's' : ''}`);
  if (d.samedisDecomptes > 0) morceaux.push(`${nombreJours(d.samedisDecomptes)} j de samedi travaillé compté${d.samedisDecomptes > 1 ? 's' : ''}`);
  if (d.feriesExclus?.length) morceaux.push(`férié${d.feriesExclus.length > 1 ? 's' : ''} exclu${d.feriesExclus.length > 1 ? 's' : ''} : ${d.feriesExclus.map((f) => f.nom).join(', ')}`);
  const aUnSamedi = d.samedisOffExclus + d.samedisDecomptes > 0;
  if (aUnSamedi && d.samedisVerifies && d.regleSamedi) morceaux.push(`samedis : ${d.regleSamedi}`);
  let texte = morceaux[0] + (morceaux.length > 1 ? ' — ' + morceaux.slice(1).join(' · ') : '');
  if (!d.samedisVerifies) texte += ' (planning indisponible : samedis non vérifiés)';
  return texte;
}

// ── v111 — changement de statut d'un congé validé ou suspendu ──

/** La fenêtre « Modifier la demande de congé » s'ouvre aussi pour un congé suspendu (statut seulement). */
export function estOuvrable(d: Pick<DemandeModifiable, 'statut' | 'typeConge' | 'typeExceptionnel'>): boolean {
  if (estModifiable(d)) return true;
  return d.statut === StatutDemande.Suspendue
    && (d.typeConge === TypeConge.Annuel || (d.typeConge === TypeConge.Exceptionnel && d.typeExceptionnel != null));
}

export interface ChoixStatut {
  statut: StatutDemande;
  libelle: string;
}

/** Statuts proposés : seulement pour un congé validé ou suspendu (« À confirmer plus tard » = en attente). */
export function statutsPossibles(statut: StatutDemande): ChoixStatut[] {
  if (statut !== StatutDemande.Validee && statut !== StatutDemande.Suspendue) return [];
  return [
    { statut: StatutDemande.Validee, libelle: 'Validé' },
    { statut: StatutDemande.Suspendue, libelle: 'Suspendu' },
    { statut: StatutDemande.EnAttente, libelle: 'À confirmer plus tard' },
    { statut: StatutDemande.Annulee, libelle: 'Annulé' },
  ];
}

/** Ce que fait le changement, affiché avant d'enregistrer ; null si le statut ne change pas. */
export function effetChangementStatut(actuel: StatutDemande, cible: StatutDemande): string | null {
  if (cible === actuel) return null;
  switch (cible) {
    case StatutDemande.Suspendue:
      return 'Le congé est gelé : retiré du planning, ses jours sont rendus au solde. Il pourra être réactivé (repasser en « Validé »). L’employé est prévenu.';
    case StatutDemande.Validee:
      return 'Le congé est réactivé : ses jours sont de nouveau décomptés et il revient au planning. Mois interdits, quota de la cellule, autres demandes et solde sont vérifiés. L’employé est prévenu.';
    case StatutDemande.EnAttente:
      return actuel === StatutDemande.Validee
        ? 'La demande revient en attente dans « Validation des congés » : jours rendus au solde, retirée du planning jusqu’à une nouvelle validation. L’employé et son responsable sont prévenus.'
        : 'La demande revient en attente dans « Validation des congés » jusqu’à une nouvelle validation. L’employé et son responsable sont prévenus.';
    case StatutDemande.Annulee:
      return actuel === StatutDemande.Validee
        ? 'Annulation définitive : jours rendus au solde, congé retiré du planning. L’employé est prévenu ; une nouvelle demande sera nécessaire.'
        : 'Annulation définitive du congé suspendu (ses jours sont déjà rendus). L’employé est prévenu ; une nouvelle demande sera nécessaire.';
    default:
      return null;
  }
}
