import { TypeConge, TypeCongeExceptionnel } from '../../../core/models/conge.models';
import { DUREES_EXCEPTIONNELLES } from './conge-modification.util';

/**
 * Date de fin d'une nouvelle demande (AAAA-MM-JJ).
 * Congé exceptionnel : début + durée légale de l'événement − 1 jour (le serveur la recalcule de la même façon).
 * Autres congés : la date de fin saisie, ou le jour de début.
 * Le serveur attend toujours une date de fin : ne jamais envoyer null (« Path: $.dateFin »).
 */
export function finDeLaDemande(
  typeConge: TypeConge,
  typeExceptionnel: TypeCongeExceptionnel | null | undefined,
  debut: string,
  finSaisie: string | null | undefined,
): string {
  if (typeConge === TypeConge.Exceptionnel && typeExceptionnel != null && debut) {
    const duree = DUREES_EXCEPTIONNELLES[typeExceptionnel] ?? 1;
    const [y, m, d] = debut.split('-').map(Number);
    return new Date(Date.UTC(y, m - 1, d + duree - 1)).toISOString().slice(0, 10);
  }
  return finSaisie || debut;
}
