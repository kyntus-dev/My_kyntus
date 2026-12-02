import type { KyntusNotificationSource } from './kyntus-notification-hub.service';

/**
 * v62 — Notifications « d'application » envoyées par le serveur après une action (présence saisie,
 * congé validé, document traité, réaffectation…). Elles arrivent par le même canal que les plannings
 * publiés, avec une clé « NOTIF-… », un titre, une catégorie et le lien de la page concernée.
 */
export const PREFIXE_NOTIFICATION_APPLICATION = 'NOTIF-';

export function estNotificationApplication(weekCode: string | null | undefined): boolean {
  return (weekCode ?? '').toUpperCase().startsWith(PREFIXE_NOTIFICATION_APPLICATION);
}

/** Rubrique de la cloche (et préférence utilisateur) d'une catégorie serveur. */
export function sourceDeCategorie(categorie: string | null | undefined): KyntusNotificationSource {
  switch ((categorie ?? '').trim().toLowerCase()) {
    case 'conges':
    case 'conge':
      return 'conge';
    case 'documentation':
      return 'documentation';
    case 'formation':
      return 'formation';
    default:
      return 'planning';
  }
}

/** Libellé de rubrique plus précis pour les notifications d'application. */
export function libelleCategorie(categorie: string | null | undefined): string | null {
  switch ((categorie ?? '').trim().toLowerCase()) {
    case 'presences':
      return 'Présences';
    case 'affectation':
      return 'Affectation';
    case 'conges':
    case 'conge':
      return 'Congés';
    case 'documentation':
      return 'Documents';
    case 'planning':
      return 'Planning';
    default:
      return null;
  }
}

/** Ton de la notification d'après son titre (refus, annulation, absence → attention). */
export function severiteNotification(titre: string | null | undefined): 'info' | 'success' | 'warning' {
  const t = (titre ?? '').toLowerCase();
  if (/(refus|annul|retir|absence enregistr)/.test(t)) return 'warning';
  if (/(valid|disponible|autoris|nouvelle affectation)/.test(t)) return 'success';
  return 'info';
}

/** Lien interne sûr : uniquement une route de l'application. */
export function lienInterne(lien: string | null | undefined, repli = '/notifications'): string {
  const l = (lien ?? '').trim();
  return l.startsWith('/') && !l.startsWith('//') ? l : repli;
}

/** « à l'instant », « il y a 5 min », « il y a 3 h », « hier », sinon la date. */
export function depuis(date: Date, maintenant = new Date()): string {
  const s = Math.max(0, Math.round((maintenant.getTime() - date.getTime()) / 1000));
  if (s < 60) return 'à l’instant';
  const m = Math.round(s / 60);
  if (m < 60) return `il y a ${m} min`;
  const h = Math.round(m / 60);
  if (h < 24) return `il y a ${h} h`;
  if (h < 48) return 'hier';
  return date.toLocaleDateString('fr-FR', { day: '2-digit', month: '2-digit' });
}

/** Identifiants lus conservés entre deux rafraîchissements (notifications calculées côté application). */
export function lireIdsLus(cle: string): Set<string> {
  if (typeof localStorage === 'undefined') return new Set();
  try {
    const arr = JSON.parse(localStorage.getItem(cle) ?? '[]') as unknown;
    return new Set(Array.isArray(arr) ? arr.filter((x): x is string => typeof x === 'string') : []);
  } catch {
    return new Set();
  }
}

export function ecrireIdsLus(cle: string, ids: Set<string>, max = 300): void {
  if (typeof localStorage === 'undefined') return;
  try {
    localStorage.setItem(cle, JSON.stringify([...ids].slice(-max)));
  } catch {
    /* stockage plein ou interdit : sans conséquence */
  }
}

// ── v109 — carte de notification (modèle Outlook) ──

/** Libellé du module d'une notification (affiché quand aucune personne n'est à l'origine). */
export const LIBELLES_SOURCE: Record<string, string> = {
  prime: 'PRIME',
  parrainage: 'Parrainage',
  contract: 'Contrat',
  planning: 'Planning',
  reclamation: 'Réclamation',
  proposition: 'Proposition',
  documentation: 'Documentation',
  formation: 'Formation',
  conge: 'Congés',
  newsletter: 'Communication',
};

export function libelleSource(source: string): string {
  return LIBELLES_SOURCE[source] ?? source;
}

export interface ExpediteurNotification {
  /** Première ligne en gras : la personne (« Vous » si c'est soi-même), sinon le module. */
  nom: string;
  /** Initiales de la personne ; null = icône du module. */
  initiales: string | null;
  /** Teinte (0–359) de la pastille, stable pour une même personne. */
  teinte: number;
}

/** « Mohamed BOUCHANIATA » → « MB » ; « omar.elmahi » → « OE ». */
export function initiales(nom: string): string {
  const mots = (nom ?? '').trim().split(/[\s._-]+/).filter((m) => /[\p{L}\p{N}]/u.test(m));
  if (!mots.length) return '?';
  const lettre = (m: string) => (m.match(/[\p{L}\p{N}]/u)?.[0] ?? '').toUpperCase();
  return (mots.length === 1 ? lettre(mots[0]) : lettre(mots[0]) + lettre(mots[mots.length - 1])) || '?';
}

export function teinteDe(texte: string): number {
  let h = 0;
  for (const c of texte ?? '') h = (h * 31 + c.charCodeAt(0)) >>> 0;
  return h % 360;
}

export function expediteur(
  n: { auteurNom?: string | null; auteurAuthId?: number | null; source: string; sourceLabel?: string },
  monAuthId?: number | null,
): ExpediteurNotification {
  const nom = (n.auteurNom ?? '').trim();
  if (nom) {
    const moi = monAuthId != null && monAuthId > 0 && n.auteurAuthId === monAuthId;
    return { nom: moi ? 'Vous' : nom, initiales: initiales(nom), teinte: teinteDe(nom) };
  }
  const module = n.sourceLabel || libelleSource(n.source);
  return { nom: module, initiales: null, teinte: teinteDe(n.source) };
}

/** Clé de contenu : la même notification reçue en direct puis rechargée ne s'affiche qu'une fois. */
export function cleContenu(n: { source: string; title: string; body: string }): string {
  return `${n.source}|${(n.title ?? '').trim()}|${(n.body ?? '').trim()}`;
}
