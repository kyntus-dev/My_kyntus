import { filtrerAgents, estEncadrement, FILTRES_VIDES, type FiltresPresence } from './presence.util';
import type { PresenceAgentDto } from '../../../core/models/presence.models';

/**
 * v98 — Superviseurs et référents techniques ne sont plus mêlés aux agents dans le tableau des
 * présences, pour personne. Ils restent atteignables par les listes dédiées « Superviseurs » et
 * « Référents techniques », avec leur rôle et leur poste inchangés.
 */
const agent = (userId: number, nom: string, role: string): PresenceAgentDto => ({
  userId, nom, role, pole: 'P', poleId: 'p1', cellule: 'C', celluleId: 'c1', service: 'S',
  type: 'Salarié', jours: [],
} as unknown as PresenceAgentDto);

const f = (p: Partial<FiltresPresence> = {}): FiltresPresence => ({ ...FILTRES_VIDES, ...p });
const sansEncadrement = true;
const idDe = (x: PresenceAgentDto[]) => x.map((a) => a.userId).sort();

describe('v98 — l’encadrement n’est plus mêlé aux agents', () => {
  const gens = [
    agent(1, 'PILOTE Un', 'Pilote'),
    agent(2, 'PILOTE Deux', 'Employee'),
    agent(3, 'SUPER Viseur', 'Superviseur'),
    agent(4, 'REFERENT Tech', 'Référent technique'),
    agent(5, 'COACH Un', 'Coach'),
  ];

  it('le tableau principal ne montre que les agents', () => {
    expect(idDe(filtrerAgents(gens, f(), () => 'A', sansEncadrement))).toEqual([1, 2]);
  });

  it('sans la séparation, tout le monde apparaissait : c’est le comportement d’avant', () => {
    expect(idDe(filtrerAgents(gens, f(), () => 'A', false))).toEqual([1, 2, 3, 4, 5]);
  });

  it('la liste « Superviseurs » donne les superviseurs, même avec la séparation', () => {
    const r = filtrerAgents(gens, f({ superviseurs: '*' }), () => 'A', sansEncadrement);
    expect(idDe(r)).toEqual([3]);
  });

  it('la liste « Référents techniques » donne les référents, coachs compris', () => {
    const r = filtrerAgents(gens, f({ referents: '*' }), () => 'A', sansEncadrement);
    expect(idDe(r)).toEqual([4, 5]);
  });

  it('on peut cibler une seule personne de l’encadrement', () => {
    const r = filtrerAgents(gens, f({ superviseurs: '3' }), () => 'A', sansEncadrement);
    expect(idDe(r)).toEqual([3]);
  });

  it('le rôle n’est jamais modifié, seulement l’endroit où la personne s’affiche', () => {
    const r = filtrerAgents(gens, f({ superviseurs: '*' }), () => 'A', sansEncadrement);
    expect(r[0].role).toBe('Superviseur');
    expect(estEncadrement(r[0].role)).toBe(true);
  });

  it('les autres filtres continuent de s’appliquer aux agents', () => {
    const r = filtrerAgents(gens, f({ recherche: 'deux' }), () => 'A', sansEncadrement);
    expect(idDe(r)).toEqual([2]);
  });
});
