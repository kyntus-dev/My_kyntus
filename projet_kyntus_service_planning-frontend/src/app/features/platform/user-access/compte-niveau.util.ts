import { PLATFORM_SCOPES, type PlatformScope } from '../../../core/platform-access/platform-capability.catalog';
import type { EtatException, UserAccessScreenDto, VerbeAcces } from '../../../core/platform-access/user-access-api.service';
import { action, effectif } from './user-access.util';
import type { Niveau } from '../pages/role-access.util';

/**
 * v190 — « Accès par compte » avec les mêmes réglages que « Accès par rôle » : niveau (Aucun, Consulter,
 * Modifier, Valider), interrupteur « Configurer » et périmètre.
 *
 * Règle : le compte garde les droits de son rôle ; on ne peut qu'en ajouter. Un niveau plus bas que celui du
 * rôle n'est pas proposé. Les retraits déjà enregistrés restent tels quels (« rétablir le rôle » les annule).
 */

const RANG: Record<Niveau, number> = { Aucun: 0, View: 1, Act: 2, Validate: 3 };
const VERBES_NIVEAU: readonly Exclude<Niveau, 'Aucun'>[] = ['View', 'Act', 'Validate'];

const verbeDe = (e: UserAccessScreenDto, v: VerbeAcces) => e.verbs.find((x) => x.verb === v) ?? null;
const etatDe = (e: UserAccessScreenDto, etats: ReadonlyMap<string, EtatException>, v: VerbeAcces): EtatException =>
  etats.get(action(e.id, v)) ?? 'herite';

/** Niveaux proposés par la rubrique (Aucun et Consulter toujours). */
export function niveauxCompte(e: UserAccessScreenDto): Niveau[] {
  return ['Aucun', ...VERBES_NIVEAU.filter((v) => !!verbeDe(e, v))];
}

/** Niveau donné par le rôle seul. */
export function niveauRole(e: UserAccessScreenDto): Niveau {
  let n: Niveau = 'Aucun';
  for (const v of VERBES_NIVEAU) if (verbeDe(e, v)?.role) n = v;
  return n;
}

/** Niveau effectif du compte (rôle + ajouts − retraits enregistrés). */
export function niveauCompte(e: UserAccessScreenDto, etats: ReadonlyMap<string, EtatException>): Niveau {
  let n: Niveau = 'Aucun';
  for (const v of VERBES_NIVEAU) {
    const d = verbeDe(e, v);
    if (d && effectif(d.role, etatDe(e, etats, v))) n = v;
  }
  // Sans « Consulter », la rubrique est fermée.
  const vue = verbeDe(e, 'View');
  return vue && effectif(vue.role, etatDe(e, etats, 'View')) ? n : 'Aucun';
}

/** Un niveau plus bas que celui du rôle n'est pas proposé (le compte garde les droits de son rôle). */
export function niveauPossible(e: UserAccessScreenDto, niveau: Niveau): boolean {
  return RANG[niveau] >= RANG[niveauRole(e)];
}

/**
 * Pose le niveau voulu : les verbes du rôle restent (un retrait enregistré est levé si le niveau le couvre) ;
 * les verbes au-dessus du rôle jusqu'au niveau sont accordés au compte, les autres reviennent au rôle.
 */
export function choisirNiveau(
  e: UserAccessScreenDto,
  etats: ReadonlyMap<string, EtatException>,
  niveau: Niveau,
): Map<string, EtatException> {
  const out = new Map(etats);
  if (!niveauPossible(e, niveau)) return out;
  for (const v of VERBES_NIVEAU) {
    const d = verbeDe(e, v);
    if (!d) continue;
    const voulu = RANG[v] <= RANG[niveau];
    const cle = action(e.id, v);
    if (d.role) {
      if (voulu && out.get(cle) === 'retire') out.set(cle, 'herite');
    } else {
      out.set(cle, voulu ? 'accorde' : 'herite');
    }
  }
  // « Configurer » sans « Consulter » n'a pas de sens : l'ajout tombe avec la rubrique.
  if (niveau === 'Aucun' && out.get(action(e.id, 'Configure')) === 'accorde') out.set(action(e.id, 'Configure'), 'herite');
  return out;
}

export function configurable(e: UserAccessScreenDto): boolean {
  return !!verbeDe(e, 'Configure');
}

export function configurerOuvert(e: UserAccessScreenDto, etats: ReadonlyMap<string, EtatException>): boolean {
  const d = verbeDe(e, 'Configure');
  return !!d && effectif(d.role, etatDe(e, etats, 'Configure'));
}

/** « Configurer » donné par le rôle : on n'y touche pas. */
export function configurerDuRole(e: UserAccessScreenDto): boolean {
  return !!verbeDe(e, 'Configure')?.role;
}

/** Ajoute ou enlève « Configurer » pour le compte ; l'ajouter ouvre aussi « Consulter ». */
export function basculerConfigurer(
  e: UserAccessScreenDto,
  etats: ReadonlyMap<string, EtatException>,
): Map<string, EtatException> {
  const out = new Map(etats);
  const d = verbeDe(e, 'Configure');
  if (!d || d.role) {
    // Un retrait enregistré sur « Configurer » se lève ici.
    if (d && out.get(action(e.id, 'Configure')) === 'retire') out.set(action(e.id, 'Configure'), 'herite');
    return out;
  }
  const cle = action(e.id, 'Configure');
  const ajoute = out.get(cle) !== 'accorde';
  out.set(cle, ajoute ? 'accorde' : 'herite');
  if (ajoute && niveauCompte(e, out) === 'Aucun') return choisirNiveau(e, out, 'View');
  return out;
}

/** La rubrique porte au moins un droit ajouté au compte. */
export function aAjout(e: UserAccessScreenDto, etats: ReadonlyMap<string, EtatException>): boolean {
  return e.verbs.some((v) => etatDe(e, etats, v.verb) === 'accorde');
}

/** Périmètre du rôle sur la rubrique (celui de « Consulter »), s'il en a un. */
export function porteeRole(e: UserAccessScreenDto): string | null {
  return verbeDe(e, 'View')?.roleScope ?? e.verbs.find((v) => v.roleScope)?.roleScope ?? null;
}

const enPortee = (s: string | null | undefined): PlatformScope | null =>
  (PLATFORM_SCOPES as readonly string[]).find((p) => p.toLowerCase() === (s ?? '').toLowerCase()) as PlatformScope | undefined ?? null;

/**
 * Périmètre enregistré des ajouts du compte, par rubrique. Sans ajout : celui du rôle, sinon « Soi-même »
 * (ce que donnait un ajout avant v190).
 */
export function porteesDepuis(ecrans: readonly UserAccessScreenDto[]): Map<string, PlatformScope> {
  const m = new Map<string, PlatformScope>();
  for (const e of ecrans) {
    const enregistre = e.verbs.find((v) => v.exception === true && v.scope)?.scope;
    m.set(e.id, enPortee(enregistre) ?? enPortee(porteeRole(e)) ?? 'Self');
  }
  return m;
}

export interface ChangementCompte {
  action: string;
  etat: EtatException;
  scope?: PlatformScope;
}

/** Changements à envoyer : état différent, ou périmètre différent d'un ajout. */
export function changementsCompte(
  ecrans: readonly UserAccessScreenDto[],
  initial: ReadonlyMap<string, EtatException>,
  courant: ReadonlyMap<string, EtatException>,
  porteeInitiale: ReadonlyMap<string, PlatformScope>,
  portee: ReadonlyMap<string, PlatformScope>,
): ChangementCompte[] {
  const out: ChangementCompte[] = [];
  for (const e of ecrans) {
    const p = portee.get(e.id) ?? 'Self';
    const pChange = p !== (porteeInitiale.get(e.id) ?? 'Self');
    for (const v of e.verbs) {
      const a = action(e.id, v.verb);
      const avant = initial.get(a) ?? 'herite';
      const apres = courant.get(a) ?? 'herite';
      if (avant !== apres || (apres === 'accorde' && pChange)) {
        out.push(apres === 'accorde' ? { action: a, etat: apres, scope: p } : { action: a, etat: apres });
      }
    }
  }
  return out.sort((x, y) => x.action.localeCompare(y.action));
}
