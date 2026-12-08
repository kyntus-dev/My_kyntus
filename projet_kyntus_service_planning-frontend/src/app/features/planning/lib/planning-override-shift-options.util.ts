import type { ShiftConfigResponseNew, WeekShiftConfigResponse } from '../services/planning.service';

export interface PlanningOverrideShiftOptions {
  weekday: ShiftConfigResponseNew[];
  saturday: ShiftConfigResponseNew[];
  /**
   * v120.1 — Choix offert sur la case du samedi (correction à la main) : les horaires du samedi d'abord,
   * puis ceux de la semaine (ex. le shift de 10h), triés par heure de début, sans doublon.
   */
  saturdayChoix: ShiftConfigResponseNew[];
}

/**
 * Listes pour les modales d’override. L’API sépare lun–ven (`shifts`)
 * et samedi dédié (`saturdayShifts`) — l’export HTEL ne doit pas vider
 * la liste weekday, et le samedi doit utiliser les horaires samedi.
 */
export function planningOverrideShiftOptions(
  r: WeekShiftConfigResponse | null | undefined,
): PlanningOverrideShiftOptions {
  const weekday = r?.shifts ?? [];
  const dedicatedSaturday = r?.saturdayShifts ?? [];
  const saturday = dedicatedSaturday.length > 0 ? dedicatedSaturday : weekday;
  const ids = new Set(saturday.map(s => s.id));
  const parDebut = (a: ShiftConfigResponseNew, b: ShiftConfigResponseNew) =>
    (a.startTime ?? '').localeCompare(b.startTime ?? '') || a.id - b.id;
  const saturdayChoix = [
    ...[...saturday].sort(parDebut),
    ...weekday.filter(s => !ids.has(s.id)).sort(parDebut),
  ];
  return { weekday, saturday, saturdayChoix };
}
