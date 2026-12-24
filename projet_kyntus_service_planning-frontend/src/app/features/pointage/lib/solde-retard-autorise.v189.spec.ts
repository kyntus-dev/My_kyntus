import { describe, expect, it } from 'vitest';
import { detailSolde, soldeHeures } from './heure-sortie.util';

describe('v189 — un retard autorisé ne pèse pas sur le solde d’heures', () => {
  // Lundi 21/12 : 6 h 15 produites sur 8 h 40 prévues, dont 1 h 27 de retour de pause autorisé.
  const jour = {
    jour: '2026-12-21', statut: 'AHeure', arrivee: '09:05', depart: '18:08', pauseMinutes: 167,
    productionMinutes: 375, productionPrevueMinutes: 520, source: 'PlanningIT', planifie: true,
  };

  it('sans autorisation, tout le manque compte', () => {
    expect(soldeHeures([jour], '2026-12-22').soldeMinutes).toBe(375 - 520);
  });

  it('les minutes autorisées comptent comme travaillées', () => {
    const s = soldeHeures([{ ...jour, retardPauseAutoriseMinutes: 87 }], '2026-12-22');
    expect(s.soldeMinutes).toBe(375 + 87 - 520);
    const l = detailSolde([{ ...jour, retardPauseAutoriseMinutes: 87 }], '2026-12-22')[0];
    expect(l.realiseeMinutes).toBe(462);
    expect(l.originePrevue).toContain('retard autorisé +1h27');
  });

  it('retard d’arrivée et de pause autorisés s’additionnent', () => {
    const s = soldeHeures([{ ...jour, retardEntreeAutoriseMinutes: 20, retardPauseAutoriseMinutes: 87 }], '2026-12-22');
    expect(s.soldeMinutes).toBe(375 + 107 - 520);
  });
});
