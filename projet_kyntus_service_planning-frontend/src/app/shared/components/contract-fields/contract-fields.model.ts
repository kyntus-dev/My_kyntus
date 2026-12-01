import type { ContractType } from '../../../features/contract/services/contract.service';

export interface ContractFieldsModel {
  type: ContractType;
  startDate: string;
  endDate: string;
  probationDays: number | null;
  alertThresholdDays: number;
  notes: string;
  status: number;
}

export const CONTRACT_STATUS_OPTIONS = [
  { label: "En période d'essai", value: 0 },
  { label: 'Actif', value: 1 },
  { label: 'Expiré', value: 2 },
  { label: 'Résilié', value: 3 },
] as const;

export const DEFAULT_PROBATION_DAYS: Record<string, number> = {
  CDI: 90,
  CDD: 30,
  Stage: 15,
  ANAPEC: 0,
  ContratService: 0,
  Interim: 0,
};

/** v104 — Libellé affiché d'un type de contrat. */
export const CONTRACT_TYPE_LABELS: Record<string, string> = {
  CDI: 'CDI',
  CDD: 'CDD',
  Stage: 'Stage',
  ANAPEC: 'ANAPEC',
  ContratService: 'Contrat de service (auto-entrepreneur)',
};

export function libelleTypeContrat(type: string | null | undefined): string {
  return type ? CONTRACT_TYPE_LABELS[type] ?? type : '';
}

/** v104 — Date de fin obligatoire : CDD, stage et ANAPEC (pas le CDI ni le contrat de service). */
export function finContratObligatoire(type: string | null | undefined): boolean {
  return type === 'CDD' || type === 'Stage' || type === 'ANAPEC';
}

/** v104 — Pas de période d'essai : ANAPEC et contrat de service. */
export function sansPeriodeEssai(type: string | null | undefined): boolean {
  return type === 'ANAPEC' || type === 'ContratService';
}

export function defaultContractStatus(probationDays: number | null | undefined, type: ContractType): number {
  const days = probationDays ?? DEFAULT_PROBATION_DAYS[type] ?? 0;
  return days > 0 ? 0 : 1;
}

export function createEmptyContractFields(type: ContractType = 'CDI'): ContractFieldsModel {
  const probation = DEFAULT_PROBATION_DAYS[type] ?? 0;
  return {
    type,
    startDate: '',
    endDate: '',
    probationDays: null,
    alertThresholdDays: 15,
    notes: '',
    status: defaultContractStatus(null, type),
  };
}

export function statusLabelToValue(status: string): number {
  return CONTRACT_STATUS_OPTIONS.find((s) => s.label === status)?.value ?? 0;
}
