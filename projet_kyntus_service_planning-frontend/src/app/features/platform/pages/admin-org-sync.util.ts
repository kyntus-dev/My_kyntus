/**
 * v94 — « Responsables retirés par la réconciliation » : regroupement par clic, libellés et sélection.
 * Fonctions pures : la liste et les états viennent du serveur (aucun calcul ici).
 */

export interface RetraitReconciliation {
  historiqueId: string;
  clic: string;
  type: string;
  noeudId: string;
  noeud: string;
  personneId: string;
  personne: string;
  email?: string | null;
  resteEnPlace: string;
  etat: string;
}

export interface RestaurationRetraits {
  reinscrits: number;
  ignores: number;
  lignes: RetraitReconciliation[];
}

export interface GroupeClic {
  clic: string;
  libelle: string;
  lignes: RetraitReconciliation[];
  aReinscrire: number;
}

const TYPES: Record<string, string> = {
  ChefDeProjet: 'RP / chef de projet (pôle)',
  Superviseur: 'Superviseur (cellule)',
  ReferentTechnique: 'Référent technique (service)',
  Pilote: 'Pilote (service)',
};

const ETATS: Record<string, { libelle: string; ton: 'ok' | 'warn' | 'neutre' }> = {
  'a-reinscrire': { libelle: 'À réinscrire', ton: 'warn' },
  reinscrit: { libelle: 'Réinscrit', ton: 'ok' },
  'deja-reinscrit': { libelle: 'Déjà réinscrit', ton: 'ok' },
  'agent-inactif': { libelle: 'Agent inactif (ignoré)', ton: 'neutre' },
  'noeud-archive': { libelle: 'Nœud archivé (ignoré)', ton: 'neutre' },
  'pilote-ailleurs': { libelle: 'Placé sur un autre service depuis (ignoré)', ton: 'neutre' },
  'autre-responsabilite': { libelle: 'A reçu une autre responsabilité depuis (ignoré)', ton: 'neutre' },
  introuvable: { libelle: 'Ligne d’origine introuvable (ignoré)', ton: 'neutre' },
};

export function libelleType(type: string): string {
  return TYPES[type] ?? type;
}

export function etatRetrait(etat: string): { libelle: string; ton: 'ok' | 'warn' | 'neutre' } {
  return ETATS[etat] ?? { libelle: etat, ton: 'neutre' };
}

export function libelleClic(iso: string): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  const jour = d.toLocaleDateString('fr-FR', { day: '2-digit', month: '2-digit', year: 'numeric' });
  const heure = d.toLocaleTimeString('fr-FR', { hour: '2-digit', minute: '2-digit' });
  return `${jour} à ${heure}`;
}

/** Un groupe par clic sur « Lancer la réconciliation », le plus récent d'abord. */
export function groupesParClic(retraits: readonly RetraitReconciliation[]): GroupeClic[] {
  const parClic = new Map<string, RetraitReconciliation[]>();
  for (const r of retraits) {
    const l = parClic.get(r.clic) ?? [];
    l.push(r);
    parClic.set(r.clic, l);
  }
  return [...parClic.entries()]
    .sort((a, b) => new Date(b[0]).getTime() - new Date(a[0]).getTime())
    .map(([clic, lignes]) => ({
      clic,
      libelle: libelleClic(clic),
      lignes: [...lignes].sort((a, b) =>
        a.type.localeCompare(b.type) || a.noeud.localeCompare(b.noeud, 'fr') || a.personne.localeCompare(b.personne, 'fr')),
      aReinscrire: lignes.filter((l) => l.etat === 'a-reinscrire').length,
    }));
}

/** Seules les lignes « à réinscrire » peuvent être cochées. */
export function cochable(r: RetraitReconciliation): boolean {
  return r.etat === 'a-reinscrire';
}

/** Lignes cochables d'un groupe (bouton « Tout cocher »). */
export function idsCochables(g: GroupeClic): string[] {
  return g.lignes.filter(cochable).map((l) => l.historiqueId);
}
