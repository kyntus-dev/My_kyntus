import { describe, expect, it } from 'vitest';
import { filtrerAgents, libelleResponsables, lireLignes, nomsAConfirmer, synthese, type AgentPlan, type PlanReorganisation } from './liste-collaborateurs.util';

describe('v130 liste des collaborateurs', () => {
  const entete = ['Nom', 'Fonction', 'Contrat', 'Pole', 'Cellule', 'Référent technique', 'Superviseur', 'Chef de projet'];

  it('lit les colonnes par leur nom, ignore les lignes sans nom', () => {
    const l = lireLignes([
      ['Liste'], entete,
      ['BANANA  Sabrine', 'Pilote', 'Bytel/Kyntus', 'Sécurisation & BO', 'Ticekts Co', 'Sabah LAHMIDI', 'Nouhayla KERKOUR', 'A - B'],
      ['', 'Pilote'],
    ]);
    expect(l.length).toBe(1);
    expect(l[0].nom).toBe('BANANA Sabrine');
    expect(l[0].referentTechnique).toBe('Sabah LAHMIDI');
    expect(l[0].chefDeProjet).toBe('A - B');
  });

  it('signale une colonne manquante', () => {
    expect(() => lireLignes([['Nom', 'Cellule']])).toThrow(/manquante/);
    expect(() => lireLignes([['x']])).toThrow(/En-tête introuvable/);
  });

  it('résume et filtre', () => {
    const agent = (p: Partial<AgentPlan>): AgentPlan => ({
      ligne: 2, cibleCle: null, nomFichier: 'X', id: 'i', compte: 'X', correspondance: 'exact', avant: null, apres: null,
      roleAvant: null, roleApres: null, chefsDeProjet: [], superviseurs: [], referents: [], remarques: [], deplace: false,
      changeRole: false, ...p,
    });
    const plan: PlanReorganisation = {
      contratsACreer: ['INEO'], poles: [], cellules: [], affectations: [], nonApplique: ['a'],
      agents: [agent({}), agent({ id: null, correspondance: 'introuvable' }), agent({ correspondance: 'approché', deplace: true })],
    };
    const s = synthese(plan);
    expect([s.trouves, s.approches, s.introuvables, s.deplaces, s.noeudsCrees]).toEqual([1, 1, 1, 1, 1]);
    expect(filtrerAgents(plan.agents, 'changes', '').length).toBe(1);
    expect(filtrerAgents(plan.agents, 'introuvables', '').length).toBe(1);
  });

  it('affiche principal puis ajoutés', () => {
    expect(libelleResponsables([
      { texte: 'Chourouq', id: '1', compte: 'CHERRAQ Chourouq', correspondance: 'ok', principal: true },
      { texte: 'QERRECH FZ', id: null, compte: null, correspondance: 'introuvable', principal: false },
    ])).toBe('CHERRAQ Chourouq (+ ? QERRECH FZ)');
    expect(libelleResponsables([])).toBe('—');
  });

  it('liste une seule fois chaque nom à confirmer, avec ses lignes et ses propositions', () => {
    const r = (texte: string, id: string | null) => ({ texte, id, compte: id, correspondance: '', principal: true,
      suggestions: id ? [] : [{ id: 'q', nom: 'QERRECH Fatima Zahra', role: 'Superviseur' }] });
    const agent = (ligne: number, id: string | null): AgentPlan => ({
      ligne, cibleCle: null, nomFichier: `Agent ${ligne}`, id, compte: id, correspondance: id ? 'exact' : 'introuvable',
      avant: null, apres: null, roleAvant: null, roleApres: null, chefsDeProjet: [], superviseurs: [r('QERRECH FZ', null), r('B', 'b')],
      referents: [], remarques: [], deplace: false, changeRole: false, suggestions: [],
    });
    const plan: PlanReorganisation = { contratsACreer: [], poles: [], cellules: [], affectations: [], nonApplique: [],
      agents: [agent(2, 'a'), agent(3, 'c'), agent(4, null)] };
    const noms = nomsAConfirmer(plan);
    expect(noms.map((n) => `${n.type}:${n.texte}:${n.lignes.join(',')}`)).toEqual(['Agent:Agent 4:4', 'Responsable:QERRECH FZ:2,3,4']);
    expect(noms[1].suggestions[0].nom).toBe('QERRECH Fatima Zahra');
  });
});
