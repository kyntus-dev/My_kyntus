import { describe, expect, it } from 'vitest';
import { StatutDemande, type DemandeCongeDto } from '../../../../core/models/conge.models';
import {
  afficheEssentiel,
  enAttentePlanning,
  joursAvant,
  maSemaineIt,
  resumeConges,
  resumeFormations,
} from './accueil-essentiel.util';

const demande = (id: string, debut: string, fin: string, statut: StatutDemande): DemandeCongeDto => ({
  id, employeId: '1', managerId: 'm', typeConge: 1, typeExceptionnel: null, dateDebut: `${debut}T00:00:00Z`, dateFin: `${fin}T00:00:00Z`,
  nombreJours: 1, statut, motif: null, commentaireManager: null, dateDemande: '2026-01-01', dateDecision: null,
});

describe('afficheEssentiel (v173)', () => {
  it('exclut les rôles de pilotage et le Super Admin', () => {
    for (const r of ['Admin', 'RH', 'Superviseur', 'RP', 'Chef de projet', 'Référent technique', 'Coach']) {
      expect(afficheEssentiel(r, false)).toBe(false);
    }
    expect(afficheEssentiel('Ingénieur', true)).toBe(false);
  });

  it('montre le bloc aux autres rôles', () => {
    for (const r of ['Pilote', 'Employee', 'Ingénieur', 'Support IT', 'Manager', 'Qualiticien', 'Formateur', 'Equipe_Formation', 'Comptabilité', 'Audit']) {
      expect(afficheEssentiel(r, false)).toBe(true);
    }
    expect(afficheEssentiel('', false)).toBe(false);
  });
});

describe('resumeConges (v173)', () => {
  it('met les demandes en attente devant les congés validés à venir, sans les passés', () => {
    const r = resumeConges([
      demande('passe', '2026-11-02', '2026-11-03', StatutDemande.Validee),
      demande('valide', '2026-12-28', '2026-12-31', StatutDemande.Validee),
      demande('attente', '2027-01-10', '2027-01-12', StatutDemande.EnAttente),
      demande('refus', '2027-02-01', '2027-02-02', StatutDemande.Refusee),
    ], '2026-12-17');
    expect(r.enAttente).toBe(1);
    expect(r.prochain?.id).toBe('valide');
    expect(r.aSuivre.map((d) => d.id)).toEqual(['attente', 'valide']);
  });

  it('compte les jours avant le prochain congé', () => {
    expect(joursAvant('2026-12-28T00:00:00Z', '2026-12-17')).toBe(11);
    expect(joursAvant('2026-12-10', '2026-12-17')).toBe(0);
  });
});

describe('autres blocs (v173)', () => {
  it('ne garde que ma ligne du planning IT', () => {
    const jours = [{ jour: '2026-12-14', statut: 'Travail' as const, arrivee: '09:00', updatedAt: null, modifiePar: null }];
    expect(maSemaineIt({ du: '', au: '', peutModifierTout: false, genereLe: '', membres: [
      { userId: 2, collaborateur: 'Autre', role: null, estMoi: false, modifiable: false, jours: [], commentaire: null },
      { userId: 1, collaborateur: 'Moi', role: null, estMoi: true, modifiable: false, jours, commentaire: null },
    ] })).toEqual(jours);
    expect(maSemaineIt(null)).toBeNull();
  });

  it('résume les formations et les demandes de planning en attente', () => {
    const f = resumeFormations([
      { sessionId: 'a', assignmentId: 'a', title: 'A', plannedStart: '2026-12-20', plannedEnd: '2026-12-20', status: 'Scheduled', attendance: 'Pending' },
      { sessionId: 'b', assignmentId: 'b', title: 'B', plannedStart: '2026-11-01', plannedEnd: '2026-11-01', status: 'Completed', attendance: 'Present', canTakeQuiz: true },
      { sessionId: 'c', assignmentId: 'c', title: 'C', plannedStart: '2026-12-22', plannedEnd: '2026-12-22', status: 'Cancelled', attendance: 'Pending' },
    ], '2026-12-17');
    expect(f.aVenir.map((s) => s.title)).toEqual(['A']);
    expect(f.quizAFaire).toBe(1);
    expect(enAttentePlanning([{ status: 'Pending' }, { status: 'PendingSupervisor' }, { status: 'Approved' }])).toBe(2);
    expect(enAttentePlanning(null)).toBe(0);
  });
});
