import { HttpErrorResponse } from '@angular/common/http';
import { estMessageTechnique, messageHttpLisible } from './message-erreur';

const erreur = (status: number) =>
  new HttpErrorResponse({ status, statusText: 'Not Found', url: 'http://10.10.10.25/api/directory/org/overview' });

describe('message-erreur', () => {
  it('reconnaît les messages techniques', () => {
    expect(estMessageTechnique('Http failure response for http://x/api/y: 404 Not Found')).toBe(true);
    expect(estMessageTechnique('HTTP 404')).toBe(true);
    expect(estMessageTechnique('')).toBe(true);
    expect(estMessageTechnique('Fiche déjà validée.')).toBe(false);
  });

  it('remplace le message technique par le message de secours', () => {
    expect(messageHttpLisible(erreur(404), 'Impossible de charger les données.')).toBe('Impossible de charger les données.');
  });

  it('donne un message clair selon le statut', () => {
    expect(messageHttpLisible(erreur(0), 's')).toContain('joindre le serveur');
    expect(messageHttpLisible(erreur(403), 's')).toContain('pas accès');
    expect(messageHttpLisible(erreur(503), 's')).toContain('indisponible');
  });
});
