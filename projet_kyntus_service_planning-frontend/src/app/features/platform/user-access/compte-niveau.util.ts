import { PLATFORM_SCOPES, type PlatformScope } from '../../../core/platform-access/platform-capability.catalog';
import type { EtatException, UserAccessScreenDto, UserAccessVerbDto, VerbeAcces } from '../../../core/platform-access/user-access-api.service';
import { action, effectif } from './user-access.util';
import type { Niveau } from '../pages/role-access.util';

/**
 * « Accès par compte » avec les mêmes réglages que « Accès par rôle » : niveau (Aucun, Consulter, Modifier,
 * Valider), interrupteur « Configurer » et périmètre — pour ce compte seulement.
 *
 * v190 : on ajoutait au-dessus du rôle. v191 : on peut aussi retirer (niveau plus bas que le rôle, « Configurer »
 * du rôle) et changer le périmètre d'un droit du rôle. Pour chaque droit :
 *   - « hérité »  : le droit du rôle tel quel (aucune ligne enregistrée) ;
 *   - « accordé » : le compte a ce droit, avec le périmètre choisi (il remplace celui du rôle) ;
 *   - « retiré »  : le compte n'a pas ce droit, même si son rôle l'a.
 */

const RANG: Record<Niveau, number> = { Aucun: 0, View: 1, Act: 2, Validate: 3 };
const VERBES_NIVEAU: readonly Exclude<Niveau, 'Aucun'>[] = ['View', 'Act', 'Validate'];

const verbeDe = (e: UserAccessScreenDto, v: VerbeAcces) => e.verbs.find((x) => x.verb === v) ?? null;
const etatDe = (e: UserAccessScreenDto, etats: ReadonlyMap<string, EtatException>, v: VerbeAcces): EtatException =>
  etats.get(action(e.id, v)) ?? 'herite';

const enPortee = (s: string | null | undefined): PlatformScope | null =>
  ((PLATFORM_SCOPES as readonly string[]).find((p) => p.toLowerCase() === (s ?? '').trim().toLowerCase()) as PlatformScope | undefined) ?? null;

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

/** Niveau effectif du compte (rôle + ajouts − retraits). */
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

/** v191 — Tous les niveaux sont proposés : on peut ajouter ou retirer. */
export function niveauPossible(_e: UserAccessScreenDto, _niveau: Niveau): boolean {
  return true;
}

/** Périmètre du rôle pour ce droit (null si le rôle ne le donne pas). */
const porteeDuRole = (d: UserAccessVerbDto): PlatformScope | null => (d.role ? enPortee(d.roleScope) ?? 'Global' : null);

/**
 * État d'un droit voulu ouvert (ou fermé) avec ce périmètre : identique au rôle → « hérité » ; sinon accordé
 * (ouvert) ou retiré (fermé alors que le rôle le donne).
 */
function etatVoulu(d: UserAccessVerbDto, ouvert: boolean, portee: PlatformScope): EtatException {
  if (!ouvert) return d.role ? 'retire' : 'herite';
  return d.role && porteeDuRole(d) === portee ? 'herite' : 'accorde';
}

/** Pose le niveau voulu (cumulatif : Valider comprend Modifier, qui comprend Consulter). */
export function choisirNiveau(
  e: UserAccessScreenDto,
  etats: ReadonlyMap<string, EtatException>,
  niveau: Niveau,
  portee: PlatformScope,
): Map<string, EtatException> {
  const out = new Map(etats);
  for (const v of VERBES_NIVEAU) {
    const d = verbeDe(e, v);
    if (d) out.set(action(e.id, v), etatVoulu(d, RANG[v] <= RANG[niveau], portee));
  }
  // « Configurer » sans « Consulter » n'a pas de sens : il tombe avec la rubrique.
  const conf = verbeDe(e, 'Configure');
  if (conf && niveau === 'Aucun') out.set(action(e.id, 'Configure'), etatVoulu(conf, false, portee));
  return out;
}

export function configurable(e: UserAccessScreenDto): boolean {
  return !!verbeDe(e, 'Configure');
}

export function configurerOuvert(e: UserAccessScreenDto, etats: ReadonlyMap<string, EtatException>): boolean {
  const d = verbeDe(e, 'Configure');
  return !!d && effectif(d.role, etatDe(e, etats, 'Configure'));
}

/** Ouvre ou ferme « Configurer » pour le compte (même s'il vient du rôle) ; l'ouvrir ouvre aussi « Consulter ». */
export function basculerConfigurer(
  e: UserAccessScreenDto,
  etats: ReadonlyMap<string, EtatException>,
  portee: PlatformScope,
): Map<string, EtatException> {
  const d = verbeDe(e, 'Configure');
  if (!d) return new Map(etats);
  const ouvrir = !configurerOuvert(e, etats);
  const out = new Map(etats);
  out.set(action(e.id, 'Configure'), etatVoulu(d, ouvrir, portee));
  if (ouvrir && niveauCompte(e, out) === 'Aucun') return choisirNiveau(e, out, 'View', portee);
  return out;
}

/** v191 — Nouveau périmètre : appliqué à tous les droits ouverts de la rubrique. */
export function choisirPortee(
  e: UserAccessScreenDto,
  etats: ReadonlyMap<string, EtatException>,
  portee: PlatformScope,
): Map<string, EtatException> {
  const out = new Map(etats);
  for (const d of e.verbs) {
    const etat = etatDe(e, etats, d.verb);
    if (!effectif(d.role, etat)) continue;
    out.set(action(e.id, d.verb), etatVoulu(d, true, portee));
  }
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

/**
 * Périmètre affiché par rubrique : celui enregistré pour un droit du rôle remplacé ; sinon celui du rôle ;
 * sinon celui d'un ajout ; sinon « Soi-même » (ce que donnait un ajout avant v190).
 */
export function porteesDepuis(ecrans: readonly UserAccessScreenDto[]): Map<string, PlatformScope> {
  const m = new Map<string, PlatformScope>();
  for (const e of ecrans) {
    const remplace = e.verbs.find((v) => v.role && v.exception === true && v.scope)?.scope;
    const ajout = e.verbs.find((v) => !v.role && v.exception === true && v.scope)?.scope;
    m.set(e.id, enPortee(remplace) ?? enPortee(porteeRole(e)) ?? enPortee(ajout) ?? 'Self');
  }
  return m;
}

export interface ChangementCompte {
  action: string;
  etat: EtatException;
  scope?: PlatformScope;
}

/** Changements à envoyer : état différent, ou périmètre différent d'un droit accordé. */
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
