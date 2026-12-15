import { describe, expect, it } from 'vitest';
import { redirectionPremiereConnexion } from './premiere-connexion.util';

describe('v131 première connexion (mot de passe commun)', () => {
  it('ramène toute page vers « Changer mon mot de passe » tant que le mot de passe commun est utilisé', () => {
    expect(redirectionPremiereConnexion(true, '/home')).toBe('/mon-mot-de-passe?premiere=1');
    expect(redirectionPremiereConnexion(true, '/planning-facturation?mois=2026-12')).toBe('/mon-mot-de-passe?premiere=1');
    expect(redirectionPremiereConnexion(true, '/mon-mot-de-passe?premiere=1')).toBeNull();
  });
  it('ne change rien pour les autres comptes', () => {
    expect(redirectionPremiereConnexion(false, '/home')).toBeNull();
  });
});
