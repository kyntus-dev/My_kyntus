import { describe, expect, it } from 'vitest';
import { libelleStatut } from './pointage.util';

describe('v185 — libellé du statut avec le motif d’absence', () => {
  it('un congé affiche son motif quand il est connu', () => {
    expect(libelleStatut({ statut: 'Conge', absence: 'AM' })).toBe('Arrêt maladie');
    expect(libelleStatut({ statut: 'Conge', absence: 'CP' })).toBe('Congé payé');
    expect(libelleStatut({ statut: 'Conge', absence: 'XYZ' })).toBe('XYZ');
  });

  it('sans motif, ou hors congé, le libellé reste celui du statut', () => {
    expect(libelleStatut({ statut: 'Conge' })).toBe('Congé');
    expect(libelleStatut({ statut: 'Retard', absence: 'AM' })).toBe('Retard');
  });
});
