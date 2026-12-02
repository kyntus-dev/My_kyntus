import { describe, expect, it } from 'vitest';
import type { GlpiFiltres, GlpiTableau } from './glpi-dashboard.models';
import {
  bornesPeriode, cartesKpi, classementSupport, filtresParDefaut, formatDuree, formatPeriode, fraicheur, libellePas,
  lienGlpi, nombreFiltres, parametres, titreSegment, adresseInvalide, lignes,
} from './glpi-dashboard.util';

const LUNDI_30_NOV = new Date(2026, 10, 30, 10, 0);

function tableau(): GlpiTableau {
  return {
    etat: { configure: true, luLe: null, actualisationSecondes: 60, erreur: null, groupeSupport: 'Groupe IT', urlWeb: null },
    periode: { debut: '2026-11-01', fin: '2026-11-30', pas: 'jour' },
    kpis: { nonResolus: 37, enCours: 35, enAttente: 2, resolus: 120, resolusNonClos: 1, clos: 118, dureeMoyenneJours: 2.46, dureeMedianeJours: 0.25, incidents: 60, demandes: 70, crees: 130 },
    parEtage: [{ cle: '1', libelle: 'Étage 1', tickets: 10 }],
    parStatut: [{ cle: 'nouveau', libelle: 'Nouveau', tickets: 0 }],
    evolution: [],
    supportIt: [
      { id: 7, nom: 'Alpha', resolus: 3, clos: 9, tous: 10 },
      { id: 8, nom: 'Bravo', resolus: 5, clos: 1, tous: 5 },
    ],
    categoriesIncidents: { total: 60, categories: [{ id: 0, libelle: 'Sans catégorie', incidents: 20, pourcentage: 33.3 }] },
    options: { etages: [], statuts: [], categories: [], techniciens: [] },
  };
}

describe('Dashboard GLPI — périodes', () => {
  it('30 jours inclut aujourd’hui (29 jours avant + le jour même)', () => {
    expect(bornesPeriode('30j', LUNDI_30_NOV)).toEqual({ debut: '2026-11-01', fin: '2026-11-30' });
  });
  it('mois précédent = mois civil complet', () => {
    expect(bornesPeriode('mois-precedent', LUNDI_30_NOV)).toEqual({ debut: '2026-10-01', fin: '2026-10-31' });
  });
  it('cette année démarre au 1er janvier', () => {
    expect(bornesPeriode('annee', LUNDI_30_NOV).debut).toBe('2026-01-01');
  });
  it('aujourd’hui et hier : une seule journée', () => {
    expect(bornesPeriode('aujourdhui', LUNDI_30_NOV)).toEqual({ debut: '2026-11-30', fin: '2026-11-30' });
    expect(bornesPeriode('hier', LUNDI_30_NOV)).toEqual({ debut: '2026-11-29', fin: '2026-11-29' });
    expect(bornesPeriode('hier', new Date(2026, 11, 1))).toEqual({ debut: '2026-11-30', fin: '2026-11-30' });
  });
  it('courbe heure par heure pour une journée', () => {
    expect(libellePas('2026-12-02T09:00', 'heure')).toBe('09h');
    expect(formatPeriode('2026-12-02', '2026-12-02')).toBe('le 02/12/2026');
  });
  it('mois précédent en janvier = décembre de l’année d’avant', () => {
    expect(bornesPeriode('mois-precedent', new Date(2027, 0, 15))).toEqual({ debut: '2026-12-01', fin: '2026-12-31' });
  });
});

describe('Dashboard GLPI — filtres', () => {
  it('n’envoie que les filtres renseignés', () => {
    const f: GlpiFiltres = { ...filtresParDefaut(LUNDI_30_NOV), etage: '3', type: 1 };
    expect(parametres(f, 'etage:3')).toEqual({ debut: '2026-11-01', fin: '2026-11-30', etage: '3', type: '1', segment: 'etage:3' });
    expect(nombreFiltres(f)).toBe(2);
  });
  it('la catégorie 0 (Sans catégorie) est un filtre valide', () => {
    const f: GlpiFiltres = { ...filtresParDefaut(LUNDI_30_NOV), categorie: 0 };
    expect(parametres(f)['categorie']).toBe('0');
    expect(nombreFiltres(f)).toBe(1);
  });
});

describe('Dashboard GLPI — affichage', () => {
  it('les cartes reprennent les chiffres du serveur sans les modifier', () => {
    const c = cartesKpi(tableau());
    expect(c.map((x) => x.cle)).toEqual(['non-resolus', 'en-cours', 'en-attente', 'resolus', 'clos', 'duree', 'incidents', 'demandes']);
    expect(c.find((x) => x.cle === 'non-resolus')!.valeur).toBe('37');
    expect(c.find((x) => x.cle === 'resolus')!.aide).toContain('dont 1 pas encore clos');
  });
  it('durées : heures sous un jour, jours au-delà, tiret si inconnue', () => {
    expect(formatDuree(0.25)).toBe('6 h');
    expect(formatDuree(2.46)).toBe('2,5 j');
    expect(formatDuree(null)).toBe('—');
  });
  it('classe le Support IT selon le mode choisi', () => {
    expect(classementSupport(tableau().supportIt, 'resolus').map((x) => x.nom)).toEqual(['Bravo', 'Alpha']);
    expect(classementSupport(tableau().supportIt, 'tous').map((x) => x.nom)).toEqual(['Alpha', 'Bravo']);
  });
  it('titres de panneau lisibles', () => {
    const t = tableau();
    expect(titreSegment('etage:1', t)).toBe('Tickets — Étage 1');
    expect(titreSegment('categorie:0', t)).toBe('Incidents — Sans catégorie');
    expect(titreSegment('technicien:8:clos', t)).toBe('Bravo — tickets clôturés');
  });
  it('fraîcheur des données', () => {
    expect(fraicheur(null, LUNDI_30_NOV)).toBe('jamais lues');
    expect(fraicheur(new Date(LUNDI_30_NOV.getTime() - 4 * 60000).toISOString(), LUNDI_30_NOV)).toBe('il y a 4 min');
    expect(fraicheur(new Date(LUNDI_30_NOV.getTime() - 35000).toISOString(), LUNDI_30_NOV)).toBe('il y a 35 s');
  });
  it('lien GLPI seulement si l’adresse est configurée', () => {
    expect(lienGlpi(null, 12)).toBeNull();
    expect(lienGlpi('http://10.10.10.55/glpi/', 12)).toBe('http://10.10.10.55/glpi/front/ticket.form.php?id=12');
  });

  // v93d — alertes mail
  it('lignes : une valeur par ligne, virgule ou point-virgule, sans doublon ni vide', () => {
    expect(lignes(' omar.elmahi@kyntus.com \nrh@kyntus.com; OMAR.ELMAHI@kyntus.com,\n\n')).toEqual(['omar.elmahi@kyntus.com', 'rh@kyntus.com']);
    expect(lignes('')).toEqual([]);
  });

  it('adresseInvalide : renvoie la première adresse mal écrite', () => {
    expect(adresseInvalide(['omar.elmahi@kyntus.com', 'rh@kyntus.com'])).toBe(null);
    expect(adresseInvalide(['omar.elmahi@kyntus.com', 'omar@kyntus'])).toBe('omar@kyntus');
    expect(adresseInvalide(['Omar <omar@kyntus.com>'])).toBe('Omar <omar@kyntus.com>');
  });
});
