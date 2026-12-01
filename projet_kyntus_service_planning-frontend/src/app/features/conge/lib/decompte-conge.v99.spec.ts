import type { DecompteCongeDto } from '../../../core/models/conge.models';
import { nombreJours, resumeDecompte } from './conge-modification.util';

/** v99 — Résumé du décompte affiché avant l'envoi d'une demande ou d'une modification. */
const base: DecompteCongeDto = {
  jours: 6, joursCalendaires: 8, dimanchesExclus: 1, samedisOffExclus: 1, samedisDecomptes: 0,
  feriesExclus: [], samedisVerifies: true, regleSamedi: 'un samedi sur deux, groupe G2',
};

describe('v99 — résumé du décompte de congé', () => {
  it('lundi → lundi, samedi off : dimanche et samedi exclus', () => {
    expect(resumeDecompte(base)).toBe(
      '6 jour(s) décompté(s) — 1 dimanche, 1 samedi non travaillé exclus · samedis : un samedi sur deux, groupe G2');
  });

  it('samedi travaillé : il est compté', () => {
    const d = { ...base, jours: 7, samedisOffExclus: 0, samedisDecomptes: 1 };
    expect(resumeDecompte(d)).toBe(
      '7 jour(s) décompté(s) — 1 dimanche exclu · 1 j de samedi travaillé compté · samedis : un samedi sur deux, groupe G2');
  });

  it('samedi en demi-journée : 6,5 jours', () => {
    const d = { ...base, jours: 6.5, samedisOffExclus: 0, samedisDecomptes: 0.5 };
    expect(resumeDecompte(d)).toContain('6,5 jour(s) décompté(s)');
    expect(resumeDecompte(d)).toContain('0,5 j de samedi travaillé');
    expect(nombreJours(6.5)).toBe('6,5');
    expect(nombreJours(5)).toBe('5');
  });

  it('jour férié exclu, nommé', () => {
    const d = { ...base, jours: 5, feriesExclus: [{ jour: '2026-12-25', nom: 'Noël' }] };
    expect(resumeDecompte(d)).toContain('férié exclu : Noël');
  });

  it('planning indisponible : signalé, sans règle de samedi', () => {
    const t = resumeDecompte({ ...base, samedisVerifies: false, regleSamedi: 'samedis non vérifiés (Planning injoignable)' });
    expect(t).toContain('planning indisponible : samedis non vérifiés');
    expect(t).not.toContain('samedis : ');
  });

  it('période du lundi au vendredi : rien d’exclu', () => {
    const d = { ...base, jours: 5, joursCalendaires: 5, dimanchesExclus: 0, samedisOffExclus: 0 };
    expect(resumeDecompte(d)).toBe('5 jour(s) décompté(s)');
  });
});
