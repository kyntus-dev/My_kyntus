import { describe, expect, it } from 'vitest';
import type { EtatException, UserAccessScreenDto } from '../../../core/platform-access/user-access-api.service';
import {
  basculerConfigurer,
  changementsCompte,
  choisirNiveau,
  choisirPortee,
  configurerOuvert,
  niveauCompte,
  niveauRole,
  porteesDepuis,
} from './compte-niveau.util';
import { etatsDepuis } from './user-access.util';

type V = { role: boolean; exception?: boolean | null; scope?: string; roleScope?: string };
const ecran = (verbs: Partial<Record<'View' | 'Act' | 'Validate' | 'Configure', V>>): UserAccessScreenDto => ({
  id: 'conges.validation',
  label: 'Validation des congés',
  module: 'Congés',
  verbs: Object.entries(verbs).map(([verb, v]) => ({
    verb: verb as 'View',
    role: v!.role,
    exception: v!.exception ?? null,
    effectif: v!.exception ?? v!.role,
    roleScope: v!.roleScope ?? (v!.role ? 'Pole' : null),
    scope: v!.scope ?? null,
  })),
});

describe('v190/v191 — Accès par compte : mêmes réglages que par rôle, ajout et retrait', () => {
  it('monter à « Valider » ajoute Modifier et Valider, Consulter reste celui du rôle', () => {
    const e = ecran({ View: { role: true }, Act: { role: false }, Validate: { role: false } });
    const m = choisirNiveau(e, etatsDepuis([e]), 'Validate', 'Pole');
    expect(m.get('conges.validation.View')).toBe('herite');
    expect(m.get('conges.validation.Act')).toBe('accorde');
    expect(m.get('conges.validation.Validate')).toBe('accorde');
    expect(niveauCompte(e, m)).toBe('Validate');
    const r = choisirNiveau(e, m, 'View', 'Pole');
    expect([...r.values()].every((x) => x === 'herite')).toBe(true);
  });

  it('v191 — baisser sous le rôle retire les droits au compte', () => {
    const e = ecran({ View: { role: true }, Act: { role: true }, Configure: { role: true } });
    expect(niveauRole(e)).toBe('Act');
    const m = choisirNiveau(e, etatsDepuis([e]), 'View', 'Pole');
    expect(m.get('conges.validation.Act')).toBe('retire');
    expect(m.get('conges.validation.View')).toBe('herite');
    const aucun = choisirNiveau(e, etatsDepuis([e]), 'Aucun', 'Pole');
    expect(aucun.get('conges.validation.View')).toBe('retire');
    expect(aucun.get('conges.validation.Configure')).toBe('retire');
    expect(niveauCompte(e, aucun)).toBe('Aucun');
  });

  it('v191 — « Configurer » du rôle se retire et se rétablit', () => {
    const e = ecran({ View: { role: true }, Configure: { role: true } });
    const off = basculerConfigurer(e, etatsDepuis([e]), 'Pole');
    expect(off.get('conges.validation.Configure')).toBe('retire');
    expect(configurerOuvert(e, off)).toBe(false);
    expect(basculerConfigurer(e, off, 'Pole').get('conges.validation.Configure')).toBe('herite');
    // Ajouté (pas dans le rôle) : ouvre aussi Consulter.
    const sans = ecran({ View: { role: false }, Configure: { role: false } });
    const on = basculerConfigurer(sans, etatsDepuis([sans]), 'Self');
    expect(on.get('conges.validation.View')).toBe('accorde');
  });

  it('v191 — changer le périmètre d’un droit du rôle le règle pour ce compte ; revenir à celui du rôle l’efface', () => {
    const e = ecran({ View: { role: true, roleScope: 'Global' }, Act: { role: false } });
    const m = choisirPortee(e, etatsDepuis([e]), 'Cellule');
    expect(m.get('conges.validation.View')).toBe('accorde');
    expect(m.get('conges.validation.Act')).toBe('herite');
    expect(choisirPortee(e, m, 'Global').get('conges.validation.View')).toBe('herite');
  });

  it('périmètre affiché : réglé pour le compte, sinon rôle, sinon ajout, sinon « Soi-même »', () => {
    expect(porteesDepuis([ecran({ View: { role: true, exception: true, scope: 'Cellule', roleScope: 'Global' } })]).get('conges.validation')).toBe('Cellule');
    expect(porteesDepuis([ecran({ View: { role: true, roleScope: 'Global' } })]).get('conges.validation')).toBe('Global');
    expect(porteesDepuis([ecran({ View: { role: false, exception: true, scope: 'Service' } })]).get('conges.validation')).toBe('Service');
    expect(porteesDepuis([ecran({ View: { role: false } })]).get('conges.validation')).toBe('Self');
  });

  it('les changements portent le périmètre des droits accordés', () => {
    const e = ecran({ View: { role: false, exception: true, scope: 'Self' }, Act: { role: false } });
    const initial = etatsDepuis([e]);
    const p0 = porteesDepuis([e]);
    const courant = choisirPortee(e, choisirNiveau(e, initial, 'Act', 'Self'), 'Pole');
    const p1 = new Map(p0).set('conges.validation', 'Pole');
    expect(changementsCompte([e], initial, courant, p0, p1)).toEqual([
      { action: 'conges.validation.Act', etat: 'accorde', scope: 'Pole' },
      { action: 'conges.validation.View', etat: 'accorde', scope: 'Pole' },
    ]);
    expect(changementsCompte([e], initial, initial, p0, p0)).toEqual([]);
    const retour = new Map<string, EtatException>(initial).set('conges.validation.View', 'herite');
    expect(changementsCompte([e], initial, retour, p0, p1)).toEqual([{ action: 'conges.validation.View', etat: 'herite' }]);
  });
});
