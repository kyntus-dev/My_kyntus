import { describe, expect, it } from 'vitest';
import { KYNTUS_IDLE_SILENCE_MS, KYNTUS_IDLE_WARNING_MS, silenceRestantMs } from './kyntus-idle.util';

describe('v127 — déconnexion après 30 minutes sans manipulation', () => {
  it('29 min de silence + 1 min d’avertissement = 30 min', () => {
    expect(KYNTUS_IDLE_SILENCE_MS + KYNTUS_IDLE_WARNING_MS).toBe(30 * 60_000);
  });

  it('silence restant d’après la dernière activité (tous onglets)', () => {
    const t0 = 1_000_000;
    expect(silenceRestantMs(t0, t0 + 10 * 60_000)).toBe(19 * 60_000);
    expect(silenceRestantMs(t0, t0 + 40 * 60_000)).toBe(0);
    expect(silenceRestantMs(0, t0)).toBe(0);
  });
});
