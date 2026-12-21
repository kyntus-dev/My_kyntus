import { HttpErrorResponse } from '@angular/common/http';

/**
 * v178 — Messages d'erreur lisibles pour l'utilisateur.
 * Le message technique d'Angular (« Http failure response for http://…/api/… : 404 Not Found »)
 * n'est jamais affiché : il expose une adresse interne et ne dit rien d'utile à l'utilisateur.
 */
export function estMessageTechnique(message: string | null | undefined): boolean {
  const m = (message ?? '').trim();
  return !m || /^Http failure/i.test(m) || /^HTTP \d{3}\b/.test(m) || /https?:\/\/\S+\/api\//i.test(m);
}

/** Message à afficher pour une erreur HTTP sans détail métier exploitable. */
export function messageHttpLisible(err: HttpErrorResponse, secours: string): string {
  if (err.status === 0) return 'Impossible de joindre le serveur. Vérifiez votre connexion.';
  if (err.status === 401 || err.status === 403) return 'Vous n’avez pas accès à ces informations.';
  if (err.status >= 500) return 'Le service est momentanément indisponible. Réessayez plus tard.';
  return estMessageTechnique(err.message) ? secours : err.message.trim();
}
