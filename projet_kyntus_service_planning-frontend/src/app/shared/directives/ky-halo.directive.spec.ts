import { describe, expect, it } from 'vitest';
import { KY_HALO_CIBLES, carteSurvolee } from './ky-halo.directive';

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
