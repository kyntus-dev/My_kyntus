import { describe, expect, it } from 'vitest';
import { choixSupplementaires, lireResponsablesSupplementaires, nettoyerSupplementaires } from './responsables-supplementaires.util';

describe('v126 — responsables ajoutés', () => {
  it('nettoie : vides, doublons et principal retirés', () => {
    expect(nettoyerSupplementaires(['a', ' ', 'b', 'A', 'p'], 'p')).toEqual(['a', 'b']);
  });

  it('lecture tolérante de l’API', () => {
    expect(lireResponsablesSupplementaires(null)).toEqual({ chefsDeProjet: [], superviseurs: [], referentsTechniques: [] });
    expect(lireResponsablesSupplementaires({ superviseurs: ['s'] }).superviseurs).toEqual(['s']);
  });

  it('choix proposés : ni le principal ni les déjà ajoutés', () => {
    const t = [{ userId: 'p', displayName: 'P' }, { userId: 'a', displayName: 'A' }, { userId: 'b', displayName: 'B' }];
    expect(choixSupplementaires(t, 'p', ['a']).map((x) => x.userId)).toEqual(['b']);
  });
});
