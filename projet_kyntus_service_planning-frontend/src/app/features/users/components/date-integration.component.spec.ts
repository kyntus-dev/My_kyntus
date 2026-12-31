import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { DateIntegrationComponent } from './date-integration.component';

const url = '/api/planning/presences/integration/g1';
const infos = { enFormation: false, aEteEnFormation: true, dateAutomatique: '2026-12-11', dateSaisie: null, dateEntree: '2026-11-17' };

describe('v202 — date d’intégration en production', () => {
  function creer() {
    TestBed.configureTestingModule({ imports: [DateIntegrationComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    const f = TestBed.createComponent(DateIntegrationComponent);
    f.componentRef.setInput('guid', 'g1');
    f.detectChanges();
    return { f, http: TestBed.inject(HttpTestingController), el: f.nativeElement as HTMLElement };
  }

  it('affiche la date automatique sans rien enregistrer, puis envoie la date saisie', async () => {
    const { f, http, el } = creer();
    http.expectOne(url).flush(infos);
    f.detectChanges();
    expect(el.textContent).toContain('11/12/2026');
    expect(el.querySelector('input')!.value).toBe('');
    http.verify();

    f.componentInstance.valeur.set('2026-12-17');
    const p = f.componentInstance.enregistrer('2026-12-17');
    const r = http.expectOne(url);
    expect(r.request.method).toBe('PUT');
    expect(r.request.body).toEqual({ date: '2026-12-17' });
    r.flush({ ...infos, dateSaisie: '2026-12-17' });
    await p;
    f.detectChanges();
    expect(el.textContent).toContain('Revenir à la date automatique');
  });

  it('invisible si jamais en formation, ou sans le droit', () => {
    const { f, http, el } = creer();
    http.expectOne(url).flush({ ...infos, aEteEnFormation: false });
    f.detectChanges();
    expect(el.querySelector('input')).toBeNull();
  });
});
