import { describe, expect, it } from 'vitest';
import type { EtatException, UserAccessScreenDto } from '../../../core/platform-access/user-access-api.service';
import {
  basculerConfigurer,
  changementsCompte,
  choisirNiveau,
  niveauCompte,
  niveauPossible,
  niveauRole,
  porteesDepuis,
} from './compte-niveau.util';
import { etatsDepuis } from './user-access.util';

const ecran = (verbs: Partial<Record<'View' | 'Act' | 'Validate' | 'Configure', { role: boolean; exception?: boolean | null; scope?: string; roleScope?: string }>>): UserAccessScreenDto => ({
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

describe('v190 — Accès par compte : mêmes réglages que par rôle', () => {
  it('le compte garde le niveau du rôle : un niveau plus bas n’est pas proposé', () => {
    const e = ecran({ View: { role: true }, Act: { role: false }, Validate: { role: false } });
    expect(niveauRole(e)).toBe('View');
    expect(niveauPossible(e, 'Aucun')).toBe(false);
    const m = choisirNiveau(e, etatsDepuis([e]), 'Aucun');
    expect(niveauCompte(e, m)).toBe('View');
  });

  it('monter à « Valider » ajoute Modifier et Valider au compte, pas Consulter (déjà du rôle)', () => {
    const e = ecran({ View: { role: true }, Act: { role: false }, Validate: { role: false } });
    const m = choisirNiveau(e, etatsDepuis([e]), 'Validate');
    expect(m.get('conges.validation.View')).toBe('herite');
    expect(m.get('conges.validation.Act')).toBe('accorde');
    expect(m.get('conges.validation.Validate')).toBe('accorde');
    expect(niveauCompte(e, m)).toBe('Validate');
    // Redescendre au niveau du rôle retire seulement les ajouts.
    const r = choisirNiveau(e, m, 'View');
    expect([...r.values()].every((x) => x === 'herite')).toBe(true);
  });

  it('un retrait déjà enregistré reste, et choisir le niveau du rôle le lève', () => {
    const e = ecran({ View: { role: true }, Act: { role: true, exception: false } });
    const etats = etatsDepuis([e]);
    expect(niveauCompte(e, etats)).toBe('View');
    const m = choisirNiveau(e, etats, 'Act');
    expect(m.get('conges.validation.Act')).toBe('herite');
  });

  it('« Configurer » ajouté ouvre aussi Consulter ; donné par le rôle, on n’y touche pas', () => {
    const e = ecran({ View: { role: false }, Configure: { role: false } });
    const m = basculerConfigurer(e, etatsDepuis([e]));
    expect(m.get('conges.validation.Configure')).toBe('accorde');
    expect(m.get('conges.validation.View')).toBe('accorde');
    const duRole = ecran({ View: { role: true }, Configure: { role: true } });
    expect(basculerConfigurer(duRole, etatsDepuis([duRole])).get('conges.validation.Configure')).toBe('herite');
  });

  it('le périmètre part de celui enregistré, sinon de celui du rôle, sinon « Soi-même »', () => {
    expect(porteesDepuis([ecran({ View: { role: false, exception: true, scope: 'Cellule' } })]).get('conges.validation')).toBe('Cellule');
    expect(porteesDepuis([ecran({ View: { role: true, roleScope: 'Global' } })]).get('conges.validation')).toBe('Global');
    expect(porteesDepuis([ecran({ View: { role: false } })]).get('conges.validation')).toBe('Self');
  });

  it('les changements portent le périmètre des ajouts, et un changement de périmètre seul est envoyé', () => {
    const e = ecran({ View: { role: false, exception: true, scope: 'Self' }, Act: { role: false } });
    const initial = etatsDepuis([e]);
    const p0 = porteesDepuis([e]);
    const courant = choisirNiveau(e, initial, 'Act');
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
