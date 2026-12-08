/**
 * v127 — Déconnexion après 30 minutes sans aucune manipulation (souris, clavier, scroll, navigation…) :
 * 29 minutes de silence, puis 1 minute d'avertissement. Tant qu'on travaille, la session reste ouverte.
 */
export const KYNTUS_IDLE_SILENCE_MS = 29 * 60_000;
/** Durée de l’avertissement avant déconnexion. */
export const KYNTUS_IDLE_WARNING_MS = 60_000;
/** v127 — Dernière activité partagée entre les onglets (un onglet actif garde les autres connectés). */
export const KYNTUS_DERNIERE_ACTIVITE_KEY = 'kyntus.derniereActivite';

/** Temps de silence restant avant l'avertissement, compte tenu de la dernière activité (tous onglets). */
export function silenceRestantMs(derniereActivite: number, maintenant: number, silenceMs = KYNTUS_IDLE_SILENCE_MS): number {
  if (!Number.isFinite(derniereActivite) || derniereActivite <= 0) return 0;
  return Math.max(0, derniereActivite + silenceMs - maintenant);
}
