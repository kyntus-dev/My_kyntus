import { describe, expect, it } from 'vitest';
import { cochable, etatRetrait, groupesParClic, idsCochables, libelleType, type RetraitReconciliation } from './admin-org-sync.util';

function r(id: string, clic: string, etat: string, type = 'ChefDeProjet', noeud = 'Pôle client', personne = 'A'): RetraitReconciliation {
  return { historiqueId: id, clic, type, noeudId: noeud, noeud, personneId: personne, personne, resteEnPlace: 'Nadia TIRHANIME', etat };
}

describe('v94 — responsables retirés par la réconciliation', () => {
  const liste = [
    r('1', '2026-11-17T13:19:00Z', 'a-reinscrire'),
    r('2', '2026-11-30T08:36:00Z', 'a-reinscrire', 'ChefDeProjet', 'BTE', 'Salaheddine ZEMMOURI'),
    r('3', '2026-11-30T08:36:00Z', 'deja-reinscrit', 'ReferentTechnique', 'Support technicien', 'Ghita LABIYED'),
    r('4', '2026-11-30T08:36:00Z', 'agent-inactif', 'Pilote', 'BTB', 'X'),
  ];

  it('regroupe par clic, le plus récent d’abord, et compte ce qui reste à réinscrire', () => {
    const g = groupesParClic(liste);
    expect(g.map((x) => x.clic)).toEqual(['2026-11-30T08:36:00Z', '2026-11-17T13:19:00Z']);
    expect(g[0].lignes).toHaveLength(3);
    expect(g[0].aReinscrire).toBe(1);
  });

  it('« Tout cocher » ne prend que les lignes à réinscrire (jamais un inactif ni un déjà réinscrit)', () => {
    const g = groupesParClic(liste)[0];
    expect(idsCochables(g)).toEqual(['2']);
    expect(cochable(liste[2])).toBe(false);
    expect(cochable(liste[3])).toBe(false);
  });

  it('libellés lisibles', () => {
    expect(libelleType('ChefDeProjet')).toBe('RP / chef de projet (pôle)');
    expect(etatRetrait('pilote-ailleurs').libelle).toContain('autre service');
    expect(etatRetrait('inconnu').libelle).toBe('inconnu');
  });
});
