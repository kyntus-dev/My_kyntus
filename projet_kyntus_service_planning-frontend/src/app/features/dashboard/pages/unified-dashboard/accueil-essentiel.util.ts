import { StatutDemande, normalizeStatutDemande, type DemandeCongeDto } from '../../../../core/models/conge.models';
import type { PlanningItJourDto, PlanningItSemaineDto } from '../../../../core/models/planning-it.models';
import type { MyAssignedTrainingSessionDto } from '../../../../core/models/formation-training.models';

/**
 * v173 — « L'essentiel pour vous » : bloc personnel de l'accueil pour les rôles qui n'ont pas
 * d'accueil de pilotage (tous sauf Admin, RH, Superviseur, Chef de projet / RP, Référent technique /
 * Coach). Chaque bloc ne lit que les données personnelles du compte (API « moi / my / me ») et
 * n'apparaît que si la page correspondante est dans le menu du compte.
 */

/** Rôles qui gardent leur accueil de pilotage sans bloc personnel (demande métier). */
const ROLES_PILOTAGE = ['admin', 'rh', 'superviseur', 'rp', 'chef de projet', 'référent technique', 'referent technique', 'coach'];

export function afficheEssentiel(role: string, superAdmin: boolean): boolean {
  if (superAdmin) return false;
  const r = (role || '').trim().toLowerCase();
  return !!r && !ROLES_PILOTAGE.includes(r);
}

const jour = (iso: string | null | undefined) => (iso ?? '').slice(0, 10);

export interface ResumeConges {
  enAttente: number;
  /** Prochain congé validé (en cours ou à venir). */
  prochain: DemandeCongeDto | null;
  /** Demandes à suivre : en attente d'abord, puis congés validés à venir (3 au plus). */
  aSuivre: DemandeCongeDto[];
}

const EN_ATTENTE = [StatutDemande.EnAttente, StatutDemande.EnAttenteRh];

export function resumeConges(demandes: readonly DemandeCongeDto[], aujourdhui: string): ResumeConges {
  const liste = demandes.map((d) => ({ ...d, statut: normalizeStatutDemande(d.statut) }));
  const attente = liste
    .filter((d) => EN_ATTENTE.includes(d.statut) && jour(d.dateFin) >= aujourdhui)
    .sort((a, b) => jour(a.dateDebut).localeCompare(jour(b.dateDebut)));
  const valides = liste
    .filter((d) => d.statut === StatutDemande.Validee && jour(d.dateFin) >= aujourdhui)
    .sort((a, b) => jour(a.dateDebut).localeCompare(jour(b.dateDebut)));
  return {
    enAttente: attente.length,
    prochain: valides[0] ?? null,
    aSuivre: [...attente, ...valides].slice(0, 3),
  };
}

/** Jours avant une date (0 = aujourd'hui ou déjà commencé). */
export function joursAvant(iso: string, aujourdhui: string): number {
  const d = Date.parse(`${jour(iso)}T00:00:00Z`) - Date.parse(`${aujourdhui}T00:00:00Z`);
  return Math.max(0, Math.round(d / 86_400_000));
}

/** Ma ligne du planning IT de la semaine (null si le compte n'y figure pas). */
export function maSemaineIt(semaine: PlanningItSemaineDto | null): PlanningItJourDto[] | null {
  const moi = semaine?.membres.find((m) => m.estMoi);
  return moi ? moi.jours : null;
}

/** Sessions de formation à venir ou en cours (3 au plus), et nombre de quiz à faire. */
export function resumeFormations(sessions: readonly MyAssignedTrainingSessionDto[], aujourdhui: string) {
  const actives = sessions.filter((s) => s.status !== 'Cancelled' && s.status !== 'Draft');
  const aVenir = actives
    .filter((s) => jour(s.plannedEnd) >= aujourdhui && s.status !== 'Completed')
    .sort((a, b) => jour(a.plannedStart).localeCompare(jour(b.plannedStart)));
  return {
    aVenir: aVenir.slice(0, 3),
    nbAVenir: aVenir.length,
    quizAFaire: actives.filter((s) => s.canTakeQuiz && !s.attemptGraded).length,
  };
}

/** Demandes de planning en attente (changements, demandes exceptionnelles). */
export function enAttentePlanning(demandes: readonly { status?: string | null }[] | null): number {
  return (demandes ?? []).filter((d) => /^Pending/.test(d.status ?? '')).length;
}
