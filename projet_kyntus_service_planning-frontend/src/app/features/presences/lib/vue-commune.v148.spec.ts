import { filtrerAgents, masquerEncadrementNonPlace, FILTRES_VIDES, type FiltresPresence } from './presence.util';
import type { PresenceAgentDto } from '../../../core/models/presence.models';

/**
 * v148 — Vue commune du tableau des présences (RP / superviseur) : les superviseurs et référents de son
 * périmètre s'affichent avec le filtre « Rôle », même sans cellule (cas de la plupart des superviseurs).
 * Vue « toute l'entreprise » (RH, Admin) : inchangée, l'encadrement sans cellule reste masqué.
 */
const agent = (userId: number, role: string, cellule: string | null): PresenceAgentDto => ({
  userId, nom: `P${userId}`, role, pole: 'P', poleId: 'p1', cellule, celluleId: cellule ? 'c1' : null, service: 'S',
  type: 'Salarié', jours: [], totaux: { absencesNonQualifiees: 0, retardRetenuMinutes: 0, manquesPointage: 0 },
} as unknown as PresenceAgentDto);
const f = (p: Partial<FiltresPresence> = {}): FiltresPresence => ({ ...FILTRES_VIDES, ...p });
const ids = (x: PresenceAgentDto[]) => x.map((a) => a.userId).sort((a, b) => a - b);
const gens = [agent(1, 'Pilote', 'C'), agent(2, 'Superviseur', null), agent(3, 'Superviseur', 'C'), agent(4, 'Référent technique', null)];

describe('v148 — encadrement sans cellule dans la vue commune', () => {
  it('vue commune d’un RP : ses superviseurs sans cellule s’affichent', () => {
    const m = masquerEncadrementNonPlace({ toutesActivites: false, consultationEtendue: true });
    expect(m).toBe(false);
    expect(ids(filtrerAgents(gens, f({ role: 'superviseur' }), () => 'A', true, m))).toEqual([2, 3]);
    expect(ids(filtrerAgents(gens, f({ role: 'referent' }), () => 'A', true, m))).toEqual([4]);
  });
  it('RP doté d’une portée globale : idem', () => {
    expect(masquerEncadrementNonPlace({ toutesActivites: true, consultationEtendue: true })).toBe(false);
  });
  it('RH / Admin (toute l’entreprise) : inchangé', () => {
    const m = masquerEncadrementNonPlace({ toutesActivites: true, consultationEtendue: false });
    expect(m).toBe(true);
    expect(ids(filtrerAgents(gens, f({ role: 'superviseur' }), () => 'A', true, m))).toEqual([3]);
  });
  it('périmètre simple : rien de masqué', () => {
    expect(masquerEncadrementNonPlace({ toutesActivites: false, consultationEtendue: false })).toBe(false);
    expect(masquerEncadrementNonPlace(null)).toBe(false);
  });
});
