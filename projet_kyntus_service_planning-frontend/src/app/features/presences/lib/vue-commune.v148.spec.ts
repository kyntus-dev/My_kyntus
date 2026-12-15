import { filtrerAgents, TABLEAU_MASQUE_ENCADREMENT_NON_PLACE, FILTRES_VIDES, type FiltresPresence } from './presence.util';
import type { PresenceAgentDto } from '../../../core/models/presence.models';

/**
 * v148 — Tableau des présences : le filtre « Rôle » décide seul. Superviseurs et référents sans cellule
 * (la plupart des superviseurs) s'affichent quand on choisit leur rôle, pour l'Admin comme pour un RP.
 * Par défaut (pilotes), aucun encadrement n'apparaît, comme avant.
 */
const agent = (userId: number, role: string, cellule: string | null): PresenceAgentDto => ({
  userId, nom: `P${userId}`, role, pole: 'P', poleId: 'p1', cellule, celluleId: cellule ? 'c1' : null, service: 'S',
  type: 'Salarié', jours: [], totaux: { absencesNonQualifiees: 0, retardRetenuMinutes: 0, manquesPointage: 0 },
} as unknown as PresenceAgentDto);
const f = (p: Partial<FiltresPresence> = {}): FiltresPresence => ({ ...FILTRES_VIDES, ...p });
const ids = (x: PresenceAgentDto[]) => x.map((a) => a.userId).sort((a, b) => a - b);
const gens = [agent(1, 'Pilote', 'C'), agent(2, 'Superviseur', null), agent(3, 'Superviseur', 'C'),
  agent(4, 'Référent technique', null), agent(5, 'Chef de projet', null)];
const voir = (p: Partial<FiltresPresence>) => ids(filtrerAgents(gens, f(p), () => 'A', true, TABLEAU_MASQUE_ENCADREMENT_NON_PLACE));

describe('v148 — le filtre « Rôle » décide seul', () => {
  it('Superviseurs : tous, même sans cellule (0 / 9 chez l’Admin auparavant)', () => {
    expect(voir({ role: 'superviseur' })).toEqual([2, 3]);
  });
  it('Référents techniques : même sans cellule', () => {
    expect(voir({ role: 'referent' })).toEqual([4]);
  });
  it('RP et « Tous les rôles »', () => {
    expect(voir({ role: 'rp' })).toEqual([5]);
    expect(voir({ role: '' })).toEqual([1, 2, 3, 4, 5]);
  });
  it('par défaut : les pilotes seulement, comme avant', () => {
    expect(voir({ role: 'pilote' })).toEqual([1]);
  });
});
