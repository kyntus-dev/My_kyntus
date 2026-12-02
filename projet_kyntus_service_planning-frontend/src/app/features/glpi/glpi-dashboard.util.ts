import type { GlpiFiltres, GlpiTableau, GlpiTechnicien, PasGlpi } from './glpi-dashboard.models';

/**
 * Dashboard GLPI — fonctions pures (aucun appel, aucun calcul métier : les chiffres viennent du serveur,
 * qui applique les règles validées). Ici : filtres, libellés, formats et mise en forme des graphiques.
 */

export type PeriodeRapide = 'aujourdhui' | 'hier' | '7j' | '30j' | 'mois' | 'mois-precedent' | '90j' | 'annee';

export const PERIODES_RAPIDES: readonly { cle: PeriodeRapide; libelle: string }[] = [
  { cle: 'aujourdhui', libelle: 'Aujourd’hui' },
  { cle: 'hier', libelle: 'Hier' },
  { cle: '7j', libelle: '7 jours' },
  { cle: '30j', libelle: '30 jours' },
  { cle: 'mois', libelle: 'Ce mois' },
  { cle: 'mois-precedent', libelle: 'Mois précédent' },
  { cle: '90j', libelle: '90 jours' },
  { cle: 'annee', libelle: 'Cette année' },
];

export function isoJour(d: Date): string {
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`;
}

/** Bornes incluses d'une période rapide, à partir du jour donné (local). */
export function bornesPeriode(cle: PeriodeRapide, aujourdhui: Date): { debut: string; fin: string } {
  const j = new Date(aujourdhui.getFullYear(), aujourdhui.getMonth(), aujourdhui.getDate());
  const moins = (n: number) => new Date(j.getFullYear(), j.getMonth(), j.getDate() - n);
  switch (cle) {
    case 'aujourdhui': return { debut: isoJour(j), fin: isoJour(j) };
    case 'hier': return { debut: isoJour(moins(1)), fin: isoJour(moins(1)) };
    case '7j': return { debut: isoJour(moins(6)), fin: isoJour(j) };
    case '30j': return { debut: isoJour(moins(29)), fin: isoJour(j) };
    case '90j': return { debut: isoJour(moins(89)), fin: isoJour(j) };
    case 'mois': return { debut: isoJour(new Date(j.getFullYear(), j.getMonth(), 1)), fin: isoJour(j) };
    case 'mois-precedent':
      return {
        debut: isoJour(new Date(j.getFullYear(), j.getMonth() - 1, 1)),
        fin: isoJour(new Date(j.getFullYear(), j.getMonth(), 0)),
      };
    case 'annee': return { debut: isoJour(new Date(j.getFullYear(), 0, 1)), fin: isoJour(j) };
  }
}

export function filtresParDefaut(aujourdhui: Date): GlpiFiltres {
  return { ...bornesPeriode('30j', aujourdhui), etage: null, type: null, statut: null, categorie: null, technicien: null };
}

/** Paramètres de requête : seuls les filtres renseignés sont envoyés. */
export function parametres(f: GlpiFiltres, segment?: string): Record<string, string> {
  const p: Record<string, string> = { debut: f.debut, fin: f.fin };
  if (f.etage) p['etage'] = f.etage;
  if (f.type) p['type'] = String(f.type);
  if (f.statut) p['statut'] = f.statut;
  if (f.categorie != null) p['categorie'] = String(f.categorie);
  if (f.technicien != null) p['technicien'] = String(f.technicien);
  if (segment) p['segment'] = segment;
  return p;
}

/** Nombre de filtres actifs en plus de la période. */
export function nombreFiltres(f: GlpiFiltres): number {
  return [f.etage, f.type, f.statut, f.categorie, f.technicien].filter((v) => v !== null && v !== undefined).length;
}

export function formatNombre(n: number | null | undefined): string {
  if (n === null || n === undefined) return '—';
  return new Intl.NumberFormat('fr-FR').format(n);
}

/** Durée en jours : « 1,5 j » ; moins d'un jour en heures : « 6 h ». */
export function formatDuree(jours: number | null | undefined): string {
  if (jours === null || jours === undefined) return '—';
  if (jours < 1) return `${Math.round(jours * 24)} h`;
  return `${new Intl.NumberFormat('fr-FR', { maximumFractionDigits: 1 }).format(jours)} j`;
}

export function formatDate(iso: string | null | undefined, avecHeure = false): string {
  if (!iso) return '—';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return '—';
  return d.toLocaleString('fr-FR', avecHeure
    ? { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' }
    : { day: '2-digit', month: '2-digit', year: 'numeric' });
}

export function formatPeriode(debut: string, fin: string): string {
  return debut === fin ? `le ${formatDate(debut)}` : `du ${formatDate(debut)} au ${formatDate(fin)}`;
}

/** Nom du pas affiché sous la courbe. */
export function nomPas(pas: PasGlpi): string {
  return { heure: 'heure', jour: 'jour', semaine: 'semaine', mois: 'mois' }[pas];
}

/** Libellé d'un pas de courbe (heure, jour, semaine, mois). */
export function libellePas(debut: string, pas: PasGlpi): string {
  if (pas === 'heure') return `${debut.slice(11, 13)}h`;
  const [a, m, j] = debut.slice(0, 10).split('-').map(Number);
  const d = new Date(a, m - 1, j);
  if (pas === 'mois') return d.toLocaleDateString('fr-FR', { month: 'short', year: '2-digit' });
  if (pas === 'semaine') return `sem. ${d.toLocaleDateString('fr-FR', { day: '2-digit', month: '2-digit' })}`;
  return d.toLocaleDateString('fr-FR', { day: '2-digit', month: '2-digit' });
}

/** Titre du panneau de détail pour un segment cliqué. */
export function titreSegment(segment: string, t: GlpiTableau | null): string {
  const [genre, cle, mode] = segment.split(':');
  const fixes: Record<string, string> = {
    'non-resolus': 'Tickets non résolus',
    'en-cours': 'Tickets en cours',
    'en-attente': 'Tickets en attente',
    resolus: 'Tickets résolus sur la période',
    'resolus-non-clos': 'Résolus, pas encore clos',
    clos: 'Tickets clôturés sur la période',
    incidents: 'Incidents créés sur la période',
    demandes: 'Demandes créées sur la période',
    crees: 'Tickets créés sur la période',
  };
  if (fixes[genre]) return fixes[genre];
  if (genre === 'etage') return `Tickets — ${t?.parEtage.find((e) => e.cle === cle)?.libelle ?? cle}`;
  if (genre === 'statut') return `Tickets — ${t?.parStatut.find((e) => e.cle === cle)?.libelle ?? cle}`;
  if (genre === 'categorie') {
    const lib = cle === '0' ? 'Sans catégorie' : t?.categoriesIncidents.categories.find((c) => String(c.id) === cle)?.libelle ?? cle;
    return `Incidents — ${lib}`;
  }
  if (genre === 'technicien') {
    const nom = t?.supportIt.find((x) => String(x.id) === cle)?.nom ?? `Technicien ${cle}`;
    const quoi = mode === 'resolus' ? 'résolus' : mode === 'clos' ? 'clôturés' : 'résolus ou clôturés';
    return `${nom} — tickets ${quoi}`;
  }
  return 'Tickets';
}

/** Les cartes indicateurs, dans l'ordre d'affichage ; « à l'instant » = stock, sans période. */
export interface CarteKpi {
  cle: string;
  libelle: string;
  valeur: string;
  aide: string;
  ton: 'neutre' | 'info' | 'warn' | 'ok' | 'bad';
  segment: string | null;
}

export function cartesKpi(t: GlpiTableau): CarteKpi[] {
  const k = t.kpis;
  return [
    { cle: 'non-resolus', libelle: 'Non résolus', valeur: formatNombre(k.nonResolus), aide: "À l'instant · Nouveau, En cours, En attente", ton: 'bad', segment: 'non-resolus' },
    { cle: 'en-cours', libelle: 'En cours', valeur: formatNombre(k.enCours), aide: "À l'instant · attribués ou planifiés", ton: 'info', segment: 'en-cours' },
    { cle: 'en-attente', libelle: 'En attente', valeur: formatNombre(k.enAttente), aide: "À l'instant", ton: 'warn', segment: 'en-attente' },
    { cle: 'resolus', libelle: 'Résolus', valeur: formatNombre(k.resolus), aide: `Sur la période · dont ${formatNombre(k.resolusNonClos)} pas encore clos (à l'instant)`, ton: 'ok', segment: 'resolus' },
    { cle: 'clos', libelle: 'Clôturés', valeur: formatNombre(k.clos), aide: 'Sur la période', ton: 'ok', segment: 'clos' },
    { cle: 'duree', libelle: 'Durée de résolution', valeur: formatDuree(k.dureeMoyenneJours), aide: `Moyenne · médiane ${formatDuree(k.dureeMedianeJours)}`, ton: 'neutre', segment: 'resolus' },
    { cle: 'incidents', libelle: 'Incidents', valeur: formatNombre(k.incidents), aide: 'Créés sur la période', ton: 'neutre', segment: 'incidents' },
    { cle: 'demandes', libelle: 'Demandes', valeur: formatNombre(k.demandes), aide: 'Créées sur la période', ton: 'neutre', segment: 'demandes' },
  ];
}

/** Classement Support IT selon le mode choisi (résolus, clôturés ou les deux, tickets uniques). */
export function classementSupport(liste: readonly GlpiTechnicien[], mode: 'resolus' | 'clos' | 'tous'): GlpiTechnicien[] {
  return [...liste].sort((a, b) => b[mode] - a[mode] || a.nom.localeCompare(b.nom, 'fr'));
}

/** Données lues il y a combien de temps (pour le bandeau « actualisé il y a … »). */
export function fraicheur(luLe: string | null, maintenant: Date): string {
  if (!luLe) return 'jamais lues';
  const sec = Math.max(0, Math.round((maintenant.getTime() - new Date(luLe).getTime()) / 1000));
  if (sec < 10) return "à l'instant";
  if (sec < 60) return `il y a ${sec} s`;
  const min = Math.round(sec / 60);
  if (min < 60) return `il y a ${min} min`;
  const h = Math.floor(min / 60);
  return h < 24 ? `il y a ${h} h` : `le ${formatDate(luLe, true)}`;
}

/** Lien « ouvrir dans GLPI » (si l'adresse web de GLPI est configurée côté serveur). */
export function lienGlpi(urlWeb: string | null | undefined, id: number): string | null {
  if (!urlWeb) return null;
  return `${urlWeb.replace(/\/+$/, '')}/front/ticket.form.php?id=${id}`;
}

// ── v93d — alertes mail ──

/** Une valeur par ligne (ou séparées par , ou ;), espaces retirés, sans doublon (majuscules ignorées). */
export function lignes(texte: string): string[] {
  const vus = new Set<string>();
  const out: string[] = [];
  for (const brut of (texte ?? '').split(/[\n,;]+/)) {
    const v = brut.trim();
    if (!v || vus.has(v.toLowerCase())) continue;
    vus.add(v.toLowerCase());
    out.push(v);
  }
  return out;
}

const ADRESSE = /^[^\s@<>(),;:"]+@[^\s@<>(),;:"]+\.[^\s@<>(),;:"]+$/;

/** Première adresse mal écrite, ou null si toutes sont valides. */
export function adresseInvalide(adresses: string[]): string | null {
  return adresses.find((a) => !ADRESSE.test(a)) ?? null;
}
