/**
 * v49 — Import d'employés depuis le fichier RH (liaisons HTEL).
 *
 * Le fichier type comporte : Nom, Prénom(s), CIN / Pièce, Date de naissance, Situation familiale,
 * Nombre d'enfants, Adresse, Email (personnel), Téléphone. « Non renseigné » vaut vide.
 * L'adresse de connexion (mail interne) n'est pas dans ce fichier : les employés sont créés sans,
 * puis les adresses s'importent depuis Utilisateurs › Mails internes (v47).
 *
 * v52 — Lecture tolérante : tout fichier est accepté et seules les colonnes utiles sont lues
 * (voir `lecture-tolerante.util.ts`).
 *
 * v114 — Fichier « agents en formation » : colonnes « Formation » (Oui / Non), « Type de formation »
 * (contractuelle / non contractuelle) et « Date de début de formation ». La fin prévue vaut le début
 * + 1 mois. Les dates écrites mois/jour/année (« 11/18/2026 ») sont reconnues colonne par colonne.
 */

import {
  cleEntete,
  colonneParContenu,
  ressembleEmail,
  ressembleNom,
  trouverEntete,
} from './lecture-tolerante.util';
import {
  TYPE_FORMATION_CONTRACTUEL,
  TYPE_FORMATION_NON_CONTRACTUEL,
  TypeFormation,
} from '../../../core/hr/type-formation.util';

export interface LigneImportEmploye {
  numero: number;
  nom: string;
  prenom: string;
  cin: string;
  dateNaissance: string;
  situationFamiliale: string;
  nombreEnfants: number | null;
  adresse: string;
  emailPersonnel: string;
  telephone: string;
  /**
   * v114 — Formation lue dans le fichier : `null` = non indiquée (la case « Tous en formation »
   * s'applique). Type et dates ne valent que pour une ligne en formation.
   */
  enFormation?: boolean | null;
  typeFormation?: TypeFormation | null;
  /** AAAA-MM-JJ, vide si absente. */
  dateDebutFormation?: string;
  /** AAAA-MM-JJ : celle du fichier, sinon début + 1 mois. */
  dateFinFormationPrevue?: string;
  /** v52 — Ligne reprise alors qu'elle pourrait être l'en-tête du fichier : non cochée d'office. */
  suspecteEntete?: boolean;
  /**
   * v66 — Valeurs présentes dans le fichier mais non reconnues (date illisible, situation familiale
   * inconnue, e-mail invalide…) : signalées, jamais appliquées.
   */
  anomalies?: string[];
}

export interface LectureFichierEmployes {
  lignes: LigneImportEmploye[];
  erreur: string | null;
  ignorees: number;
  /** v52 — Ce qui a été déduit du fichier (information : l'import n'est pas bloqué). */
  avertissement: string | null;
  /** v52 — Lignes écartées, avec la raison (10 au plus). */
  details: string[];
}

const VIDES = ['', '-', '—', 'non renseigne', 'non renseignee', 'n/a', 'na', 'néant', 'neant', 'null'];

const ENTETES: Record<keyof Omit<LigneImportEmploye, 'numero' | 'suspecteEntete' | 'anomalies'>, string[]> = {
  nom: ['nom', 'last name', 'lastname', 'nom de famille'],
  prenom: ['prenom', 'prenom(s)', 'prenoms', 'first name', 'firstname'],
  cin: ['cin', 'cin / piece', 'cin/piece', 'piece', 'cni', 'carte identite', 'cin / pièce'],
  dateNaissance: ['date de naissance', 'naissance', 'date naissance', 'birth date'],
  situationFamiliale: ['situation familiale', 'situation', 'etat civil'],
  nombreEnfants: ["nombre d'enfants", 'nombre enfants', 'enfants'],
  adresse: ['adresse', 'adresse postale', 'address'],
  emailPersonnel: ['email', 'e-mail', 'email personnel', 'mail personnel', 'mail'],
  telephone: ['telephone', 'tel', 'gsm', 'portable', 'numero de telephone'],
  // v114 — fichier « agents en formation ».
  enFormation: ['formation', 'en formation', 'agent en formation'],
  typeFormation: ['type de formation', 'type formation'],
  dateDebutFormation: [
    'date de debut de formation', 'date debut de formation', 'date de debut formation',
    'date debut formation', 'debut de formation', 'debut formation',
  ],
  dateFinFormationPrevue: [
    'date de fin prevue', 'date fin prevue', 'date de fin de formation', 'date fin de formation',
    'date fin formation', 'fin de formation', 'fin formation prevue', 'fin formation',
  ],
};

/** En-têtes qui portent le nom et le prénom dans la même colonne. */
const ENTETES_NOM_COMPLET = [
  'nom complet', 'nom et prenom', 'nom prenom', 'prenom et nom', 'collaborateur',
  'technicien', 'agent', 'employe', 'salarie', 'full name', 'name',
];

const cle = cleEntete;

/** Texte d'une cellule : « Non renseigné » et variantes valent vide. */
export function cellule(value: unknown): string {
  if (value === null || value === undefined) return '';
  if (value instanceof Date) return isoDate(value);
  if (typeof value === 'object') {
    const o = value as { text?: unknown; result?: unknown; richText?: { text: string }[] };
    if (Array.isArray(o.richText)) return cellule(o.richText.map((r) => r.text).join(''));
    if (typeof o.text === 'string') return cellule(o.text);
    if (o.result !== undefined) return cellule(o.result);
    return '';
  }
  const texte = String(value).trim();
  return VIDES.includes(cle(texte)) ? '' : texte;
}

function isoDate(d: Date): string {
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}

/**
 * v66 — Date AAAA-MM-JJ seulement si elle existe : « 31/31/1990 » ou « 30/02/1990 » étaient
 * transmis tels quels (« 1990-31-31 ») et faisaient échouer tout l'import côté serveur.
 */
function dateExistante(annee: number, mois: number, jour: number): string {
  const d = new Date(Date.UTC(annee, mois - 1, jour));
  if (d.getUTCFullYear() !== annee || d.getUTCMonth() !== mois - 1 || d.getUTCDate() !== jour) return '';
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${annee}-${pad(mois)}-${pad(jour)}`;
}

/**
 * v114 — Ordre des dates écrites en texte d'une colonne : « jm » (jour/mois, usage français) ou
 * « mj » (mois/jour, Excel américain : « 11/18/2026 »). La colonne n'est lue mois/jour que si
 * le fichier le prouve : au moins une date dont le 2ᵉ nombre dépasse 12, et aucune dont le 1ᵉʳ
 * le dépasse. Sans preuve, l'usage français est gardé (comportement antérieur).
 */
export type OrdreDates = 'jm' | 'mj';

export function ordreDates(valeurs: unknown[]): OrdreDates {
  let preuveMj = false;
  for (const v of valeurs) {
    if (v instanceof Date) continue;
    const m = cellule(v).match(/^(\d{1,2})[/.-](\d{1,2})[/.-](\d{4})/);
    if (!m) continue;
    if (+m[1] > 12) return 'jm';
    if (+m[2] > 12) preuveMj = true;
  }
  return preuveMj ? 'mj' : 'jm';
}

/** Date au format AAAA-MM-JJ depuis une date Excel, « 03/11/2004 » ou « 2004-11-03 00:00:00 ». */
export function dateIso(value: unknown, ordre: OrdreDates = 'jm'): string {
  if (value instanceof Date) return isoDate(value);
  const texte = cellule(value);
  if (!texte) return '';
  const iso = texte.match(/^(\d{4})-(\d{2})-(\d{2})/);
  if (iso) return dateExistante(+iso[1], +iso[2], +iso[3]);
  const fr = texte.match(/^(\d{1,2})[/.-](\d{1,2})[/.-](\d{4})/);
  if (fr) return ordre === 'mj' ? dateExistante(+fr[3], +fr[1], +fr[2]) : dateExistante(+fr[3], +fr[2], +fr[1]);
  // Numéro de série Excel (jours depuis le 30/12/1899).
  const serie = Number(texte);
  if (Number.isFinite(serie) && serie > 20000 && serie < 60000) {
    return isoDate(new Date(Date.UTC(1899, 11, 30) + serie * 86400000));
  }
  return '';
}

/** Téléphone marocain : le 0 initial perdu par Excel est remis. */
export function telephoneFr(value: unknown): string {
  const brut = cellule(value).replace(/[\s.\-()]/g, '');
  if (!brut) return '';
  if (/^\+?\d{6,15}$/.test(brut)) {
    return /^[5-7]\d{8}$/.test(brut) ? `0${brut}` : brut;
  }
  return brut;
}

/** v114 — « Formation » : Oui / Non (et variantes) ; `null` si vide ou non reconnu. */
export function ouiNon(value: unknown): boolean | null {
  const k = cle(cellule(value));
  if (!k) return null;
  if (['oui', 'o', 'yes', 'y', 'true', 'vrai', '1', 'x', 'en formation'].includes(k)) return true;
  if (['non', 'n', 'no', 'false', 'faux', '0'].includes(k)) return false;
  return null;
}

/**
 * v114 — « Type de formation » du fichier → valeur de la fiche. Accepte « formation non
 * contractuelle », « Non contractuel », « hors contrat », « contractuelle »… ; `null` sinon.
 */
export function typeFormationFichier(value: unknown): TypeFormation | null {
  const k = cle(cellule(value)).replace(/-/g, ' ');
  if (!k) return null;
  if (/\bnon\s*contract/.test(k) || /\bhors\s*contrat/.test(k)) return TYPE_FORMATION_NON_CONTRACTUEL;
  if (/contract|\bcontrat\b/.test(k)) return TYPE_FORMATION_CONTRACTUEL;
  return null;
}

/** v114 — Fin de formation prévue : un mois après le début (31/01 → dernier jour de février). */
export function finFormationPrevue(debutIso: string): string {
  const m = debutIso.match(/^(\d{4})-(\d{2})-(\d{2})$/);
  if (!m) return '';
  const annee = +m[1];
  const mois = +m[2] + 1;
  const a = mois > 12 ? annee + 1 : annee;
  const mm = mois > 12 ? 1 : mois;
  const dernier = new Date(Date.UTC(a, mm, 0)).getUTCDate();
  return dateExistante(a, mm, Math.min(+m[3], dernier));
}

/** Situation familiale du fichier → code de la fiche (CELIBATAIRE, MARIE, DIVORCE, VEUF). */
export function situationFamiliale(value: unknown): string {
  const k = cle(cellule(value));
  if (!k) return '';
  if (k.startsWith('celib')) return 'CELIBATAIRE';
  if (k.startsWith('marie')) return 'MARIE';
  if (k.startsWith('divorce')) return 'DIVORCE';
  if (k.startsWith('veu')) return 'VEUF';
  return '';
}

/** v66 — Forme d'une adresse e-mail (même contrôle que le serveur). */
export function emailValide(value: string): boolean {
  return /^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(value.trim());
}

/**
 * v66 — Valeurs non reconnues d'une ligne : la cellule est remplie mais sa valeur ne peut pas être
 * lue. Elles étaient jusqu'ici ignorées sans rien dire.
 */
export function anomaliesLigne(brut: {
  naissance: unknown;
  situation: unknown;
  enfants: unknown;
  email: unknown;
  /** v114 — colonnes du fichier « agents en formation » (facultatives). */
  formation?: unknown;
  typeFormation?: unknown;
  debutFormation?: unknown;
  ordreNaissance?: OrdreDates;
  ordreDebutFormation?: OrdreDates;
}): string[] {
  const out: string[] = [];
  const naissance = cellule(brut.naissance);
  if (naissance && !dateIso(brut.naissance, brut.ordreNaissance)) out.push(`Date de naissance « ${naissance} » illisible`);
  const situation = cellule(brut.situation);
  if (situation && !situationFamiliale(brut.situation)) out.push(`Situation familiale « ${situation} » non reconnue`);
  const enfants = cellule(brut.enfants);
  if (enfants && nombreEnfants(brut.enfants) === null) out.push(`Nombre d'enfants « ${enfants} » illisible`);
  const email = cellule(brut.email);
  if (email && !emailValide(email)) out.push(`E-mail « ${email} » invalide`);
  const formation = cellule(brut.formation);
  if (formation && ouiNon(brut.formation) === null) out.push(`Formation « ${formation} » non reconnue (Oui / Non)`);
  const type = cellule(brut.typeFormation);
  if (type && !typeFormationFichier(brut.typeFormation)) out.push(`Type de formation « ${type} » non reconnu`);
  const debut = cellule(brut.debutFormation);
  if (debut && !dateIso(brut.debutFormation, brut.ordreDebutFormation)) {
    out.push(`Date de début de formation « ${debut} » illisible`);
  }
  return out;
}

export function nombreEnfants(value: unknown): number | null {
  const texte = cellule(value);
  if (!texte) return null;
  const n = Number(texte.replace(',', '.'));
  return Number.isFinite(n) && n >= 0 ? Math.trunc(n) : null;
}

const trouverColonne = trouverEntete;

/** Première ligne qui ressemble à un en-tête : un libellé de nom ou de prénom reconnu. */
function indexEntete(matrice: unknown[][]): number {
  for (let i = 0; i < Math.min(matrice.length, 15); i++) {
    const entetes = (matrice[i] ?? []).map(cle);
    if (
      trouverColonne(entetes, ENTETES.nom) >= 0 ||
      trouverColonne(entetes, ENTETES.prenom) >= 0 ||
      trouverColonne(entetes, ENTETES_NOM_COMPLET) >= 0
    ) {
      return i;
    }
  }
  return -1;
}

/**
 * Sépare un nom complet. Le mot entièrement en majuscules est pris pour le nom de famille
 * (usage des fichiers RH : « BELHADI Mohammed Amine ») ; à défaut, le premier mot.
 */
export function separerNomComplet(valeur: unknown): { nom: string; prenom: string } {
  const mots = cellule(valeur).split(/\s+/).filter(Boolean);
  if (mots.length === 0) return { nom: '', prenom: '' };
  if (mots.length === 1) return { nom: mots[0], prenom: '' };
  const majuscules = mots.filter((m) => m.length > 1 && m === m.toUpperCase() && /\p{L}/u.test(m));
  if (majuscules.length === 1) {
    const nom = majuscules[0];
    return { nom, prenom: mots.filter((m) => m !== nom).join(' ') };
  }
  return { nom: mots[0], prenom: mots.slice(1).join(' ') };
}

/**
 * Lit la matrice du fichier.
 *
 * v52 — **Rien ne bloque l'import.** Tout fichier est accepté : les colonnes utiles sont reconnues
 * par leur en-tête, puis — à défaut — déduites du contenu (colonnes de texte pour les noms, « @ »
 * pour l'e-mail) ; les colonnes en trop sont ignorées. Une colonne « Nom complet » (ou une seule
 * colonne de nom) est séparée automatiquement. Seul le couple nom + prénom est nécessaire pour
 * créer une fiche : les lignes incomplètes sont listées, le reste s'importe.
 */
export function lireMatriceEmployes(matrice: unknown[][]): LectureFichierEmployes {
  const entete = indexEntete(matrice);
  const entetes = entete >= 0 ? (matrice[entete] ?? []).map(cle) : [];
  const debut = entete + 1;
  const notes: string[] = [];
  // v66 — Une colonne déjà attribuée (nom, prénom…) ne sert jamais à un autre champ : un intitulé court
  // comme « Nom » était pris pour « Nombre d'enfants » quand le fichier n'avait pas cette colonne.
  const prises = new Set<number>();
  const col = (champ: keyof typeof ENTETES) => {
    if (entete < 0) return -1;
    const exact = entetes.findIndex((e, i) => !prises.has(i) && ENTETES[champ].includes(e));
    const i = exact >= 0 ? exact : trouverColonne(entetes, ENTETES[champ]);
    if (i < 0 || prises.has(i)) return -1;
    prises.add(i);
    return i;
  };

  let iNom = col('nom');
  let iPrenom = col('prenom');
  const iComplet = entete >= 0 ? trouverColonne(entetes, ENTETES_NOM_COMPLET) : -1;
  if (iNom < 0 && iComplet >= 0) iNom = iComplet;

  if (iNom < 0) {
    // Deux cellules au moins : une colonne ne se déduit pas d'un seul libellé d'en-tête.
    const minimum = matrice.length - debut >= 3 ? 2 : 1;
    iNom = colonneParContenu(matrice, debut, ressembleNom, [], minimum);
    if (iNom >= 0) {
      notes.push('aucun en-tête reconnu : les colonnes ont été déduites du contenu et la première '
        + 'ligne est reprise comme une donnée (décochez-la si c’est un en-tête)');
      if (iPrenom < 0) iPrenom = colonneParContenu(matrice, debut, ressembleNom, [iNom], minimum);
    }
  }
  if (iNom < 0) {
    return {
      lignes: [],
      erreur: "Aucun nom exploitable dans ce fichier : vérifiez qu'une colonne contient les noms "
        + "(n'importe quel en-tête est accepté).",
      ignorees: 0,
      avertissement: null,
      details: [],
    };
  }

  if (iNom >= 0) prises.add(iNom);
  if (iPrenom >= 0) prises.add(iPrenom);

  // Une seule colonne de nom : elle contient le nom complet, on la sépare.
  const separer = iPrenom < 0 || iPrenom === iNom;
  if (separer) notes.push('nom et prénom séparés automatiquement — vérifiez l’aperçu');

  const iCin = col('cin');
  const iNaissance = col('dateNaissance');
  const iSituation = col('situationFamiliale');
  const iEnfants = col('nombreEnfants');
  const iAdresse = col('adresse');
  let iEmail = col('emailPersonnel');
  const iTel = col('telephone');
  if (iEmail < 0) iEmail = colonneParContenu(matrice, debut, ressembleEmail, [iNom, iPrenom]);
  // v114 — Colonnes de formation, attribuées après les autres (les colonnes existantes ne changent pas)
  // et du plus précis au plus général : « Formation » seul ne prend pas « Type de formation ».
  const iTypeFormation = col('typeFormation');
  const iDebutFormation = col('dateDebutFormation');
  const iFinFormation = col('dateFinFormationPrevue');
  const iFormation = col('enFormation');

  const colonne = (c: number) => (c < 0 ? [] : matrice.slice(Math.max(debut, 0)).map((r) => (r ?? [])[c]));
  const ordreNaissance = ordreDates(colonne(iNaissance));
  const ordreDebut = ordreDates(colonne(iDebutFormation));
  const ordreFin = ordreDates(colonne(iFinFormation));
  const colonnesFormation = [iTypeFormation, iDebutFormation, iFinFormation, iFormation].some((c) => c >= 0);

  const lignes: LigneImportEmploye[] = [];
  const details: string[] = [];
  let ignorees = 0;
  const vu = (r: unknown[], i: number) => (i >= 0 ? r[i] : undefined);

  for (let i = Math.max(debut, 0); i < matrice.length; i++) {
    const r = matrice[i] ?? [];
    const brutNom = cellule(vu(r, iNom));
    const brutPrenom = separer ? '' : cellule(vu(r, iPrenom));
    const { nom, prenom } = separer ? separerNomComplet(brutNom) : { nom: brutNom, prenom: brutPrenom };
    if (!nom && !prenom) continue;
    if (!nom || !prenom) {
      ignorees++;
      if (details.length < 10) {
        details.push(`ligne ${i + 1} : ${nom || prenom} — ${nom ? 'prénom' : 'nom'} manquant`);
      }
      continue;
    }
    const anomalies = anomaliesLigne({
      naissance: vu(r, iNaissance),
      situation: vu(r, iSituation),
      enfants: vu(r, iEnfants),
      email: vu(r, iEmail),
      formation: vu(r, iFormation),
      typeFormation: vu(r, iTypeFormation),
      debutFormation: vu(r, iDebutFormation),
      ordreNaissance,
      ordreDebutFormation: ordreDebut,
    });
    const email = cellule(vu(r, iEmail));
    const formation = formationLigne(
      ouiNon(vu(r, iFormation)),
      typeFormationFichier(vu(r, iTypeFormation)),
      dateIso(vu(r, iDebutFormation), ordreDebut),
      dateIso(vu(r, iFinFormation), ordreFin),
    );
    lignes.push({
      numero: i + 1,
      nom,
      prenom,
      suspecteEntete: entete < 0 && i === 0 ? true : undefined,
      cin: cellule(vu(r, iCin)),
      dateNaissance: dateIso(vu(r, iNaissance), ordreNaissance),
      situationFamiliale: situationFamiliale(vu(r, iSituation)),
      nombreEnfants: nombreEnfants(vu(r, iEnfants)),
      adresse: cellule(vu(r, iAdresse)),
      // v66 : un e-mail invalide n'est pas envoyé (il est signalé dans les anomalies de la ligne).
      emailPersonnel: email && emailValide(email) ? email : '',
      telephone: telephoneFr(vu(r, iTel)),
      // Un fichier sans colonne de formation donne des lignes identiques à avant (v114).
      ...(colonnesFormation ? formation : {}),
      anomalies: anomalies.length ? anomalies : undefined,
    });
  }

  if (lignes.length === 0) {
    return {
      lignes: [],
      erreur: 'Aucune ligne complète (nom et prénom) dans ce fichier.',
      ignorees,
      avertissement: null,
      details,
    };
  }

  return {
    lignes,
    erreur: null,
    ignorees,
    avertissement: notes.length > 0 ? `${notes.join(' ; ')}.` : null,
    details,
  };
}

/**
 * v114 — Formation d'une ligne : la case « Formation » décide ; sans elle, un type ou une date de
 * début renseignés valent « en formation ». Rien d'indiqué → `null` (le lot s'applique).
 */
export function formationLigne(
  case_: boolean | null,
  type: TypeFormation | null,
  debut: string,
  fin: string,
): Pick<LigneImportEmploye, 'enFormation' | 'typeFormation' | 'dateDebutFormation' | 'dateFinFormationPrevue'> {
  const enFormation = case_ ?? (type || debut ? true : null);
  if (enFormation !== true) return { enFormation, typeFormation: null, dateDebutFormation: '', dateFinFormationPrevue: '' };
  return {
    enFormation,
    typeFormation: type,
    dateDebutFormation: debut,
    dateFinFormationPrevue: fin || (debut ? finFormationPrevue(debut) : ''),
  };
}

/** Clé de comparaison d'un nom complet (ordre indifférent). */
export function cleNom(nom: string, prenom: string): string {
  return [cle(nom), cle(prenom)]
    .join(' ')
    .split(' ')
    .filter(Boolean)
    .sort()
    .join(' ');
}
