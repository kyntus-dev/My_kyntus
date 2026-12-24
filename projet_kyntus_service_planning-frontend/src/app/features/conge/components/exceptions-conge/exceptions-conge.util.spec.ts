import { describe, expect, it } from 'vitest';
import { libelleRegles, regleVide } from './exceptions-conge.util';

describe('v194 — exceptions aux règles de congés', () => {
  it('aucune case cochée : exception vide (supprimée)', () => {
    expect(regleVide({ sansPeriodesInterdites: false, sansQuota: false, valideSesConges: false })).toBe(true);
    expect(regleVide({ sansPeriodesInterdites: false, sansQuota: true, valideSesConges: false })).toBe(false);
  });
  it('résumé lisible', () => {
    expect(libelleRegles({ sansPeriodesInterdites: true, sansQuota: true, valideSesConges: true }))
      .toBe('hors périodes interdites, hors quota, valide ses congés');
    expect(libelleRegles({ sansPeriodesInterdites: false, sansQuota: false, valideSesConges: false })).toBe('aucune');
  });
});
