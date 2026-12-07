import { describe, expect, it } from 'vitest';
import { anneesHistorique, resumeHistoriqueHtel, type ImportPresencesHtelRapport } from './historique-htel.util';

const base: ImportPresencesHtelRapport = {
  annee: 2026, appliquee: false, le: '2026-12-07T14:00:00Z', agentsHtel: 339, agentsRattaches: 300, journeesHtel: 10957,
  joursCrees: 8000, joursMisAJour: 0, joursRetires: 0, joursDejaSaisisMyKyntus: 900, joursHorsContrat: 12, joursPaieValidee: 40,
  manquementsAjoutes: 429, manquementsRetires: 0, evpAjoutes: 145, evpRetires: 0,
  nonRattaches: [], codesInconnus: [], exemples: [], erreurs: [],
};

describe('v125 — historique du calendrier de présence HTEL', () => {
  it('aperçu : libellés au futur, agents non reliés signalés', () => {
    const l = resumeHistoriqueHtel(base);
    expect(l[0]).toEqual({ libelle: 'Agents HTEL reliés à MyKyntus', valeur: '300 / 339', ton: 'warn' });
    expect(l.find((x) => x.libelle === 'Journées à ajouter au tableau')?.valeur).toBe('8000');
  });

  it('appliquée : libellés au passé', () => {
    const l = resumeHistoriqueHtel({ ...base, appliquee: true });
    expect(l.some((x) => x.libelle === 'Journées ajoutées au tableau')).toBe(true);
  });

  it('années proposées', () => {
    expect(anneesHistorique(2026)).toEqual([2026, 2025, 2024]);
  });
});
