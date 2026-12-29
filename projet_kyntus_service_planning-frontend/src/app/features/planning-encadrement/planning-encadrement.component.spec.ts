import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { PlanningEncadrementComponent } from './planning-encadrement.component';
import { PlanningEncadrementService } from '../../core/services/planning-encadrement.service';
import { PALETTE_ACTIVITES } from './planning-encadrement.util';

/** v103 — Les cases travaillées et les noms portent la couleur de l'activité, sans liste de pôles. */
describe('Planning managérial — rendu', () => {
  const jours = ['2026-12-07', '2026-12-08', '2026-12-09', '2026-12-10', '2026-12-11', '2026-12-12'];
  const semaine = {
    poleId: 0, lundi: jours[0], statut: 'Brouillon', jours, visible: true, alertes: [], feries: [], ouvertureId: 1, finDeServiceId: 2,
    horaires: [
      { id: 1, libelle: 'Ouverture', debut: '07:00', fin: '15:00', minSemaine: 1, minSamedi: 0, ordre: 0 },
      { id: 2, libelle: 'Fermeture', debut: '13:00', fin: '21:00', minSemaine: 1, minSamedi: 0, ordre: 1 },
    ],
    lignes: [
      { userId: 1, nom: 'A', role: 'RP', groupeSamedi: 1, ouvertures: 3, finsDeService: 2, activite: 'INEO',
        cases: jours.map((jour, i) => ({ jour, horaireId: i % 2 ? 2 : 1, statut: i === 5 ? 'Repos' : 'Travail', manuel: false })) },
      { userId: 2, nom: 'B', role: 'Formateur', groupeSamedi: 2, ouvertures: 2, finsDeService: 3, activite: 'Formation',
        cases: jours.map((jour, i) => ({ jour, horaireId: i % 2 ? 1 : 2, statut: 'Travail', manuel: false })) },
    ],
  };

  async function rendre() {
    TestBed.configureTestingModule({
      imports: [PlanningEncadrementComponent],
      providers: [{ provide: PlanningEncadrementService, useValue: {
        poles: () => of({ poles: [{ id: 0, nom: 'Planning managérial' }], peutModifier: true, peutConfigurer: true }),
        semaine: () => of(semaine), config: () => of({ poleId: 0, horaires: [], membres: [] }), candidats: () => of([]),
      } }],
    });
    const f = TestBed.createComponent(PlanningEncadrementComponent);
    for (let i = 0; i < 3; i++) { f.detectChanges(); await f.whenStable(); }
    return f.nativeElement as HTMLElement;
  }

  it('colore chaque case travaillée et chaque nom à la couleur de l’activité', async () => {
    const el = await rendre();
    const lignes = Array.from(el.querySelectorAll('tbody tr')) as HTMLElement[];
    expect(lignes.length).toBe(2);
    const [formation, ineo] = [PALETTE_ACTIVITES[0], PALETTE_ACTIVITES[1]]; // ordre alphabétique : Formation, INEO
    const cases = (tr: HTMLElement) => Array.from(tr.querySelectorAll('td.pen-cell')) as HTMLElement[];
    const nom = (tr: HTMLElement) => tr.querySelector('td.pen-name') as HTMLElement;
    expect(nom(lignes[0]).style.getPropertyValue('--act')).toBe(ineo);
    expect(nom(lignes[1]).style.getPropertyValue('--act')).toBe(formation);
    expect(cases(lignes[0]).slice(0, 5).every((td) => td.classList.contains('has-act') && td.style.getPropertyValue('--act') === ineo)).toBe(true);
    // Le repos garde sa couleur de statut.
    expect(cases(lignes[0])[5].classList.contains('has-act')).toBe(false);
    expect(cases(lignes[1]).every((td) => td.style.getPropertyValue('--act') === formation)).toBe(true);
  });

  it('n’affiche plus de liste des pôles ni de colonne de rotation hebdomadaire', async () => {
    const el = await rendre();
    expect(el.querySelector('select[aria-label="Pôle"]')).toBeNull();
    expect(Array.from(el.querySelectorAll('thead th')).some((th) => th.textContent?.includes('Rotation'))).toBe(false);
    expect(el.textContent).toContain('Activités');
  });

  it('v204 : modèle, activité des membres et choix d’une case par activité', async () => {
    const base = { minSemaine: 1, minSamedi: 0 };
    const horaires = [
      { id: 1, activite: 'Malfaçons', libelle: '8h', debut: '08:00', fin: '17:00', ordre: 0, ...base },
      { id: 2, activite: 'Superviseurs', libelle: 'Fixe', debut: '09:00', fin: '18:00', ordre: 1, ...base },
    ];
    const membres = [{ userId: 1, nom: 'A', role: 'Superviseur', groupeSamedi: 1, horaireFixeId: 1 }, { userId: 2, nom: 'B', role: 'Superviseur', groupeSamedi: 2 }];
    let config: unknown = { poleId: -10, horaires: [], membres };
    const envoyes: unknown[] = [];
    TestBed.configureTestingModule({
      imports: [PlanningEncadrementComponent],
      providers: [{ provide: PlanningEncadrementService, useValue: {
        poles: () => of({ poles: [{ id: -10, nom: 'KYNTUS BYTEL' }], peutModifier: true, peutConfigurer: true }),
        semaine: () => of({ ...semaine, poleId: -10, horaires, peutConfigurer: true, lignes: semaine.lignes.map((l) => ({ ...l, modifiable: true })) }),
        config: () => of(config), candidats: () => of([]), responsables: () => of({ responsables: [], candidats: [] }),
        enregistrerHoraires: (_: number, h: unknown) => { envoyes.push(h); config = { poleId: -10, horaires, membres }; return of(config); },
      } }],
    });
    const f = TestBed.createComponent(PlanningEncadrementComponent);
    const c = f.componentInstance;
    const stable = async () => { for (let i = 0; i < 3; i++) { f.detectChanges(); await f.whenStable(); } };
    const el = f.nativeElement as HTMLElement;
    await stable();
    expect(Array.from(el.querySelectorAll('td.pen-cell optgroup')).slice(0, 2).map((o) => (o as HTMLOptGroupElement).label)).toEqual(['Malfaçons', 'Superviseurs']);

    await c.changerOnglet('horaires');
    await stable();
    expect(el.textContent).toContain('Remplir avec le modèle Kyntus Bytel');
    c.remplirModele();
    await stable();
    expect(el.querySelectorAll('.pen-conf tbody tr').length).toBe(9);
    expect(envoyes.length).toBe(0);
    await c.enregistrerHoraires();
    expect((envoyes[0] as unknown[]).length).toBe(9);

    await c.changerOnglet('membres');
    await stable();
    expect(el.querySelector('select[aria-label="Activité de B"]')).not.toBeNull();
    expect(c.nomsSansActivite()).toBe('B');
    c.proposerActivites();
    expect(c.membres()[1].activitePlanning).toBe('Superviseurs');
    // Changer d'activité retire l'horaire fixe d'une autre activité.
    c.changerActivite(1, 'Superviseurs');
    expect(c.membres()[0]).toMatchObject({ activitePlanning: 'Superviseurs', horaireFixeId: null });
  });
});
