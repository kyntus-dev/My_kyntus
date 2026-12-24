import { describe, expect, it } from 'vitest';
import { PLATFORM_SCREENS, defaultScopeForRole, verbsForScreenRole } from '../platform-access/platform-capability.catalog';
import { MICROSERVICES } from './microservices.config';
import { apercuMenu, droitAccorde, ecransDe } from './menu-apercu.util';

/** Droits par défaut d'un rôle (ceux que le service Annuaire ajoute au démarrage). */
const defauts = (role: string) =>
  PLATFORM_SCREENS.flatMap((s) => verbsForScreenRole(s, role).map((v) => `${s.id}.${v}:${defaultScopeForRole(role, s)}`));

const groupe = (role: string, cles: string[], id: string) => apercuMenu(role, cles, MICROSERVICES).find((g) => g.id === id);

describe('aperçu du menu par rôle', () => {
  it('Administration : exactement les rubriques cochées, dans l’ordre de « Accès par rôle »', () => {
    const cles = ['admin.organisation.View:Pole', 'admin.organisation.Act:Pole', 'admin.sync.View:Pole', 'admin.sync.Act:Pole',
      'admin.anomalies.View:Pole', 'admin.anomalies.Act:Pole'];
    // v190 — « Accès par compte » : toujours ouvert à Admin et RH.
    expect(groupe('RH', cles, 'administration')!.entrees).toEqual(['Accès par compte', 'Organisation', 'Synchro organisation', 'Inbox anomalies']);
    const tout = ['admin.overview', 'admin.access', 'admin.users', 'admin.organisation', 'admin.sync', 'admin.modules', 'admin.anomalies']
      .map((c) => `${c}.View:Global`);
    expect(groupe('Admin', ['*:Global'], 'administration')!.entrees).toEqual([
      // v190 — « Accès par rôle » et « Rôles » : Super Admin seulement (hors aperçu par rôle).
      'Vue d’ensemble', 'Accès par compte', 'Utilisateurs', 'Organisation', 'Synchro organisation',
      'Configuration des modules', 'Inbox anomalies']);
    expect(groupe('RH', tout, 'administration')!.entrees).toContain('Utilisateurs');
  });

  it('Ingénieur : seulement ses entrées par défaut (pas de pointage d’équipe ni d’administration)', () => {
    const menu = apercuMenu('Ingénieur', defauts('Ingénieur'), MICROSERVICES);
    const pointage = menu.find((g) => g.id === 'pointage')!;
    // v67 : « Heure de sortie » n'est accordée que compte par compte, par le Super Admin.
    expect(pointage.entrees).toEqual(['Mon suivi']);
    expect(menu.map((g) => g.id)).not.toContain('administration');
    expect(menu.map((g) => g.id)).not.toContain('presences');
    expect(menu.find((g) => g.id === 'planning')!.entrees).toContain('Planning IT');
    expect(menu.find((g) => g.id === 'planning')!.entrees).not.toContain('Traiter les renforts samedi');
  });

  it('une rubrique accordée ajoute l’entrée, une rubrique retirée l’enlève', () => {
    const cles = [...defauts('Ingénieur'), 'planning.equipe.View:Self'];
    expect(groupe('Ingénieur', cles, 'planning')!.entrees).toContain('Planning de l’équipe');
    const sansFil = defauts('Pilote').filter((k) => !k.startsWith('communication.fil.'));
    expect(groupe('Pilote', sansFil, 'communication')).toBeUndefined();
  });

  it('un écran accordé s’ouvre (v191 : plus de liste réservée hors gestion des droits)', () => {
    // Cas signalé : régimes, accès heure de sortie, validation et historique des congés accordés
    // à un rôle que les API refusent.
    const cles = [...defauts('Ingénieur'), 'pointage.equipe.View:Self', 'pointage.regimes.View:Self',
      'pointage.acces-sortie.View:Self', 'conges.validation.View:Self', 'conges.history.View:Self',
      'pointage.correspondances.View:Self'];
    // v67 : « Heure de sortie » n'est jamais donnée par un rôle (Super Admin, compte par compte).
    // v152 : « Pointages de l'équipe » et « Régimes horaires » accordés s'ouvrent réellement (le serveur
    // accepte la rubrique accordée) ; v191 : « Correspondance pointeuses » aussi.
    const pointage = groupe('Ingénieur', cles, 'pointage')!.entrees;
    expect(pointage[0]).toBe('Mon suivi');
    expect(pointage).not.toContain('Heure de sortie');
    expect(pointage).toContain('Correspondance pointeuses');
    expect(pointage.length).toBeGreaterThan(1);
    // v67 : « Historique des congés » accordé s'ouvre réellement (le serveur ne le réserve plus à Admin / RH).
    // v191 : « Valider les congés » accordé s'ouvre aussi (plus de liste réservée par le serveur).
    const conges = groupe('Ingénieur', cles, 'conges')!.entrees;
    expect(conges).toEqual(expect.arrayContaining(['Mes congés', 'Congés de ma cellule', 'Historique des congés']));
    expect(conges.length).toBe(4);
    // Admin (joker) : « Mes évaluations » CQ est réservé aux pilotes par le service Qualité.
    expect(groupe('Admin', ['*:Global'], 'controle-qualite')!.entrees).not.toContain('Mes évaluations');
  });

  it('un module retiré disparaît entièrement, titres de section compris', () => {
    const sansCq = defauts('Pilote').filter((k) => !k.startsWith('cq.'));
    expect(groupe('Pilote', sansCq, 'controle-qualite')).toBeUndefined();
    const sansPrime = defauts('Superviseur').filter((k) => !k.startsWith('prime.module.'));
    expect(groupe('Superviseur', sansPrime, 'prime')).toBeUndefined();
    expect(groupe('Superviseur', sansPrime, 'perimetre-superviseur')).toBeUndefined();
    expect(groupe('Superviseur', defauts('Superviseur'), 'perimetre-superviseur')).toBeTruthy();
  });

  it('les entrées de création demandent « Modifier »', () => {
    const consulte = ['admin.users.View:Global'];
    const rh = groupe('Chef de projet', consulte, 'rh')!;
    expect(rh.entrees).toContain('Employés');
    expect(rh.entrees).not.toContain('Nouvel employé');
    expect(droitAccorde(['admin.users.Act:Pole'], 'admin.users', 'View')).toBe(true);
  });

  it('Admin (joker) voit tout ; l’Aide reste ouverte à tous', () => {
    expect(apercuMenu('Admin', ['*:Global'], MICROSERVICES).length).toBeGreaterThan(10);
    expect(groupe('Ingénieur', [], 'aide')!.entrees).toEqual(['Guide de l\'application', 'Assistance']);
  });

  it('toute entrée de menu (hors Aide et modules dynamiques) a une rubrique du catalogue', () => {
    const ids = new Set(PLATFORM_SCREENS.map((s) => s.id));
    for (const g of MICROSERVICES) {
      if (g.ouvertureIam) expect(ids.has(g.ouvertureIam), g.id).toBe(true);
      if (g.id === 'aide' || g.id.startsWith('perimetre-')) continue;
      for (const c of g.children) {
        // « Droits des administrateurs » : réservé au Super Admin, sans rubrique (v60).
        // v67 — « Heure de sortie » : accordée compte par compte par le Super Admin, sans rubrique.
        if (c.isSectionHeader || c.superAdminOnly || c.accordeParSuperAdmin) continue;
        const e = ecransDe(c);
        expect(e.length, `${g.id} › ${c.label}`).toBeGreaterThan(0);
        for (const x of e) expect(ids.has(x), x).toBe(true);
      }
    }
  });
});
