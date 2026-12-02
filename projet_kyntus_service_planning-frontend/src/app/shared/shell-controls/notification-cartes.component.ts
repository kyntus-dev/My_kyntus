import { ChangeDetectionStrategy, Component, DestroyRef, effect, inject, signal, untracked } from '@angular/core';
import {
  KyntusNotificationHubService,
  type KyntusNotification,
} from '../../core/notifications/kyntus-notification-hub.service';
import { KyntusSessionService } from '../../core/session/kyntus-session.service';
import { KyntusThemeService } from '../../core/theme/kyntus-theme.service';
import { cleContenu, depuis, expediteur, type ExpediteurNotification } from '../../core/notifications/app-notification.util';
import { ICONE_MARQUER, ICONE_MASQUER, ICONE_SUPPRIMER, fondPastille, iconeModule } from './notification-visuel';

interface Carte {
  n: KyntusNotification;
  exp: ExpediteurNotification;
  timer?: ReturnType<typeof setTimeout>;
}

/** Notifications déjà présentes au démarrage (chargement initial) : pas de carte pour elles. */
const DELAI_DEMARRAGE_MS = 12_000;
/** Laisse le temps à la version enregistrée (avec l'auteur) d'arriver. */
const DELAI_AFFICHAGE_MS = 1_200;
const DUREE_CARTE_MS = 9_000;
const CARTES_MAX = 3;
const AGE_MAX_MS = 24 * 3600 * 1000;

/**
 * v109 — Carte de notification à l'arrivée, sur le modèle d'Outlook : la personne qui a fait l'action
 * (pastille et nom), le titre, le message, et trois actions : Supprimer, Marquer comme lu, Masquer.
 * Un clic sur la carte ouvre la page concernée. Toutes les rubriques passent par ici (planning,
 * congés, demandes exceptionnelles, présences, documents, formations, PRIME, parrainage…).
 */
@Component({
  selector: 'ky-notification-cartes',
  standalone: true,
  template: `
    <section class="kc-pile" aria-label="Nouvelles notifications" aria-live="polite">
      @for (c of cartes(); track c.n.id) {
        <article class="kc-carte" role="status" (mouseenter)="suspendre(c)" (mouseleave)="reprendre(c)" (focusin)="suspendre(c)" (focusout)="reprendre(c)">
          <header class="kc-tete">
            <img [src]="logo()" alt="" class="kc-logo" />
            <span class="kc-appli">My-Kyntus</span>
            <span class="kc-quand">{{ quand(c.n) }}</span>
            <button type="button" class="kc-fermer" (click)="masquer(c)" title="Masquer" aria-label="Masquer la notification">
              <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round">@for (d of iconeMasquer; track $index) { <path [attr.d]="d" /> }</svg>
            </button>
          </header>
          <button type="button" class="kc-corps" (click)="ouvrir(c)" title="Ouvrir la page concernée">
            <span class="kc-pastille" [style.background]="c.exp.initiales ? fond(c.exp.teinte) : null" [class.is-module]="!c.exp.initiales" aria-hidden="true">
              @if (c.exp.initiales) { {{ c.exp.initiales }} } @else {
                <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">@for (d of icone(c.n); track $index) { <path [attr.d]="d" /> }</svg>
              }
            </span>
            <span class="kc-texte">
              <strong class="kc-nom">{{ c.exp.nom }}</strong>
              <span class="kc-titre">{{ c.n.title }}</span>
              <span class="kc-message">{{ c.n.body }}</span>
            </span>
          </button>
          <footer class="kc-actions">
            <button type="button" class="kc-action" (click)="supprimer(c)">
              <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round">@for (d of iconeSupprimer; track $index) { <path [attr.d]="d" /> }</svg>
              Supprimer
            </button>
            <button type="button" class="kc-action" (click)="marquer(c)" title="Marquer comme lu">
              <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round">@for (d of iconeMarquer; track $index) { <path [attr.d]="d" /> }</svg>
              Marquer lu
            </button>
            <button type="button" class="kc-action" (click)="masquer(c)">
              <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round">@for (d of iconeMasquer; track $index) { <path [attr.d]="d" /> }</svg>
              Masquer
            </button>
          </footer>
        </article>
      }
    </section>
  `,
  styles: [`
    .kc-pile { position: fixed; right: 18px; bottom: 18px; z-index: 10050; display: flex; flex-direction: column; gap: 10px;
      width: min(372px, calc(100vw - 24px)); pointer-events: none; }
    .kc-carte { pointer-events: auto; background: #f3f4f6; color: #111827; border: 1px solid rgba(17, 24, 39, .10); border-radius: 10px;
      box-shadow: 0 12px 32px rgba(15, 23, 42, .22), 0 2px 6px rgba(15, 23, 42, .10); overflow: hidden;
      animation: kc-entree .22s cubic-bezier(.2, .8, .2, 1); font-family: inherit; }
    @keyframes kc-entree { from { transform: translateX(24px); opacity: 0; } to { transform: none; opacity: 1; } }
    @media (prefers-reduced-motion: reduce) { .kc-carte { animation: none; } }
    .kc-tete { display: flex; align-items: center; gap: 8px; padding: 10px 10px 0 14px; font-size: 12.5px; }
    .kc-logo { width: 16px; height: 16px; object-fit: contain; }
    .kc-appli { font-weight: 600; }
    .kc-quand { color: #6b7280; }
    .kc-quand::before { content: "·"; margin-right: 8px; }
    .kc-fermer { margin-left: auto; width: 28px; height: 28px; display: grid; place-items: center; border: 0; border-radius: 6px;
      background: transparent; color: #374151; cursor: pointer; }
    .kc-fermer svg { width: 15px; height: 15px; }
    .kc-fermer:hover { background: rgba(17, 24, 39, .08); }
    .kc-corps { width: 100%; display: flex; gap: 14px; align-items: flex-start; padding: 12px 16px 14px; border: 0; background: transparent;
      text-align: left; font: inherit; color: inherit; cursor: pointer; }
    .kc-corps:hover .kc-titre { text-decoration: underline; text-underline-offset: 2px; }
    .kc-pastille { flex: none; width: 52px; height: 52px; border-radius: 50%; display: grid; place-items: center; color: #fff;
      font-size: 18px; font-weight: 700; letter-spacing: .02em; }
    .kc-pastille.is-module { background: #a3acb9; }
    .kc-pastille svg { width: 24px; height: 24px; }
    .kc-texte { min-width: 0; display: flex; flex-direction: column; gap: 3px; padding-top: 2px; }
    .kc-nom { font-size: 15px; font-weight: 700; line-height: 1.25; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .kc-titre { font-size: 14px; line-height: 1.3; }
    .kc-message { font-size: 13.5px; line-height: 1.4; color: #4b5563; display: -webkit-box; -webkit-line-clamp: 3; -webkit-box-orient: vertical; overflow: hidden; }
    .kc-actions { display: grid; grid-template-columns: repeat(3, 1fr); gap: 8px; padding: 0 12px 12px; }
    .kc-action { display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 6px; min-height: 58px; padding: 8px 4px;
      border: 1px solid rgba(17, 24, 39, .08); border-radius: 6px; background: #fff; color: #111827; font: inherit; font-size: 12.5px;
      cursor: pointer; text-align: center; line-height: 1.15; }
    .kc-action svg { width: 18px; height: 18px; }
    .kc-action:hover { background: #f9fafb; border-color: rgba(17, 24, 39, .18); }
    .kc-corps:focus-visible, .kc-action:focus-visible, .kc-fermer:focus-visible { outline: 2px solid #2563eb; outline-offset: 2px; }
    :host-context(body.theme-dark) .kc-carte { background: #2b2d31; color: #f3f4f6; border-color: rgba(255, 255, 255, .10);
      box-shadow: 0 12px 32px rgba(0, 0, 0, .5); }
    :host-context(body.theme-dark) .kc-quand, :host-context(body.theme-dark) .kc-message { color: #c2c7d0; }
    :host-context(body.theme-dark) .kc-fermer { color: #e5e7eb; }
    :host-context(body.theme-dark) .kc-fermer:hover { background: rgba(255, 255, 255, .08); }
    :host-context(body.theme-dark) .kc-action { background: #373a40; color: #f3f4f6; border-color: rgba(255, 255, 255, .08); }
    :host-context(body.theme-dark) .kc-action:hover { background: #41444b; }
    @media (max-width: 480px) { .kc-pile { right: 12px; bottom: 12px; } }
  `],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class KyNotificationCartesComponent {
  private readonly hub = inject(KyntusNotificationHubService);
  private readonly session = inject(KyntusSessionService);
  private readonly theme = inject(KyntusThemeService);

  readonly cartes = signal<Carte[]>([]);
  readonly maintenant = signal(Date.now());
  readonly iconeSupprimer = ICONE_SUPPRIMER;
  readonly iconeMarquer = ICONE_MARQUER;
  readonly iconeMasquer = ICONE_MASQUER;
  readonly fond = fondPastille;

  private readonly debut = Date.now();
  private readonly vus = new Set<string>();
  private readonly vusContenu = new Set<string>();
  private readonly attentes = new Set<ReturnType<typeof setTimeout>>();

  constructor() {
    effect(() => {
      const liste = this.hub.notifications();
      untracked(() => this.examiner(liste));
    });
    const horloge = setInterval(() => this.maintenant.set(Date.now()), 15_000);
    inject(DestroyRef).onDestroy(() => {
      clearInterval(horloge);
      this.attentes.forEach((t) => clearTimeout(t));
      this.cartes().forEach((c) => c.timer && clearTimeout(c.timer));
    });
  }

  logo(): string {
    return this.theme.theme() === 'dark' ? '/assets/brand/logo-mode-sombre.png?v=icon3' : '/assets/brand/logo-mode-claire.png?v=icon3';
  }

  quand(n: KyntusNotification): string {
    return depuis(n.createdAt, new Date(this.maintenant()));
  }

  icone(n: KyntusNotification): string[] {
    return iconeModule(n.source);
  }

  /** Repère les notifications arrivées depuis l'ouverture de l'application. */
  private examiner(liste: KyntusNotification[]): void {
    const demarrage = Date.now() - this.debut < DELAI_DEMARRAGE_MS;
    for (const n of liste) {
      const cle = cleContenu(n);
      if (this.vus.has(n.id) || this.vusContenu.has(cle)) continue;
      this.vus.add(n.id);
      this.vusContenu.add(cle);
      if (demarrage || n.read || Date.now() - n.createdAt.getTime() > AGE_MAX_MS) continue;
      const t = setTimeout(() => {
        this.attentes.delete(t);
        this.afficher(n.id, cle);
      }, DELAI_AFFICHAGE_MS);
      this.attentes.add(t);
    }
  }

  private afficher(id: string, cle: string): void {
    // Version la plus à jour (rechargée avec l'auteur), retrouvée par identifiant ou par contenu.
    const liste = this.hub.notifications();
    const n = liste.find((x) => x.id === id) ?? liste.find((x) => cleContenu(x) === cle);
    if (!n || n.read || this.cartes().some((c) => c.n.id === n.id)) return;
    const carte: Carte = { n, exp: expediteur(n, this.session.getAuthUserId() || null) };
    const suivantes = [carte, ...this.cartes()];
    suivantes.slice(CARTES_MAX).forEach((c) => c.timer && clearTimeout(c.timer));
    this.cartes.set(suivantes.slice(0, CARTES_MAX));
    this.programmer(carte);
  }

  private programmer(c: Carte): void {
    if (c.timer) clearTimeout(c.timer);
    c.timer = setTimeout(() => this.retirer(c), DUREE_CARTE_MS);
  }

  suspendre(c: Carte): void {
    if (c.timer) clearTimeout(c.timer);
    c.timer = undefined;
  }

  reprendre(c: Carte): void {
    if (this.cartes().includes(c)) this.programmer(c);
  }

  private retirer(c: Carte): void {
    if (c.timer) clearTimeout(c.timer);
    this.cartes.update((l) => l.filter((x) => x !== c));
  }

  async ouvrir(c: Carte): Promise<void> {
    this.retirer(c);
    await this.hub.openNotification(c.n);
  }

  supprimer(c: Carte): void {
    this.retirer(c);
    this.hub.supprimer(c.n);
  }

  marquer(c: Carte): void {
    this.retirer(c);
    this.hub.markAsRead(c.n.id);
  }

  masquer(c: Carte): void {
    this.retirer(c);
  }
}
