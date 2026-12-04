import { describe, expect, it } from 'vitest';
import { ligneConge, resumeAVenir, texteDerniere, type SynchroHtelAVenirRapport } from './synchro-htel-a-venir.util';

const rapport: SynchroHtelAVenirRapport = {
  le: '2026-12-04T10:00:00Z', appliquee: false, automatique: false, fichesHtel: 363, periodesAVenir: 42, dejaPresents: 10,
  ajoutes: [{ nom: 'DUPONT Jean', du: '2026-12-08', au: '2026-12-12', jours: 5 }, { nom: 'MARTIN Léa', du: '2026-12-22', au: '2026-12-23', jours: 2 }],
  retires: [], dejaDansMyKyntus: [{ nom: 'EL MAHI Omar', du: '2026-12-15', au: '2026-12-16', jours: 2 }],
  nonRattachees: [{ htelId: 6825, nom: 'BALDE Abdoulaye', periodes: 1, raison: 'Aucun agent MyKyntus trouvé' }], erreurs: [],
};

describe('v119 — congés HTEL à venir', () => {
  it('ligne lisible d’un congé', () => {
    expect(ligneConge(rapport.ajoutes[0])).toBe('DUPONT Jean — du 08/12/2026 au 12/12/2026 (5 j)');
    expect(ligneConge({ nom: 'X', du: '2026-12-08', au: '2026-12-08', jours: 0 })).toBe('X — du 08/12/2026 au 08/12/2026');
  });

  it('résumé : chiffres du serveur, jours additionnés', () => {
    const l = resumeAVenir(rapport);
    expect(l[0]).toEqual({ libelle: 'Congés à ajouter', valeur: '2 (7 j)', ton: 'ok' });
    expect(l[1].valeur).toBe('0');
    expect(l[3].valeur).toBe('1');
    expect(l[5]).toEqual({ libelle: 'Fiches avec congés à venir non rattachées', valeur: '1', ton: 'warn' });
    expect(resumeAVenir({ ...rapport, appliquee: true })[0].libelle).toBe('Congés ajoutés');
  });

  it('v121 — fenêtre depuis le 1er janvier de l’an dernier et congés renvoyés au planning', () => {
    const l = resumeAVenir({ ...rapport, appliquee: true, depuisLe: '2025-01-01T00:00:00', reconfirmes: 12 });
    expect(l[4].libelle).toBe('Périodes lues dans HTEL depuis le 01/01/2025 (agents rattachés)');
    expect(l.find(x => x.libelle.startsWith('Déjà synchronisés, renvoyés'))?.valeur).toBe('12');
    expect(resumeAVenir(rapport).some(x => x.libelle.startsWith('Déjà synchronisés, renvoyés'))).toBe(false);
  });

  it('bilan de la dernière synchronisation', () => {
    expect(texteDerniere(null)).toBe('Aucune synchronisation enregistrée.');
    const t = texteDerniere({ auto: true, cleInterne: true, derniereLe: '2026-12-04T10:15:00Z', derniereAutomatique: true,
      derniersAjoutes: 3, derniersRetires: 1, dernieresErreurs: 0 });
    expect(t).toMatch(/^Dernière synchronisation : 04\/12\/2026 à \d\d:15 \(automatique\) — 3 ajouté\(s\), 1 retiré\(s\)\.$/);
  });
});
