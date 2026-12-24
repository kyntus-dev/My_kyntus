import type { ExceptionCongeRegle } from '../../../../core/services/conge.service';

/** v194 — Aucune case cochée : l'exception est supprimée. */
export function regleVide(r: ExceptionCongeRegle): boolean {
  return !r.sansPeriodesInterdites && !r.sansQuota && !r.valideSesConges;
}

/** v194 — Résumé lisible des exceptions cochées. */
export function libelleRegles(r: ExceptionCongeRegle): string {
  const p: string[] = [];
  if (r.sansPeriodesInterdites) p.push('hors périodes interdites');
  if (r.sansQuota) p.push('hors quota');
  if (r.valideSesConges) p.push('valide ses congés');
  return p.length ? p.join(', ') : 'aucune';
}
