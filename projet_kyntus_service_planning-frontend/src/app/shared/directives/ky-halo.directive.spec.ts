import { describe, expect, it } from 'vitest';
import { KY_HALO_CIBLES, KY_TILT_CIBLES, boutonSurvole, carteSurvolee, curseurFleche, curseurMain } from './ky-halo.directive';

function zone(html: string): HTMLElement {
  const div = document.createElement('div');
  div.innerHTML = html;
  document.body.appendChild(div);
  return div;
}

describe('carteSurvolee (v169)', () => {
  it('trouve la carte qui contient l’élément survolé', () => {
    const z = zone('<section class="ky-card"><p><span id="t">Texte</span></p></section>');
    expect(carteSurvolee(z.querySelector('#t'), z)?.className).toBe('ky-card');
    z.remove();
  });

  it('ignore les éléments hors carte et les zones exclues', () => {
    const z = zone('<p id="libre">Libre</p><div class="ku-kpi" data-ky-halo="off"><b id="exclu">1</b></div>');
    expect(carteSurvolee(z.querySelector('#libre'), z)).toBeNull();
    expect(carteSurvolee(z.querySelector('#exclu'), z)).toBeNull();
    z.remove();
  });

  it('ignore une carte située hors de la zone surveillée', () => {
    const dehors = zone('<div class="ku-card"><i id="d">x</i></div>');
    const z = zone('<p>zone</p>');
    expect(carteSurvolee(dehors.querySelector('#d'), z)).toBeNull();
    dehors.remove();
    z.remove();
  });

  it('ne vise que des classes de carte (aucun bouton ni champ)', () => {
    for (const s of KY_HALO_CIBLES.split(',')) {
      expect(s.startsWith('.')).toBe(true);
      expect(s).not.toMatch(/btn|button|input|select|modal/);
    }
  });
});

describe('boutonSurvole (v170)', () => {
  it('trouve le bouton principal survolé, même depuis son icône', () => {
    const z = zone('<button class="ky-btn-primary" id="b"><svg><path id="ic"></path></svg> Valider</button>');
    expect(boutonSurvole(z.querySelector('#ic'), z)?.id).toBe('b');
    z.remove();
  });

  it('ignore les boutons désactivés, secondaires ou exclus', () => {
    const z = zone(
      '<button class="ky-btn-primary" disabled><b id="d">x</b></button>' +
        '<button class="ky-btn-secondary"><b id="s">x</b></button>' +
        '<div data-ky-halo="off"><button class="ku-btn--primary"><b id="o">x</b></button></div>',
    );
    expect(boutonSurvole(z.querySelector('#d'), z)).toBeNull();
    expect(boutonSurvole(z.querySelector('#s'), z)).toBeNull();
    expect(boutonSurvole(z.querySelector('#o'), z)).toBeNull();
    z.remove();
  });

  it("n'incline que des cartes d'indicateurs déjà couvertes par le halo", () => {
    const halo = KY_HALO_CIBLES.split(',');
    for (const s of KY_TILT_CIBLES.split(',')) expect(halo).toContain(s);
  });
});

describe('curseur coloré (v175)', () => {
  it('dessine la flèche et la main à la couleur demandée, avec repli sur le curseur du système', () => {
    const f = curseurFleche('#3b6fb6');
    expect(f.startsWith('url("data:image/svg+xml,')).toBe(true);
    expect(decodeURIComponent(f)).toContain('fill="#3b6fb6"');
    expect(f.endsWith(', auto')).toBe(true);
    expect(curseurMain('#f59e0b').endsWith(', pointer')).toBe(true);
  });

  it("n'injecte rien d'autre qu'une couleur dans le dessin", () => {
    const f = decodeURIComponent(curseurFleche('red"/><script>'));
    expect(f).not.toContain('<script');
    expect(f).not.toContain('"/>"');
  });
});
