import { describe, expect, it } from 'vitest';
import {
  cellule,
  cleNom,
  dateIso,
  finFormationPrevue,
  lireMatriceEmployes,
  ordreDates,
  ouiNon,
  typeFormationFichier,
  nombreEnfants,
  separerNomComplet,
  situationFamiliale,
  telephoneFr,
} from './import-employes.util';

const ENTETE = [
  'Page PDF', 'Nom', 'Prénom(s)', 'CIN / Pièce', 'Date de naissance',
  'Situation familiale', "Nombre d'enfants", 'Adresse', 'Email', 'Téléphone',
];

describe('lecture du fichier RH (v49)', () => {
  it('lit une ligne complète du fichier type', () => {
    const lecture = lireMatriceEmployes([
      ENTETE,
      ['2', 'ARBAOUI', 'Hanane', 'F690751', new Date(2004, 10, 3), 'Célibataire', '0',
        'Hay El Jadid, Rue 04 n° 324, Oujda', 'hananearbaoui580@gmail.com', '706740478'],
    ]);

    expect(lecture.erreur).toBeNull();
    expect(lecture.lignes).toEqual([
      {
        numero: 2,
        nom: 'ARBAOUI',
        prenom: 'Hanane',
        cin: 'F690751',
        dateNaissance: '2004-11-03',
        situationFamiliale: 'CELIBATAIRE',
        nombreEnfants: 0,
        adresse: 'Hay El Jadid, Rue 04 n° 324, Oujda',
        emailPersonnel: 'hananearbaoui580@gmail.com',
        telephone: '0706740478',
      },
    ]);
  });

  it('traite « Non renseigné » comme une valeur vide', () => {
    const l = lireMatriceEmployes([
      ENTETE,
      ['7', 'ELMAADI', 'Nouha', 'F568962', '1995-04-13 00:00:00', 'Célibataire', 'Non renseigné',
        'Hay El Hassani, Oujda', 'nouha.elmaadi@icloud.com', 'Non renseigné'],
    ]).lignes[0];

    expect(l.nombreEnfants).toBeNull();
    expect(l.telephone).toBe('');
    expect(l.dateNaissance).toBe('1995-04-13');
  });

  it('ignore les lignes sans nom ou sans prénom et compte celles qui le sont', () => {
    const lecture = lireMatriceEmployes([
      ENTETE,
      ['1', 'BELARBI', 'Ouissal', '', '', '', '', '', '', ''],
      ['2', 'SANSPRENOM', '', '', '', '', '', '', '', ''],
      ['', '', '', '', '', '', '', '', '', ''],
    ]);

    expect(lecture.lignes.map((l) => l.nom)).toEqual(['BELARBI']);
    expect(lecture.ignorees).toBe(1);
  });

  it('n’invente personne quand le fichier ne contient aucun nom (v52)', () => {
    const lecture = lireMatriceEmployes([
      ['Matricule', 'Service'],
      ['1', 'Support'],
      ['2', 'Support'],
      ['3', 'Support'],
    ]);

    expect(lecture.lignes).toEqual([]);
    expect(lecture.erreur).toContain('Aucune ligne complète');
  });
});

describe('lecture tolérante du fichier (v52)', () => {
  it('ignore les colonnes en trop et accepte des en-têtes inhabituels', () => {
    const lecture = lireMatriceEmployes([
      ['Matricule', 'NOM DE FAMILLE', 'Prénoms', 'Service', 'Manager', 'GSM'],
      ['A12', 'ARBAOUI', 'Hanane', 'Support technicien', 'EL MAHI', '0706740478'],
    ]);

    expect(lecture.erreur).toBeNull();
    expect(lecture.lignes[0]).toMatchObject({ nom: 'ARBAOUI', prenom: 'Hanane', telephone: '0706740478' });
  });

  it('sépare une colonne « Nom complet » et le signale', () => {
    const lecture = lireMatriceEmployes([
      ['Collaborateur', 'CIN'],
      ['BELHADI Mohammed Amine', 'F690751'],
      ['Hanane ARBAOUI', 'F568962'],
    ]);

    expect(lecture.erreur).toBeNull();
    expect(lecture.lignes.map((l) => `${l.nom} / ${l.prenom}`)).toEqual([
      'BELHADI / Mohammed Amine',
      'ARBAOUI / Hanane',
    ]);
    expect(lecture.avertissement).toContain('séparés');
  });

  it('lit un fichier sans en-tête et ne coche pas la première ligne d’office', () => {
    const lecture = lireMatriceEmployes([
      ['ARBAOUI', 'Hanane'],
      ['AZIZ', 'Nasreddine'],
      ['BENSAID', 'Hnia'],
    ]);

    expect(lecture.erreur).toBeNull();
    expect(lecture.lignes).toHaveLength(3);
    expect(lecture.lignes[0].suspecteEntete).toBe(true);
    expect(lecture.lignes[1].suspecteEntete).toBeUndefined();
    expect(lecture.avertissement).toContain('en-tête');
  });

  it('liste les lignes incomplètes au lieu de bloquer l’import', () => {
    const lecture = lireMatriceEmployes([
      ENTETE,
      ['1', 'BELARBI', 'Ouissal', '', '', '', '', '', '', ''],
      ['2', 'SANSPRENOM', '', '', '', '', '', '', '', ''],
    ]);

    expect(lecture.lignes.map((l) => l.nom)).toEqual(['BELARBI']);
    expect(lecture.details).toEqual(['ligne 3 : SANSPRENOM — prénom manquant']);
  });

  it('sépare un nom complet en plaçant le mot en majuscules comme nom', () => {
    expect(separerNomComplet('BELHADI Mohammed Amine')).toEqual({ nom: 'BELHADI', prenom: 'Mohammed Amine' });
    expect(separerNomComplet('Hanane ARBAOUI')).toEqual({ nom: 'ARBAOUI', prenom: 'Hanane' });
    expect(separerNomComplet('Omar El Mahi')).toEqual({ nom: 'Omar', prenom: 'El Mahi' });
    expect(separerNomComplet('')).toEqual({ nom: '', prenom: '' });
  });
});

describe('valeurs du fichier RH (v49)', () => {
  it('normalise la situation familiale', () => {
    expect(situationFamiliale('Célibataire')).toBe('CELIBATAIRE');
    expect(situationFamiliale('Mariée')).toBe('MARIE');
    expect(situationFamiliale('Marié')).toBe('MARIE');
    expect(situationFamiliale('Divorcée')).toBe('DIVORCE');
    expect(situationFamiliale('Non renseigné')).toBe('');
  });

  it('remet le zéro initial des téléphones marocains', () => {
    expect(telephoneFr('706740478')).toBe('0706740478');
    expect(telephoneFr('0612131359')).toBe('0612131359');
    expect(telephoneFr('+212612131359')).toBe('+212612131359');
    expect(telephoneFr('06 12 13 13 59')).toBe('0612131359');
  });

  it('comprend les dates Excel, françaises et ISO', () => {
    expect(dateIso('2002-10-29 00:00:00')).toBe('2002-10-29');
    expect(dateIso('29/10/2002')).toBe('2002-10-29');
    expect(dateIso(new Date(2002, 9, 29))).toBe('2002-10-29');
    expect(dateIso('Non renseigné')).toBe('');
  });

  it('lit le nombre d’enfants et le texte des cellules', () => {
    expect(nombreEnfants('2')).toBe(2);
    expect(nombreEnfants('0')).toBe(0);
    expect(nombreEnfants('Non renseigné')).toBeNull();
    expect(cellule({ richText: [{ text: 'Hay ' }, { text: 'Riadi' }] })).toBe('Hay Riadi');
    expect(cellule('  —  ')).toBe('');
  });

  it('compare les noms sans tenir compte de l’ordre ni des accents', () => {
    expect(cleNom('BELHADI', 'Mohammed Amine')).toBe(cleNom('Mohammed Amine', 'belhadi'));
    expect(cleNom('RAFANOMEZANTSOA', 'Saïna')).toBe(cleNom('Rafanomezantsoa', 'Saina'));
    expect(cleNom('ARBAOUI', 'Hanane')).not.toBe(cleNom('ARBAOUI', 'Kaouthar'));
  });
});

describe('valeurs non reconnues (v66)', () => {
  it('une cellule remplie mais illisible est signalée, jamais appliquée', async () => {
    const { anomaliesLigne, emailValide } = await import('./import-employes.util');
    expect(anomaliesLigne({ naissance: '31/31/1990', situation: 'Pacsé', enfants: 'deux', email: 'jean.dupont' })).toEqual([
      'Date de naissance « 31/31/1990 » illisible',
      'Situation familiale « Pacsé » non reconnue',
      "Nombre d'enfants « deux » illisible",
      'E-mail « jean.dupont » invalide',
    ]);
    expect(anomaliesLigne({ naissance: '03/11/1990', situation: 'Marié', enfants: 2, email: 'a@b.ma' })).toEqual([]);
    expect(anomaliesLigne({ naissance: 'Non renseigné', situation: '', enfants: null, email: '-' })).toEqual([]);
    expect(emailValide('jean.dupont@gmail.com')).toBe(true);
    expect(emailValide('jean dupont@gmail')).toBe(false);
  });

  it('la ligne porte ses anomalies et n’envoie pas un e-mail invalide', async () => {
    const { lireMatriceEmployes } = await import('./import-employes.util');
    const lecture = lireMatriceEmployes([
      ['Nom', 'Prénom', 'Date de naissance', 'Email'],
      ['ALAOUI', 'Sara', 'bientôt', 'sara@'],
    ]);
    const [l] = lecture.lignes;
    expect(l.emailPersonnel).toBe('');
    expect(l.anomalies).toEqual(['Date de naissance « bientôt » illisible', 'E-mail « sara@ » invalide']);
  });
});

describe('fichier « agents en formation » (v114)', () => {
  // En-tête du fichier fourni par le RH (agent_formation.xlsx).
  const FORMATION = [
    'Nom', 'Prénom', 'CIN / Identifiant', 'Date de naissance', 'Situation familiale',
    "Nombre d'enfants", 'Adresse', 'Email', 'Téléphone', 'Formation', 'TYPE DE FORMATION',
    'Date de début de formation', 'Page PDF', 'Observations / Contrôle',
  ];

  it('lit la formation, le type, le début et met la fin prévue un mois après', () => {
    const lecture = lireMatriceEmployes([
      FORMATION,
      ['BLENZ', 'Mohammed', 'F576678', '11/29/1996', 'Célibataire', null, 'Casablanca',
        'mohammed.blenz@hotmail.com', 690750273, 'Oui', 'formation non contractuelle', '11/18/2026', 1, null],
      ['JABBARI', 'Naima', 'F634600', new Date(Date.UTC(1989, 10, 7)), 'Marié(e)', 2, 'Rabat',
        'jabbari.naima@gmail.com', 661234567, 'Oui', 'formation contractuelle', '11/18/2026', 2, null],
    ]);
    expect(lecture.erreur).toBeNull();
    const [a, b] = lecture.lignes;
    expect(a.cin).toBe('F576678');
    expect(a.dateNaissance).toBe('1996-11-29');
    expect(a.telephone).toBe('0690750273');
    expect(a.enFormation).toBe(true);
    expect(a.typeFormation).toBe('non-contractuel');
    expect(a.dateDebutFormation).toBe('2026-11-18');
    expect(a.dateFinFormationPrevue).toBe('2026-12-18');
    expect(a.anomalies).toBeUndefined();
    expect(b.dateNaissance).toBe('1989-11-07');
    expect(b.typeFormation).toBe('contractuel');
    expect(b.situationFamiliale).toBe('MARIE');
    expect(b.nombreEnfants).toBe(2);
  });

  it('la colonne « Formation » ne prend ni le type ni la date', () => {
    const lecture = lireMatriceEmployes([
      ['Nom', 'Prénom', 'Type de formation', 'Date début formation', 'Formation'],
      ['TAZI', 'Sara', 'Non contractuel', '07/12/2026', 'Non'],
    ]);
    const [l] = lecture.lignes;
    expect(l.enFormation).toBe(false);
    expect(l.typeFormation).toBeNull();
    expect(l.dateDebutFormation).toBe('');
  });

  it('sans colonne « Formation », un type ou une date de début vaut « en formation »', () => {
    const lecture = lireMatriceEmployes([
      ['Nom', 'Prénom', 'Type de formation', 'Date de début de formation'],
      ['TAZI', 'Sara', 'Contractuelle', '07/12/2026'],
    ]);
    const [l] = lecture.lignes;
    expect(l.enFormation).toBe(true);
    expect(l.typeFormation).toBe('contractuel');
    // Sans preuve mois/jour, l'usage français (jour/mois) est gardé.
    expect(l.dateDebutFormation).toBe('2026-12-07');
    expect(l.dateFinFormationPrevue).toBe('2027-01-07');
  });

  it('un fichier sans colonne de formation reste lu comme avant', () => {
    const lecture = lireMatriceEmployes([
      ENTETE,
      [1, 'EL AMRANI', 'Sara', 'AB123', '03/11/2004', 'Célibataire', 0, 'Rabat', 'sara@mail.com', 612345678],
    ]);
    const [l] = lecture.lignes;
    expect(l.enFormation).toBeUndefined();
    expect(l.dateDebutFormation).toBeUndefined();
    expect(l.dateNaissance).toBe('2004-11-03');
  });

  it('signale une valeur de formation non reconnue', () => {
    const lecture = lireMatriceEmployes([
      ['Nom', 'Prénom', 'Formation', 'Type de formation'],
      ['TAZI', 'Sara', 'peut-être', 'stage'],
    ]);
    expect(lecture.lignes[0].anomalies).toEqual([
      'Formation « peut-être » non reconnue (Oui / Non)',
      'Type de formation « stage » non reconnu',
    ]);
  });

  it('ordre des dates : mois/jour seulement si le fichier le prouve', () => {
    expect(ordreDates(['11/29/1996', '3/17/1989', new Date()])).toBe('mj');
    expect(ordreDates(['06/05/2004', '07/08/2001'])).toBe('jm');
    expect(ordreDates(['29/11/1996', '11/29/1996'])).toBe('jm');
    expect(dateIso('6/5/2004', 'mj')).toBe('2004-06-05');
    expect(dateIso('6/5/2004')).toBe('2004-05-06');
  });

  it('valeurs de formation', () => {
    expect(ouiNon('Oui')).toBe(true);
    expect(ouiNon('NON')).toBe(false);
    expect(ouiNon('')).toBeNull();
    expect(typeFormationFichier('formation non contractuelle')).toBe('non-contractuel');
    expect(typeFormationFichier('Hors contrat')).toBe('non-contractuel');
    expect(typeFormationFichier('Formation contractuelle')).toBe('contractuel');
    expect(typeFormationFichier('non_contractuel')).toBe('non-contractuel');
    expect(finFormationPrevue('2027-01-31')).toBe('2027-02-28');
    expect(finFormationPrevue('2026-12-15')).toBe('2027-01-15');
  });
});
