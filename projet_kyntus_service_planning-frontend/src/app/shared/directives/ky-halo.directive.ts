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
  '.acc-kpi',
  '.acc-carte',
  '.acc-raccourci',
  // v171 — grands titres en carte (toutes les pages) et cartes du gabarit commun
  '.kyntus-page-header',
  '.ku-hero',
  '.ky-entete',
  '.kyntus-dashboard-header',
  '.pv-header',
  '.acc-tete-texte',
  '.kh-kpi',
  '.kh-carte',
].join(',');

/** v170 — Cartes d'indicateurs qui s'inclinent légèrement vers le curseur. */
export const KY_TILT_CIBLES = ['.ku-kpi', '.kpi-card', '.ky-stat-card', '.acc-kpi', '.kh-kpi'].join(',');

/** v170 — Boutons principaux attirés de quelques pixels vers le curseur. */
export const KY_MAG_CIBLES = [
  '.ky-btn-primary',
  '.ku-btn--primary',
  '.prime-btn-primary',
  '.btn-primary',
].join(',');

/** Inclinaison maximale des cartes (degrés) et déplacement maximal des boutons (pixels). */
const TILT_MAX = 3;
const MAG_MAX = 3;

/** Image SVG d'un curseur, prête pour la propriété CSS « cursor » (avec repli sur le curseur du système). */
function urlCurseur(svg: string, x: number, y: number, repli: string): string {
  return `url("data:image/svg+xml,${encodeURIComponent(svg)}") ${x} ${y}, ${repli}`;
}

/** Flèche pleine de la couleur donnée, bordée de blanc (lisible sur fond clair comme sombre). */
export function curseurFleche(couleur: string): string {
  const c = couleur.replace(/[^#a-zA-Z0-9(),.%\s-]/g, '');
  return urlCurseur(
    `<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><path d="M4 2.5 19 14l-6.6 1 3.9 7.1-2.7 1.4-3.8-7.2L4 20.6z" fill="${c}" stroke="#fff" stroke-width="1.6" stroke-linejoin="round"/></svg>`,
    4, 3, 'auto',
  );
}

/** Main (éléments cliquables) de la couleur donnée. */
export function curseurMain(couleur: string): string {
  const c = couleur.replace(/[^#a-zA-Z0-9(),.%\s-]/g, '');
  return urlCurseur(
    `<svg xmlns="http://www.w3.org/2000/svg" width="26" height="26" viewBox="0 0 24 24"><g fill="#fff" stroke="${c}" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M18 11a2 2 0 1 1 4 0v3a8 8 0 0 1-8 8h-2c-2.8 0-4.5-.86-6-2.34l-3.6-3.6a2 2 0 0 1 2.83-2.82L7 15V4a2 2 0 0 1 4 0v5.5a2 2 0 0 1 3 0V10a2 2 0 0 1 4 0z"/></g></svg>`,
    9, 2, 'pointer',
  );
}

/** Couleur d'un élément : la variable --ky-accent (héritée), ou '' si aucune n'est définie. */
export function couleurDe(el: Element, doc: Document): string {
  return doc.defaultView?.getComputedStyle(el).getPropertyValue('--ky-accent').trim() ?? '';
}

/** En dessous de cette taille, l'élément n'est pas une carte (puce, bouton) : pas de halo. */
const TAILLE_MIN = { largeur: 40, hauteur: 30 };

/** Renvoie la carte survolée, ou null si la souris n'est sur aucune carte (ou sur une zone exclue). */
export function carteSurvolee(cible: EventTarget | null, zone: HTMLElement): HTMLElement | null {
  const el = cible instanceof Element ? cible : null;
  if (!el || el.closest('[data-ky-halo="off"]')) return null;
  const carte = el.closest<HTMLElement>(KY_HALO_CIBLES);
  return carte && zone.contains(carte) ? carte : null;
}

/** Renvoie le bouton principal survolé (actif), ou null. Mêmes exclusions que le halo. */
export function boutonSurvole(cible: EventTarget | null, zone: HTMLElement): HTMLElement | null {
  const el = cible instanceof Element ? cible : null;
  if (!el || el.closest('[data-ky-halo="off"]')) return null;
  const bouton = el.closest<HTMLElement>(KY_MAG_CIBLES);
  if (!bouton || !zone.contains(bouton)) return null;
  if (bouton.matches(':disabled, [aria-disabled="true"]')) return null;
  return bouton;
}

/**
 * v169 — Halo lumineux qui suit la souris sur les cartes de la zone hôte (posé sur le contenu du shell).
 *
 * Un seul calque `position: fixed` est placé au-dessus de la carte survolée : les cartes elles-mêmes
 * ne sont jamais modifiées (ni classe, ni style, ni position), ce qui évite tout effet de bord sur la
 * mise en page des écrans. Les écouteurs tournent hors de la zone Angular et sont limités à une mise
 * à jour par image : aucune détection de changement n'est déclenchée par la souris.
 * Écrans tactiles : rien n'est installé. Le calque est sous la barre du haut, les menus et les fenêtres.
 *
 * v170 — Même écouteur, deux effets de plus, uniquement pendant le survol :
 * - carte d'indicateur : attribut `data-ky-tilt` + variables `--ky-rx/--ky-ry` (inclinaison 3D) ;
 * - bouton principal : attribut `data-ky-mag` + variables `--ky-mx/--ky-my` (aimant).
 * Le dessin est fait par la feuille kyntus-horizon.css ; tout est retiré dès que la souris s'en va.
 * Ni classe, ni contenu, ni gestionnaire de clic de l'élément ne sont touchés. Désactivé si
 * l'utilisateur a demandé moins d'animations.
 *
 * v175 — Curseur coloré, sans anneau : la flèche (et la main sur ce qui est cliquable) prend la
 * couleur de ce qu'elle survole (variable CSS --ky-accent, héritée : carte, bouton, badge…).
 * Le dessin est une petite image SVG posée en variables CSS sur la zone hôte (voir
 * kyntus-horizon.css) ; le halo des cartes prend la couleur de la carte.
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
  private cible: Element | null = null;
  private cibleCouleur: Element | null = null;
  private couleurCurseur = '';
  private carteCouleur: HTMLElement | null = null;
  private carte: HTMLElement | null = null;
  private bouton: HTMLElement | null = null;
  private incline: HTMLElement | null = null;
  private aimante: HTMLElement | null = null;
  private mouvement = true;
  private image = 0;
  private x = 0;
  private y = 0;
  private readonly rayons = new WeakMap<HTMLElement, string>();
  private readonly retraits: Array<() => void> = [];

  ngOnInit(): void {
    const vue = this.doc?.defaultView;
    if (!vue || !this.doc.body) return;
    if (typeof vue.matchMedia === 'function' && !vue.matchMedia('(hover: hover) and (pointer: fine)').matches) return;

    this.mouvement = !(typeof vue.matchMedia === 'function' && vue.matchMedia('(prefers-reduced-motion: reduce)').matches);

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
        this.cible = e.target instanceof Element ? e.target : null;
        this.carte = carteSurvolee(e.target, this.hote);
        this.bouton = this.mouvement ? boutonSurvole(e.target, this.hote) : null;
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
    this.relacher();
    this.calque?.remove();
    this.calque = null;
    this.hote.style.removeProperty('--ky-curseur-fleche');
    this.hote.style.removeProperty('--ky-curseur-main');
  }

  private ecouter(cible: EventTarget, type: string, fn: EventListener, options?: AddEventListenerOptions): void {
    cible.addEventListener(type, fn, options);
    this.retraits.push(() => cible.removeEventListener(type, fn, options));
  }

  private peindre(): void {
    this.image = 0;
    this.aimanter();
    this.peindreCurseur();
    const calque = this.calque;
    const carte = this.carte;
    if (!calque) return;
    if (!carte || !carte.isConnected) {
      this.masquerHalo();
      return;
    }
    const r = carte.getBoundingClientRect();
    if (r.width < TAILLE_MIN.largeur || r.height < TAILLE_MIN.hauteur) {
      this.masquerHalo();
      return;
    }
    this.incliner(carte, r);
    const s = calque.style;
    s.left = `${r.left}px`;
    s.top = `${r.top}px`;
    s.width = `${r.width}px`;
    s.height = `${r.height}px`;
    s.borderRadius = this.rayon(carte);
    if (carte !== this.carteCouleur) {
      this.carteCouleur = carte;
      const couleur = couleurDe(carte, this.doc);
      if (couleur) s.setProperty('--ky-halo-couleur', couleur);
    }
    s.setProperty('--ky-hx', `${this.x - r.left}px`);
    s.setProperty('--ky-hy', `${this.y - r.top}px`);
    calque.classList.add('ky-halo--on');
  }

  /** Curseur à la couleur de l'élément survolé (calculé seulement quand l'élément change). */
  private peindreCurseur(): void {
    const cible = this.cible;
    if (!cible || cible === this.cibleCouleur) return;
    this.cibleCouleur = cible;
    const couleur = couleurDe(cible, this.doc);
    if (!couleur || couleur === this.couleurCurseur) return;
    this.couleurCurseur = couleur;
    this.hote.style.setProperty('--ky-curseur-fleche', curseurFleche(couleur));
    this.hote.style.setProperty('--ky-curseur-main', curseurMain(couleur));
  }

  /** Fin de survol de la zone (sortie, défilement, perte du focus) : tout est retiré. */
  private cacher(): void {
    this.cibleCouleur = null;
    this.bouton = null;
    this.masquerHalo();
    this.relacher();
  }

  /** La souris n'est plus sur une carte : halo et inclinaison retirés (le bouton survolé garde son effet). */
  private masquerHalo(): void {
    this.carte = null;
    this.calque?.classList.remove('ky-halo--on');
    this.lacher(this.incline, 'data-ky-tilt', '--ky-rx', '--ky-ry');
    this.incline = null;
  }

  /** Inclinaison de la carte d'indicateur survolée (calculée sur le rectangle déjà mesuré). */
  private incliner(carte: HTMLElement, r: DOMRect): void {
    const cible = this.mouvement && carte.matches(KY_TILT_CIBLES) ? carte : null;
    if (cible !== this.incline) {
      this.lacher(this.incline, 'data-ky-tilt', '--ky-rx', '--ky-ry');
      this.incline = cible;
      cible?.setAttribute('data-ky-tilt', '');
    }
    if (!cible) return;
    const px = Math.min(Math.max((this.x - r.left) / r.width, 0), 1) - 0.5;
    const py = Math.min(Math.max((this.y - r.top) / r.height, 0), 1) - 0.5;
    cible.style.setProperty('--ky-rx', `${(-py * 2 * TILT_MAX).toFixed(2)}deg`);
    cible.style.setProperty('--ky-ry', `${(px * 2 * TILT_MAX).toFixed(2)}deg`);
  }

  /** Effet aimant sur le bouton principal survolé. */
  private aimanter(): void {
    const bouton = this.bouton && this.bouton.isConnected ? this.bouton : null;
    if (bouton !== this.aimante) {
      this.lacher(this.aimante, 'data-ky-mag', '--ky-mx', '--ky-my');
      this.aimante = bouton;
      bouton?.setAttribute('data-ky-mag', '');
    }
    if (!bouton) return;
    const r = bouton.getBoundingClientRect();
    if (!r.width || !r.height) return;
    const dx = ((this.x - r.left) / r.width - 0.5) * 2;
    const dy = ((this.y - r.top) / r.height - 0.5) * 2;
    bouton.style.setProperty('--ky-mx', `${(Math.max(-1, Math.min(1, dx)) * MAG_MAX).toFixed(1)}px`);
    bouton.style.setProperty('--ky-my', `${(Math.max(-1, Math.min(1, dy)) * MAG_MAX).toFixed(1)}px`);
  }

  /** Retire les effets posés (fin de survol, défilement, destruction). */
  private relacher(): void {
    this.lacher(this.incline, 'data-ky-tilt', '--ky-rx', '--ky-ry');
    this.lacher(this.aimante, 'data-ky-mag', '--ky-mx', '--ky-my');
    this.incline = null;
    this.aimante = null;
  }

  private lacher(el: HTMLElement | null, attribut: string, ...variables: string[]): void {
    if (!el) return;
    el.removeAttribute(attribut);
    variables.forEach((v) => el.style.removeProperty(v));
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
