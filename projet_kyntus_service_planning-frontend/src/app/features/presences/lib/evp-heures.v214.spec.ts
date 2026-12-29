import type { EvpDto } from '../../../core/models/presence.models';
import { avecHeures, heuresDuTexte, heuresElement, totauxSaisis } from './evp-heures.util';

const evp = (date: string, commentaire: string, extra: Partial<EvpDto> = {}): EvpDto =>
  ({ id: 1, userId: 7, agent: 'X', date, type: 'Heures Supp. (à valoriser)', montant: 0, commentaire, auteur: null, createdAt: date, ...extra });

describe('v214 — heures lues dans la justification', () => {
  it.each([
    ['2h', 2], ['2 h', 2], ['2H supp', 2], ['+2h', 2], ['1h30', 1.5], ['1 h 30 min', 1.5], ['1,5 heures', 1.5], ['2 heures supplémentaires', 2],
    ['2hs', 2], ['3 HS validées par le RP', 3], ['45 min', 0.75], ['2', 2], ['HS : 2', 2], ['2 heures supp le 12/12/2026', 2],
    ['4 h supp. le samedi 12', 4], ['2h le 5 décembre', 2], ['de 18h à 20h', 2], ['18:00-20:30', 2.5], ['2h (18h-20h)', 2],
    ['1h + 1h', 2], ['total de 2h', 2], ['2h supp jusqu’à 20h'.replace('’', "'"), 2], ['2h, 2h validées', 2],
  ])('« %s » → %s h', (texte, attendu) => expect(heuresDuTexte(texte)).toBe(attendu));

  it.each([[''], ['Heures supp'], ['validé'], ['1h le matin, 2h le soir'], ["jusqu'à 20h"], ['12/12'], ['projet 5'], ['60h'], ['0h'], ['2 agents, 3 dossiers']])(
    '« %s » : ambigu ou absent, jamais deviné', (texte) => expect(heuresDuTexte(texte)).toBeNull());

  it('la case « Nombre d’heures » passe avant le texte ; les autres types n’ont pas d’heures', () => {
    expect(heuresElement(evp('2026-12-01', '2h', { heures: 3 }))).toBe(3);
    expect(heuresElement(evp('2026-12-01', '2h', { type: 'Prime' }))).toBeNull();
    expect([avecHeures('Heures Supp. (HTEL)'), avecHeures('Renforts (à valoriser)'), avecHeures('Challenges (à valoriser)'), avecHeures('Sanctions')])
      .toEqual([true, true, false, false]);
  });

  it('additionne toutes les saisies, par nature ; ce qui manque est listé', () => {
    const t = totauxSaisis([
      evp('2026-12-01', '2h'), evp('2026-12-01', '1h'), evp('2026-12-02', 'validé'), evp('2026-12-03', 'forfait', { montant: 200 }),
      evp('2026-12-05', '4h', { type: 'Renforts (à valoriser)' }), evp('2026-12-06', 'ok', { type: 'Renforts (à valoriser)' }),
      evp('2026-12-12', '8h', { type: 'Samedis (à valoriser)' }), evp('2026-12-12', 'x', { type: 'Challenges (à valoriser)' }),
    ]);
    expect([t.heuresSupp, t.renforts, t.renfortsHeures, t.samedis, t.samedisHeures, t.challenges, t.aPreciser]).toEqual([3, 2, 4, 1, 8, 1, ['2026-12-02']]);
  });
});
