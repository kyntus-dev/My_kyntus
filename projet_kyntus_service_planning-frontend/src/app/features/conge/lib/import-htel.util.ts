/**
 * v95 — Reprise de l'historique des congés HTEL : formes de l'API MyKyntus et fonctions pures d'affichage.
 * Aucun calcul de jours ici : tout vient du serveur (jours déclarés dans HTEL).
 */

export interface ImportHtelPersonne { htelId: number; nom: string; code?: string | null; periodes: number; raison: string }
export interface ImportHtelSoldeNegatif { employeId: string; nom: string; annee: number; soldeRestant: number }
export interface ImportHtelRecouvrement { nom: string; du: string; au: string }

export interface ImportHtelRapport {
  annee: number;
  avant: string;
  applique: boolean;
  fichesHtel: number;
  periodesHtel: number;
  periodesApresDate: number;
  fichesRattacheesParLiaison: number;
  fichesRattacheesParNom: number;
  importees: number;
  joursImportes: number;
  agentsConcernes: number;
  dejaImportees: number;
  dejaDansMyKyntus: number;
  nonRattachees: ImportHtelPersonne[];
  soldesNegatifs: ImportHtelSoldeNegatif[];
  recouvrements: ImportHtelRecouvrement[];
  erreurs: string[];
}

export interface AnnulationImportHtel { congesRetires: number; joursRendus: number; dejaAnnules: number }

/** v96 — Envoi au tableau de paie des congés repris de HTEL (absences des périodes passées). */
export interface PaieHtel { congesRepris: number; envoyes: number; sansAgent: number; echecs: number }

function iso(d: Date): string {
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`;
}

/** Par défaut : l'historique s'arrête au 1er du mois précédent (les congés se saisissent dans MyKyntus depuis). */
export function dateFinParDefaut(aujourdhui: Date): string {
  return iso(new Date(aujourdhui.getFullYear(), aujourdhui.getMonth() - 1, 1));
}

export function formatJour(isoDate: string): string {
  const [a, m, j] = isoDate.slice(0, 10).split('-');
  return a && m && j ? `${j}/${m}/${a}` : isoDate;
}

/** La veille de la date de fin (affichée « jusqu'au … inclus »). */
export function veille(isoDate: string): string {
  const [a, m, j] = isoDate.slice(0, 10).split('-').map(Number);
  return formatJour(iso(new Date(a, m - 1, j - 1)));
}

export function formatJours(n: number): string {
  return `${new Intl.NumberFormat('fr-FR', { maximumFractionDigits: 2 }).format(n)} j`;
}

/** Lignes du résumé, dans l'ordre d'affichage. */
export function resume(r: ImportHtelRapport): { libelle: string; valeur: string; ton?: 'ok' | 'warn' | 'neutre' }[] {
  return [
    { libelle: r.applique ? 'Congés repris' : 'Congés à reprendre', valeur: `${r.importees} (${formatJours(r.joursImportes)}, ${r.agentsConcernes} agent(s))`, ton: 'ok' },
    { libelle: 'Déjà repris lors d’un import précédent', valeur: String(r.dejaImportees), ton: 'neutre' },
    { libelle: 'Déjà présents dans MyKyntus (MyKyntus fait foi, ignorés)', valeur: String(r.dejaDansMyKyntus), ton: 'neutre' },
    { libelle: `Commencés à partir du ${formatJour(r.avant)} (à saisir dans MyKyntus, ignorés)`, valeur: String(r.periodesApresDate), ton: 'neutre' },
    { libelle: 'Fiches HTEL rattachées', valeur: `${r.fichesRattacheesParLiaison + r.fichesRattacheesParNom} sur ${r.fichesHtel} (${r.fichesRattacheesParLiaison} par liaison, ${r.fichesRattacheesParNom} par nom)`, ton: 'neutre' },
    { libelle: 'Fiches avec congés non rattachées', valeur: String(r.nonRattachees.length), ton: r.nonRattachees.length ? 'warn' : 'neutre' },
    { libelle: 'Soldes négatifs après reprise', valeur: String(r.soldesNegatifs.length), ton: r.soldesNegatifs.length ? 'warn' : 'neutre' },
  ];
}

/** Message d'erreur lisible (le serveur renvoie { message }). */
export function messageErreur(err: unknown, defaut: string): string {
  const e = err as { error?: { message?: string } | null; status?: number } | null;
  if (e?.status === 403) return 'Réservé à l’Admin et aux RH.';
  return e?.error?.message?.trim() || defaut;
}
