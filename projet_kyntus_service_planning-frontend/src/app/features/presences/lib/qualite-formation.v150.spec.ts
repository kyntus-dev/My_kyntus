import { correspondRolePresence, filtrerAgents, FILTRES_VIDES, ROLES_PRESENCE, type FiltresPresence } from './presence.util';
import type { PresenceAgentDto } from '../../../core/models/presence.models';

/**
 * v150 — Tableau des présences : filtre « Rôle » Qualiticiens et Formateurs (superviseur de l'équipe qualité /
 * formation, ex. Faycal), en plus des pilotes, RP, superviseurs et référents.
 */
const agent = (userId: number, role: string): PresenceAgentDto => ({
  userId, nom: `P${userId}`, role, pole: null, poleId: null, cellule: null, celluleId: null, service: null,
  type: 'Salarié', jours: [], totaux: { absencesNonQualifiees: 0, retardRetenuMinutes: 0, manquesPointage: 0 },
} as unknown as PresenceAgentDto);
const f = (p: Partial<FiltresPresence> = {}): FiltresPresence => ({ ...FILTRES_VIDES, ...p });
const gens = [agent(1, 'Pilote'), agent(2, 'Qualiticien'), agent(3, 'Formateur'), agent(4, 'EquipeFormation'), agent(5, 'Référent technique')];
const ids = (x: PresenceAgentDto[]) => x.map((a) => a.userId).sort((a, b) => a - b);

describe('v150 — qualiticiens et formateurs dans le filtre « Rôle »', () => {
  it('les deux rôles sont proposés', () => {
    expect(ROLES_PRESENCE.map((r) => r.valeur)).toEqual(expect.arrayContaining(['qualiticien', 'formateur']));
  });
  it('Qualiticiens / Formateurs (dont l’équipe formation), même sans cellule', () => {
    expect(ids(filtrerAgents(gens, f({ role: 'qualiticien' }), () => null, true, false))).toEqual([2]);
    expect(ids(filtrerAgents(gens, f({ role: 'formateur' }), () => null, true, false))).toEqual([3, 4]);
  });
  it('les pilotes par défaut, sans qualiticien ni formateur', () => {
    expect(ids(filtrerAgents(gens, f({ role: 'pilote' }), () => null, true, false))).toEqual([1]);
    expect(correspondRolePresence('qualiticien', 'qualiticien')).toBe(true);
    expect(correspondRolePresence('formateur', 'Equipe_Formation')).toBe(true);
  });
});
