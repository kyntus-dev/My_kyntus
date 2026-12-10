/**
 * v130 — Mise à jour de l'organisation depuis la liste des collaborateurs (Nom, Fonction, Contrat, Pôle, Cellule,
 * Référent technique, Superviseur, Chef de projet). Le calcul est fait par l'annuaire ; ce fichier lit l'Excel et
 * prépare l'affichage de l'aperçu. Fonctions pures (testées sans Angular).
 */

export interface LigneCollaborateur {
  nom: string;
  fonction: string;
  contrat: string;
  pole: string;
  cellule: string;
  referentTechnique: string;
  superviseur: string;
  chefDeProjet: string;
}

export interface Suggestion { id: string; nom: string; role: string }
export interface ResponsablePlan {
  texte: string; id: string | null; compte: string | null; correspondance: string; principal: boolean; suggestions?: Suggestion[];
}
export interface AgentPlan {
  ligne: number; cibleCle: string | null; nomFichier: string; id: string | null; compte: string | null; correspondance: string;
  avant: string | null; apres: string | null; roleAvant: string | null; roleApres: string | null;
  chefsDeProjet: ResponsablePlan[]; superviseurs: ResponsablePlan[]; referents: ResponsablePlan[];
  remarques: string[]; suggestions?: Suggestion[]; deplace: boolean; changeRole: boolean;
}
export interface NoeudPlan {
  cle: string; contrat: string; pole: string; cellule: string | null; nom: string; action: string;
  idExistant: string | null; nomActuel: string | null; agents: number; agentsDejaLa: number;
  uniteId: string | null; uniteNom: string | null; applicable: boolean;
}
export interface AffectationPlan {
  kind: string; cibleCle: string; noeud: string; responsableId: string; responsable: string;
  lignes: number; total: number; action: string; aFaire: boolean;
}
export interface PlanReorganisation {
  contratsACreer: string[]; poles: NoeudPlan[]; cellules: NoeudPlan[]; agents: AgentPlan[];
  affectations: AffectationPlan[]; nonApplique: string[];
}
export interface ResultatReorganisation { plan: PlanReorganisation; applique: boolean; journal: string[]; erreurs: string[] }

/** Nom du fichier non reconnu, avec les comptes proposés et les lignes où il apparaît. */
export interface NomAConfirmer { texte: string; type: 'Agent' | 'Responsable'; lignes: number[]; suggestions: Suggestion[] }

const COLONNES: Record<string, keyof LigneCollaborateur> = {
  NOM: 'nom',
  FONCTION: 'fonction',
  CONTRAT: 'contrat',
  POLE: 'pole',
  CELLULE: 'cellule',
  'REFERENT TECHNIQUE': 'referentTechnique',
  REFERENT: 'referentTechnique',
  SUPERVISEUR: 'superviseur',
  'CHEF DE PROJET': 'chefDeProjet',
};

export function normaliser(v: unknown): string {
  return String(v ?? '')
    .normalize('NFD')
    .replace(/[̀-ͯ]/g, '')
    .toUpperCase()
    .replace(/[^A-Z0-9]+/g, ' ')
    .trim();
}

const OBLIGATOIRES: (keyof LigneCollaborateur)[] = ['nom', 'contrat', 'pole', 'cellule'];
const LIBELLES: Record<keyof LigneCollaborateur, string> = {
  nom: 'Nom', fonction: 'Fonction', contrat: 'Contrat', pole: 'Pole', cellule: 'Cellule',
  referentTechnique: 'Référent technique', superviseur: 'Superviseur', chefDeProjet: 'Chef de projet',
};

/**
 * Lit les lignes d'une feuille (tableau de tableaux, ex. XLSX.utils.sheet_to_json(ws, { header: 1 })).
 * L'en-tête est cherché dans les 10 premières lignes. Lève une erreur lisible si l'en-tête ou une colonne
 * obligatoire manque. Les lignes sans nom sont ignorées ; les espaces en trop sont retirés.
 */
export function lireLignes(aoa: unknown[][]): LigneCollaborateur[] {
  const debut = aoa.slice(0, 10).findIndex((r) => {
    const n = (r ?? []).map(normaliser);
    return n.includes('NOM') && n.includes('CELLULE');
  });
  if (debut < 0) throw new Error('En-tête introuvable : le fichier doit avoir les colonnes « Nom », « Contrat », « Pole » et « Cellule ».');
  const index = new Map<keyof LigneCollaborateur, number>();
  aoa[debut].forEach((h, i) => {
    const champ = COLONNES[normaliser(h)];
    if (champ && !index.has(champ)) index.set(champ, i);
  });
  const manquantes = OBLIGATOIRES.filter((c) => !index.has(c)).map((c) => LIBELLES[c]);
  if (manquantes.length) throw new Error(`Colonne manquante : ${manquantes.join(', ')}.`);
  const lignes: LigneCollaborateur[] = [];
  for (const r of aoa.slice(debut + 1)) {
    const v = (c: keyof LigneCollaborateur) => {
      const i = index.get(c);
      return i === undefined ? '' : String(r?.[i] ?? '').replace(/\s+/g, ' ').trim();
    };
    const ligne: LigneCollaborateur = {
      nom: v('nom'), fonction: v('fonction'), contrat: v('contrat'), pole: v('pole'), cellule: v('cellule'),
      referentTechnique: v('referentTechnique'), superviseur: v('superviseur'), chefDeProjet: v('chefDeProjet'),
    };
    if (ligne.nom) lignes.push(ligne);
  }
  return lignes;
}

/** Noms non reconnus (agents et responsables), une seule fois chacun. */
export function nomsAConfirmer(plan: PlanReorganisation): NomAConfirmer[] {
  const parCle = new Map<string, NomAConfirmer>();
  const ajouter = (texte: string, type: NomAConfirmer['type'], ligne: number, suggestions: Suggestion[]) => {
    const cle = `${type}|${normaliser(texte)}`;
    const n = parCle.get(cle) ?? { texte, type, lignes: [], suggestions };
    if (!n.lignes.includes(ligne)) n.lignes.push(ligne);
    parCle.set(cle, n);
  };
  for (const a of plan.agents) {
    if (!a.id) ajouter(a.nomFichier, 'Agent', a.ligne, a.suggestions ?? []);
    for (const r of [...a.chefsDeProjet, ...a.superviseurs, ...a.referents])
      if (!r.id) ajouter(r.texte, 'Responsable', a.ligne, r.suggestions ?? []);
  }
  return [...parCle.values()].sort((x, y) => x.type.localeCompare(y.type) || x.texte.localeCompare(y.texte));
}

export interface Synthese {
  lignes: number; trouves: number; approches: number; introuvables: number; deplaces: number; roles: number;
  noeudsCrees: number; noeudsRenommes: number; affectations: number; contrats: number; nonAppliques: number;
}

const estApproche = (a: AgentPlan) => a.correspondance.startsWith('approché');

export function synthese(plan: PlanReorganisation): Synthese {
  const noeuds = [...plan.poles, ...plan.cellules];
  return {
    lignes: plan.agents.length,
    trouves: plan.agents.filter((a) => a.id && !estApproche(a)).length,
    approches: plan.agents.filter((a) => a.id && estApproche(a)).length,
    introuvables: plan.agents.filter((a) => !a.id).length,
    deplaces: plan.agents.filter((a) => a.id && a.deplace).length,
    roles: plan.agents.filter((a) => a.id && a.changeRole).length,
    // Contrats compris : ils sont créés avec leurs pôles.
    noeudsCrees: plan.contratsACreer.length + noeuds.filter((n) => n.action.startsWith('créer')).length,
    noeudsRenommes: noeuds.filter((n) => n.action.startsWith('renommer')).length,
    affectations: plan.affectations.filter((f) => f.aFaire).length,
    contrats: plan.contratsACreer.length,
    nonAppliques: plan.nonApplique.length,
  };
}

export type FiltreAgents = 'changes' | 'introuvables' | 'remarques' | 'tous';

/** Agents affichés : qui changent (rattachement ou rôle), non reconnus, avec remarque, ou tous ; puis recherche. */
export function filtrerAgents(agents: AgentPlan[], filtre: FiltreAgents, recherche: string): AgentPlan[] {
  const q = normaliser(recherche);
  return agents.filter((a) => {
    const garde =
      filtre === 'tous' ? true
        : filtre === 'introuvables' ? !a.id
          : filtre === 'remarques' ? a.remarques.length > 0
            : !!a.id && (a.deplace || a.changeRole);
    if (!garde) return false;
    if (!q) return true;
    return normaliser(`${a.nomFichier} ${a.compte ?? ''} ${a.avant ?? ''} ${a.apres ?? ''}`).includes(q);
  });
}

/** Principal, puis les ajoutés entre parenthèses ; « ? » devant un nom non reconnu. */
export function libelleResponsables(liste: ResponsablePlan[]): string {
  if (!liste.length) return '—';
  const nom = (r: ResponsablePlan) => r.compte ?? `? ${r.texte}`;
  const [principal, ...ajoutes] = liste;
  return ajoutes.length ? `${nom(principal)} (${ajoutes.map((r) => `+ ${nom(r)}`).join(', ')})` : nom(principal);
}
