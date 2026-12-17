import { Directive, ElementRef, NgZone, OnDestroy, OnInit, inject } from '@angular/core';
import { DOCUMENT } from '@angular/common';

/**
 * v169 — Cartes qui reçoivent le halo au survol. Ce sont les classes de carte déjà utilisées par
 * les écrans : aucun gabarit n'est modifié. Une zone peut s'en exclure avec `data-ky-halo="off"`.
 */
export const KY_HALO_CIBLES = [
  '.ky-card',
  '.ku-card',
  '.ku-kpi',
  '.kpi-card',
  '.ky-stat-card',
  '.detail-card',
  '.settings-card',
  '.guide-card',
  '.table-card',
  '.perf-card',
  '.info-tile',
  '.choice-card',
  '.ud3-kpi',
  '.ud3-carte',
  '.ud2-tuile',
].join(',');

/** En dessous de cette taille, l'élément n'est pas une carte (puce, bouton) : pas de halo. */
const TAILLE_MIN = { largeur: 40, hauteur: 30 };

/** Renvoie la carte survolée, ou null si la souris n'est sur aucune carte (ou sur une zone exclue). */
export function carteSurvolee(cible: EventTarget | null, zone: HTMLElement): HTMLElement | null {
  const el = cible instanceof Element ? cible : null;
  if (!el || el.closest('[data-ky-halo="off"]')) return null;
  const carte = el.closest<HTMLElement>(KY_HALO_CIBLES);
  return carte && zone.contains(carte) ? carte : null;
}

/**
 * v169 — Halo lumineux qui suit la souris sur les cartes de la zone hôte (posé sur le contenu du shell).
 *
 * Un seul calque `position: fixed` est placé au-dessus de la carte survolée : les cartes elles-mêmes
 * ne sont jamais modifiées (ni classe, ni style, ni position), ce qui évite tout effet de bord sur la
 * mise en page des écrans. Les écouteurs tournent hors de la zone Angular et sont limités à une mise
 * à jour par image : aucune détection de changement n'est déclenchée par la souris.
 * Écrans tactiles : rien n'est installé. Le calque est sous la barre du haut, les menus et les fenêtres.
 */
@Directive({
  selector: '[kyHalo]',
  standalone: true,
})
export class KyHaloDirective implements OnInit, OnDestroy {
  private readonly zone = inject(NgZone);
  private readonly doc = inject(DOCUMENT);
  private readonly hote: HTMLElement = inject(ElementRef<HTMLElement>).nativeElement;

  private calque: HTMLDivElement | null = null;
  private carte: HTMLElement | null = null;
  private image = 0;
  private x = 0;
  private y = 0;
  private readonly rayons = new WeakMap<HTMLElement, string>();
  private readonly retraits: Array<() => void> = [];

  ngOnInit(): void {
    const vue = this.doc?.defaultView;
    if (!vue || !this.doc.body) return;
    if (typeof vue.matchMedia === 'function' && !vue.matchMedia('(hover: hover) and (pointer: fine)').matches) return;

    this.zone.runOutsideAngular(() => {
      const calque = this.doc.createElement('div');
      calque.className = 'ky-halo';
      calque.setAttribute('aria-hidden', 'true');
      this.doc.body.appendChild(calque);
      this.calque = calque;

      const bouger = (e: PointerEvent) => {
        if (e.pointerType && e.pointerType !== 'mouse') return;
        this.x = e.clientX;
        this.y = e.clientY;
        this.carte = carteSurvolee(e.target, this.hote);
        if (!this.image) this.image = vue.requestAnimationFrame(() => this.peindre());
      };
      const cacher = () => this.cacher();

      this.ecouter(this.hote, 'pointermove', bouger as EventListener, { passive: true });
      this.ecouter(this.hote, 'pointerleave', cacher, { passive: true });
      this.ecouter(vue, 'scroll', cacher, { passive: true, capture: true });
      this.ecouter(vue, 'blur', cacher);
    });
  }

  ngOnDestroy(): void {
    if (this.image) this.doc?.defaultView?.cancelAnimationFrame(this.image);
    this.retraits.forEach((retirer) => retirer());
    this.retraits.length = 0;
    this.calque?.remove();
    this.calque = null;
  }

  private ecouter(cible: EventTarget, type: string, fn: EventListener, options?: AddEventListenerOptions): void {
    cible.addEventListener(type, fn, options);
    this.retraits.push(() => cible.removeEventListener(type, fn, options));
  }

  private peindre(): void {
    this.image = 0;
    const calque = this.calque;
    const carte = this.carte;
    if (!calque) return;
    if (!carte || !carte.isConnected) {
      this.cacher();
      return;
    }
    const r = carte.getBoundingClientRect();
    if (r.width < TAILLE_MIN.largeur || r.height < TAILLE_MIN.hauteur) {
      this.cacher();
      return;
    }
    const s = calque.style;
    s.left = `${r.left}px`;
    s.top = `${r.top}px`;
    s.width = `${r.width}px`;
    s.height = `${r.height}px`;
    s.borderRadius = this.rayon(carte);
    s.setProperty('--ky-hx', `${this.x - r.left}px`);
    s.setProperty('--ky-hy', `${this.y - r.top}px`);
    calque.classList.add('ky-halo--on');
  }

  private cacher(): void {
    this.carte = null;
    this.calque?.classList.remove('ky-halo--on');
  }

  /** Arrondi de la carte, lu une fois par carte (le calque épouse ses coins). */
  private rayon(carte: HTMLElement): string {
    let rayon = this.rayons.get(carte);
    if (rayon === undefined) {
      rayon = this.doc.defaultView?.getComputedStyle(carte).borderRadius ?? '';
      this.rayons.set(carte, rayon);
    }
    return rayon;
  }
}
