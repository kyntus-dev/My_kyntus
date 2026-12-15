import { inject } from '@angular/core';
import { type CanActivateChildFn, Router } from '@angular/router';
import { readJwtDoitChangerMotDePasse, readStoredAccessToken } from '../../core/session/kyntus-auth-token.util';
import { redirectionPremiereConnexion } from './premiere-connexion.util';

/**
 * v131 — Première connexion avec le mot de passe commun : tant que la personne n'a pas choisi le sien,
 * toutes les pages de l'application la ramènent sur « Changer mon mot de passe ».
 */
export const premiereConnexionGuard: CanActivateChildFn = (_route, state) => {
  const cible = redirectionPremiereConnexion(readJwtDoitChangerMotDePasse(readStoredAccessToken()), state.url);
  return cible ? inject(Router).parseUrl(cible) : true;
};
