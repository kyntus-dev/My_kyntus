import { describe, expect, it } from 'vitest';
import { friseDuJour } from './frise.util';

const h = (x: number) => x * 3600;

describe('friseDuJour (v171)', () => {
  it('alterne travail et pause comme le calcul de l’heure de sortie', () => {
    const f = friseDuJour(['08:00', '12:00', '13:00', '17:00'], null);
    expect(f.segments.map((s) => s.type)).toEqual(['travail', 'pause', 'travail']);
    // 08:00 sur une frise 06:00 → 22:00 : 2 h sur 16 h = 12,5 %
    expect(f.segments[0].debut).toBeCloseTo(12.5);
    expect(f.segments[0].largeur).toBeCloseTo(25);
    expect(f.maintenant).toBeNull();
  });

  it('trie les pointages et prolonge le segment ouvert jusqu’à maintenant', () => {
    const f = friseDuJour(['13:00', '09:00', '12:00'], h(15));
    expect(f.segments.map((s) => [s.type, s.enCours])).toEqual([
      ['travail', false],
      ['pause', false],
      ['travail', true],
    ]);
    expect(f.segments[2].largeur).toBeCloseTo(12.5);
    expect(f.maintenant).toBeCloseTo(56.25);
  });

  it('ne prolonge pas un jour passé où il manque un pointage', () => {
    const f = friseDuJour(['09:00', '12:00', '13:00'], null);
    expect(f.segments.map((s) => s.type)).toEqual(['travail', 'pause']);
  });

  it('ignore les heures illisibles et borne la frise', () => {
    const f = friseDuJour(['05:00', 'xx', '23:30'], null);
    expect(f.segments).toHaveLength(1);
    expect(f.segments[0].debut).toBe(0);
    expect(f.segments[0].largeur).toBe(100);
    expect(f.graduations.map((g) => g.label)).toEqual(['06:00', '10:00', '14:00', '18:00', '22:00']);
  });

  it('sans pointage : aucune bande', () => {
    expect(friseDuJour([], h(10)).segments).toEqual([]);
  });
});
