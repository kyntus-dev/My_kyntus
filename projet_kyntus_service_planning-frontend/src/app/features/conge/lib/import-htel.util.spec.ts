import { describe, expect, it } from 'vitest';
import { dateFinParDefaut, formatJour, messageErreur, resume, veille, type ImportHtelRapport } from './import-htel.util';

const rapport: ImportHtelRapport = {
  annee: 2026, avant: '2026-10-01', applique: false, fichesHtel: 363, periodesHtel: 660, periodesApresDate: 40,
  fichesRattacheesParLiaison: 258, fichesRattacheesParNom: 32, importees: 560, joursImportes: 2700, agentsConcernes: 180,
  dejaImportees: 0, dejaDansMyKyntus: 26, nonRattachees: [{ htelId: 4471, nom: 'X', periodes: 3, raison: 'Nom porté par plusieurs agents' }],
  soldesNegatifs: [], recouvrements: [], erreurs: [],
};

describe('v95 — reprise de l’historique HTEL', () => {
  it('l’historique s’arrête par défaut au 1er du mois précédent', () => {
    expect(dateFinParDefaut(new Date(2026, 10, 30))).toBe('2026-10-01');
    expect(dateFinParDefaut(new Date(2027, 0, 15))).toBe('2026-12-01');
  });
  it('dates lisibles', () => {
    expect(formatJour('2026-10-01')).toBe('01/10/2026');
    expect(veille('2026-10-01')).toBe('30/09/2026');
  });
  it('résumé : chiffres du serveur, sans recalcul', () => {
    const r = resume(rapport);
    expect(r[0].valeur.startsWith('560 (')).toBe(true);
    expect(r[0].valeur.endsWith(' j, 180 agent(s))')).toBe(true);
    expect(r[0].libelle).toBe('Congés à reprendre');
    expect(r[4].valeur).toBe('290 sur 363 (258 par liaison, 32 par nom)');
    expect(r[5].ton).toBe('warn');
  });
  it('message d’erreur', () => {
    expect(messageErreur({ status: 403 }, 'x')).toBe('Réservé à l’Admin et aux RH.');
    expect(messageErreur({ status: 502, error: { message: 'HTEL ne répond pas' } }, 'x')).toBe('HTEL ne répond pas');
  });
});
