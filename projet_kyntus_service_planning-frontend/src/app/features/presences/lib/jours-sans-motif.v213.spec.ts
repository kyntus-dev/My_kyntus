import type { PresenceAgentDto, PresenceJourDto } from '../../../core/models/presence.models';
import { aTraiter, joursSansMotif, raisonCaseVide } from './presence.util';

const jour = (date: string, extra: Partial<PresenceJourDto> = {}): PresenceJourDto => ({
  jour: date, code: null, auto: true, codeAuto: null, statut: 'Repos', planning: null, arrivee: null, depart: null, pointages: [],
  retardEntreeMinutes: 0, retardPauseMinutes: 0, retardAutorise: false, retardPauseAutorise: false, motifAutorisation: null,
  retardRetenuMinutes: 0, retardAutoriseMinutes: 0, manquePointage: false, commentaire: null, modifiePar: null, modifieLe: null, ...extra,
});

describe('v213 — jours vides sans motif', () => {
  const agent = (jours: PresenceJourDto[]) => ({
    jours, totaux: { presents: 0, formation: 0, absences: {}, retardRetenuMinutes: 0, retardAutoriseMinutes: 0, joursEnRetard: 0, manquesPointage: 0, absencesNonQualifiees: 0 },
  }) as unknown as PresenceAgentDto;

  it('repère « ! » et « À traiter » pour un jour à renseigner ; repos inchangé', () => {
    const a = agent([jour('2026-12-05T00:00:00', { motifManquant: true }), jour('2026-12-12')]);
    expect(joursSansMotif(a)).toEqual(['2026-12-05']);
    expect(aTraiter(a)).toBe(true);
    expect(aTraiter(agent([jour('2026-12-12')]))).toBe(false);
    expect(raisonCaseVide(a.jours[0])?.marque).toBe('!');
    expect(raisonCaseVide(a.jours[1])?.marque).toBe('–');
    // Un motif saisi : plus rien à signaler dans la case.
    expect(raisonCaseVide(jour('2026-12-05', { code: 'ABS' }))).toBeNull();
  });
});
