import type { OrgAssignmentsOverview } from '../../features/prime/services/prime-org-api.service';
import { employeeDisplayName, findStructureIncumbents, type StructureIncumbent } from './org-structure-incumbent.util';

/**
 * v126 — Chefs de projet, superviseurs et référents techniques ajoutés au responsable principal de la fiche.
 * Le principal reste seul N+1 et rattachement des primes ; les ajoutés voient l'agent et agissent sur lui
 * (congés, présences).
 */
export interface ResponsablesSupplementaires {
  chefsDeProjet: string[];
  superviseurs: string[];
  referentsTechniques: string[];
}

export type RoleResponsable = 'chefsDeProjet' | 'superviseurs' | 'referentsTechniques';

export const LIBELLE_ROLE_RESPONSABLE: Record<RoleResponsable, { role: string; ajouter: string }> = {
  chefsDeProjet: { role: 'Chef de projet', ajouter: '+ Ajouter un autre chef de projet' },
  superviseurs: { role: 'Superviseur', ajouter: '+ Ajouter un autre superviseur' },
  referentsTechniques: { role: 'Référent technique', ajouter: '+ Ajouter un autre référent technique' },
};

export function aucunResponsableSupplementaire(): ResponsablesSupplementaires {
  return { chefsDeProjet: [], superviseurs: [], referentsTechniques: [] };
}

/** Depuis l'API (absent ou incomplet → listes vides). */
export function lireResponsablesSupplementaires(r: Partial<ResponsablesSupplementaires> | null | undefined): ResponsablesSupplementaires {
  return {
    chefsDeProjet: [...(r?.chefsDeProjet ?? [])],
    superviseurs: [...(r?.superviseurs ?? [])],
    referentsTechniques: [...(r?.referentsTechniques ?? [])],
  };
}

/** Liste nettoyée : sans vide, sans doublon, sans le responsable principal. */
export function nettoyerSupplementaires(ids: readonly string[], principal: string | null | undefined): string[] {
  const p = (principal ?? '').trim().toLowerCase();
  const vus = new Set<string>();
  const out: string[] = [];
  for (const brut of ids) {
    const id = (brut ?? '').trim();
    const cle = id.toLowerCase();
    if (!id || cle === p || vus.has(cle)) continue;
    vus.add(cle);
    out.push(id);
  }
  return out;
}

/** Tous les titulaires actifs d'un rôle dans l'organisation RH (tous pôles, cellules, services), triés par nom. */
export function tousLesTitulaires(overview: OrgAssignmentsOverview | null | undefined, role: RoleResponsable): StructureIncumbent[] {
  if (!overview) return [];
  const libelle = LIBELLE_ROLE_RESPONSABLE[role].role;
  const groupes: StructureIncumbent[][] =
    role === 'chefsDeProjet'
      ? [...new Set((overview.managerEtage ?? []).map((a) => a.etageId?.trim()).filter(Boolean) as string[])]
          .map((orgPoleId) => findStructureIncumbents(overview, libelle, { orgPoleId }))
      : role === 'superviseurs'
        ? [...new Set((overview.supervisorService ?? []).map((a) => (a.celluleId ?? a.serviceId)?.trim()).filter(Boolean) as string[])]
            .map((orgCelluleId) => findStructureIncumbents(overview, libelle, { orgCelluleId }))
        : [...new Set((overview.coachSousService ?? []).map((a) => (a.serviceId ?? a.sousServiceId)?.trim()).filter(Boolean) as string[])]
            .map((orgServiceId) => findStructureIncumbents(overview, libelle, { orgServiceId }));
  const parId = new Map<string, StructureIncumbent>();
  for (const g of groupes) for (const t of g) if (!parId.has(t.userId)) parId.set(t.userId, t);
  return [...parId.values()].sort((a, b) => a.displayName.localeCompare(b.displayName, 'fr'));
}

/** Choix proposés pour l'ajout : titulaires du rôle, hors principal et déjà ajoutés. */
export function choixSupplementaires(
  titulaires: readonly StructureIncumbent[],
  principal: string | null | undefined,
  dejaAjoutes: readonly string[],
): StructureIncumbent[] {
  const exclus = new Set([...(dejaAjoutes ?? []), principal ?? ''].map((x) => x.trim().toLowerCase()));
  return titulaires.filter((t) => !exclus.has(t.userId.trim().toLowerCase()));
}

/** Nom affiché d'un responsable ajouté (même s'il n'est plus titulaire). */
export function nomResponsable(overview: OrgAssignmentsOverview | null | undefined, titulaires: readonly StructureIncumbent[], id: string): string {
  return titulaires.find((t) => t.userId === id)?.displayName ?? employeeDisplayName(overview?.employees ?? [], id);
}
