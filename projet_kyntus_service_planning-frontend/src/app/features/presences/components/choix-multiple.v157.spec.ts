import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ChoixMultipleComponent, type OptionChoix } from './choix-multiple.component';

@Component({
  standalone: true,
  imports: [ChoixMultipleComponent],
  template: `<app-choix-multiple titre="Rôles" tous="Tous les rôles" pluriel="rôles"
               [options]="options" [valeurs]="valeurs()" (valeursChange)="valeurs.set($event)" />
             <button id="dehors" type="button">dehors</button>`,
})
class HoteComponent {
  readonly options: OptionChoix[] = [
    { valeur: 'pilote', libelle: 'Pilotes' },
    { valeur: 'rp', libelle: 'RP' },
    { valeur: 'superviseur', libelle: 'Superviseurs' },
  ];
  readonly valeurs = signal<string[]>(['pilote']);
}

describe('v157 — liste à choix multiple des filtres de l’export paie', () => {
  async function monter() {
    await TestBed.configureTestingModule({ imports: [HoteComponent] }).compileComponents();
    const f = TestBed.createComponent(HoteComponent);
    f.detectChanges();
    await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    const bouton = () => el.querySelector('.pze-multi-bouton') as HTMLButtonElement;
    const cases = () => Array.from(el.querySelectorAll<HTMLInputElement>('.pze-multi-liste input[type=checkbox]'));
    const ouvrir = () => { bouton().click(); f.detectChanges(); };
    const cocher = (i: number, c: boolean) => {
      const x = cases()[i];
      x.checked = c;
      x.dispatchEvent(new Event('change'));
      f.detectChanges();
    };
    return { f, el, bouton, cases, ouvrir, cocher };
  }

  it('affiche le choix unique par son libellé, puis le nombre de choix', async () => {
    const t = await monter();
    expect(t.bouton().textContent?.trim()).toBe('Pilotes');
    t.ouvrir();
    expect(t.cases().map((c) => c.checked)).toEqual([true, false, false]);
    t.cocher(2, true);
    expect(t.f.componentInstance.valeurs()).toEqual(['pilote', 'superviseur']);
    expect(t.bouton().textContent?.trim()).toBe('2 rôles');
  });

  it('garde l’ordre des options quel que soit l’ordre des clics', async () => {
    const t = await monter();
    t.ouvrir();
    t.cocher(0, false);
    t.cocher(2, true);
    t.cocher(1, true);
    expect(t.f.componentInstance.valeurs()).toEqual(['rp', 'superviseur']);
  });

  it('« Tous » retire tous les choix (aucun filtre)', async () => {
    const t = await monter();
    t.ouvrir();
    (t.el.querySelector('.pze-multi-liste .ku-btn--ghost') as HTMLButtonElement).click();
    t.f.detectChanges();
    expect(t.f.componentInstance.valeurs()).toEqual([]);
    expect(t.bouton().textContent?.trim()).toBe('Tous les rôles');
  });

  it('se ferme quand on clique ailleurs', async () => {
    const t = await monter();
    t.ouvrir();
    expect(t.el.querySelector('.pze-multi-liste')).not.toBeNull();
    (t.el.querySelector('#dehors') as HTMLButtonElement).click();
    t.f.detectChanges();
    expect(t.el.querySelector('.pze-multi-liste')).toBeNull();
  });
});
