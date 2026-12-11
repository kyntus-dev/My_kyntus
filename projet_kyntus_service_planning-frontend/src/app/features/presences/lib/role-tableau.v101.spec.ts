import { filtrerAgents, correspondRolePresence, FILTRES_VIDES, ROLES_PRESENCE, type FiltresPresence } from './presence.util';
import type { PresenceAgentDto } from '../../../core/models/presence.models';

/**
 * v101 — Le tableau des présences filtre par rôle comme l'export de paie : pilotes par défaut, puis
 * RP, superviseurs, référents techniques ou tous les rôles. Plus aucun référent (ni RP, formateur…)
 * ne s'affiche à côté des pilotes, quelle que soit l'orthographe de son rôle en base.
 */
const agent = (userId: number, role: string | null): PresenceAgentDto => ({
  userId, nom: `P${userId}`, role, pole: 'P', poleId: 'p1', cellule: 'C', celluleId: 'c1', service: 'S',
  type: 'Salarié', jours: [],
} as unknown as PresenceAgentDto);

const f = (p: Partial<FiltresPresence> = {}): FiltresPresence => ({ ...FILTRES_VIDES, ...p });
const ids = (x: PresenceAgentDto[]) => x.map((a) => a.userId).sort((a, b) => a - b);

describe('v101 — filtre « Rôle » du tableau des présences', () => {
  const gens = [
    agent(1, 'Pilote'), agent(2, 'Employee'), agent(3, 'Superviseur'), agent(4, 'Référent technique'),
    agent(5, 'Coach'), agent(6, 'RP'), agent(7, 'Chef de projet'), agent(8, 'Formateur'), agent(9, 'Qualiticien'), agent(10, null),
  ];

  it('pilotes seulement par défaut à l’écran', () => {
    expect(ids(filtrerAgents(gens, f({ role: 'pilote' }), () => 'A', true))).toEqual([1, 2]);
  });

  it('chaque rôle de la liste, comme dans l’export de paie', () => {
    expect(ids(filtrerAgents(gens, f({ role: 'rp' }), () => 'A', true))).toEqual([6, 7]);
    expect(ids(filtrerAgents(gens, f({ role: 'superviseur' }), () => 'A', true))).toEqual([3]);
    expect(ids(filtrerAgents(gens, f({ role: 'referent' }), () => 'A', true))).toEqual([4, 5]);
    expect(ids(filtrerAgents(gens, f({ role: '' }), () => 'A', true))).toEqual([1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
  });

  it('sans filtre de rôle, la règle d’avant (v98) est inchangée', () => {
    expect(ids(filtrerAgents(gens, f(), () => 'A', true))).toEqual([1, 2, 6, 7, 8, 9, 10]);
  });

  it('les listes dédiées « Superviseurs » / « Référents » passent avant le filtre de rôle', () => {
    expect(ids(filtrerAgents(gens, f({ role: 'pilote', superviseurs: '*' }), () => 'A', true))).toEqual([3]);
  });

  it('les autres filtres s’ajoutent au rôle', () => {
    expect(ids(filtrerAgents(gens, f({ role: 'pilote', recherche: 'p2' }), () => 'A', true))).toEqual([2]);
  });

  it('liste des choix et correspondance', () => {
    expect(ROLES_PRESENCE.map((r) => r.valeur)).toEqual(['pilote', 'rp', 'superviseur', 'referent', 'qualiticien', 'formateur', '']); // v150
    expect(correspondRolePresence('pilote', 'Référent technique')).toBe(false);
    expect(correspondRolePresence('', 'Référent technique')).toBe(true);
  });
});
