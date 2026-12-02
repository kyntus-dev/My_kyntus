/**
 * v109 — Éléments visuels partagés des notifications (carte à l'arrivée, cloche, centre) :
 * pastille de la personne (initiales) ou icône du module quand la notification est automatique.
 * Icônes en tracés SVG simples (24×24, trait), rendus par [attr.d] : aucun HTML injecté.
 */
const cercle = (cx: number, cy: number, r: number) => `M${cx - r} ${cy}a${r} ${r} 0 1 0 ${2 * r} 0a${r} ${r} 0 1 0 ${-2 * r} 0`;

const ICONES: Record<string, string[]> = {
  planning: ['M5 4h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2z', 'M16 2v4M8 2v4M3 10h18'],
  conge: [cercle(12, 12, 4), 'M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4'],
  documentation: ['M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z', 'M14 2v6h6M8 13h8M8 17h6'],
  formation: ['M22 10 12 5 2 10l10 5 10-5z', 'M6 12v5c3 2 9 2 12 0v-5'],
  prime: [cercle(12, 8, 6), 'M15.5 13 17 22l-5-3-5 3 1.5-9'],
  parrainage: [cercle(9, 8, 4), 'M2 21v-1a6 6 0 0 1 12 0v1M16 3.1a4 4 0 0 1 0 7.8M22 21v-1a6 6 0 0 0-4-5.7'],
  contract: ['M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z', 'M14 2v6h6M9 15l2 2 4-4'],
  reclamation: ['M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z'],
  proposition: ['M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z', 'M8 9h8M8 13h5'],
  newsletter: ['M4 4h16v16H4z', 'm4 6 8 7 8-7'],
};

const CLOCHE = ['M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9', 'M10.3 21a1.94 1.94 0 0 0 3.4 0'];

export function iconeModule(source: string): string[] {
  return ICONES[source] ?? CLOCHE;
}

/** Fond de la pastille d'une personne (contraste suffisant pour des initiales blanches). */
export function fondPastille(teinte: number): string {
  return `hsl(${teinte} 52% 40%)`;
}

/** Actions des cartes et des lignes de notification. */
export const ICONE_SUPPRIMER = ['M3 6h18', 'M8 6V4a2 2 0 0 1 2-2h4a2 2 0 0 1 2 2v2', 'M19 6l-1 14a2 2 0 0 1-2 2H8a2 2 0 0 1-2-2L5 6', 'M10 11v6M14 11v6'];
export const ICONE_MARQUER = ['M20 6 9 17l-5-5'];
export const ICONE_MASQUER = ['M18 6 6 18M6 6l12 12'];
