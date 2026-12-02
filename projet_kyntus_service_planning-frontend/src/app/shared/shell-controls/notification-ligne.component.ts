import { ChangeDetectionStrategy, Component, EventEmitter, Input, Output } from '@angular/core';
import type { KyntusNotification } from '../../core/notifications/kyntus-notification-hub.service';
import { depuis, expediteur, type ExpediteurNotification } from '../../core/notifications/app-notification.util';
import { ICONE_MARQUER, ICONE_SUPPRIMER, fondPastille, iconeModule } from './notification-visuel';

/**
 * v109 — Une notification, présentée comme une carte Outlook : pastille de la personne (ou icône du
 * module), nom en gras, titre, message, date ; « Marquer comme lu » et « Supprimer » au survol.
 * Utilisée par la cloche et par le centre de notifications.
 */
@Component({
  selector: 'ky-notification-ligne',
  standalone: true,
  template: `
    <div class="kn-ligne" [class.is-non-lue]="!n.read" [class.is-compacte]="compacte">
      <button type="button" class="kn-zone" (click)="ouvrir.emit(n)"
              [attr.aria-label]="exp.nom + ' — ' + n.title + ' — ' + n.body">
        <span class="kn-pastille" [style.background]="exp.initiales ? fond(exp.teinte) : null" [class.is-module]="!exp.initiales" aria-hidden="true">
          @if (exp.initiales) { {{ exp.initiales }} } @else {
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
              @for (d of icone; track $index) { <path [attr.d]="d" /> }
            </svg>
          }
        </span>
        <span class="kn-texte">
          <span class="kn-haut">
            <strong class="kn-nom">{{ exp.nom }}</strong>
            <time class="kn-date" [attr.datetime]="n.createdAt.toISOString()" [title]="n.createdAt.toLocaleString('fr-FR')">{{ quand }}</time>
          </span>
          <span class="kn-titre">{{ n.title }}</span>
          <span class="kn-message">{{ n.body }}</span>
          @if (exp.initiales && module) { <span class="kn-module">{{ module }}</span> }
        </span>
        @if (!n.read) { <span class="kn-point" aria-label="Non lue"></span> }
      </button>
      <span class="kn-actions">
        @if (!n.read) {
          <button type="button" class="kn-action" (click)="marquer.emit(n)" title="Marquer comme lu" aria-label="Marquer comme lu">
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">@for (d of iconeMarquer; track $index) { <path [attr.d]="d" /> }</svg>
          </button>
        }
        <button type="button" class="kn-action is-danger" (click)="supprimer.emit(n)" title="Supprimer" aria-label="Supprimer">
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">@for (d of iconeSupprimer; track $index) { <path [attr.d]="d" /> }</svg>
        </button>
      </span>
    </div>
  `,
  styles: [`
    :host { display: block; }
    .kn-ligne { position: relative; display: flex; align-items: stretch; border-bottom: 1px solid var(--border-color); }
    .kn-ligne:hover, .kn-ligne:focus-within { background: color-mix(in srgb, var(--soft-blue, #60a5fa) 9%, transparent); }
    .kn-ligne.is-non-lue { background: color-mix(in srgb, var(--electric-blue, #2563eb) 5%, transparent); }
    .kn-ligne.is-non-lue:hover { background: color-mix(in srgb, var(--electric-blue, #2563eb) 10%, transparent); }
    .kn-zone { flex: 1; min-width: 0; display: flex; gap: 12px; align-items: flex-start; padding: 12px 14px; background: none; border: 0;
      text-align: left; font: inherit; color: inherit; cursor: pointer; }
    .kn-zone:focus-visible { outline: 2px solid var(--electric-blue, #2563eb); outline-offset: -2px; }
    .kn-pastille { flex: none; width: 40px; height: 40px; border-radius: 50%; display: grid; place-items: center; color: #fff;
      font-size: 14px; font-weight: 700; letter-spacing: .02em; }
    .kn-pastille.is-module { background: #a3acb9; }
    .kn-pastille svg { width: 20px; height: 20px; }
    .is-compacte .kn-pastille { width: 36px; height: 36px; font-size: 13px; }
    .kn-texte { min-width: 0; flex: 1; display: flex; flex-direction: column; gap: 2px; }
    .kn-haut { display: flex; align-items: baseline; gap: 8px; }
    .kn-nom { flex: 1; min-width: 0; font-size: 14px; font-weight: 700; color: var(--text-primary); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .kn-date { flex: none; font-size: 11.5px; color: var(--text-muted); }
    .kn-titre { font-size: 13.5px; font-weight: 500; color: var(--text-primary); }
    .is-non-lue .kn-titre { font-weight: 650; }
    .kn-message { font-size: 13px; line-height: 1.4; color: var(--text-secondary, var(--text-muted)); display: -webkit-box;
      -webkit-line-clamp: 3; -webkit-box-orient: vertical; overflow: hidden; }
    .is-compacte .kn-message { -webkit-line-clamp: 2; }
    .kn-module { margin-top: 2px; font-size: 11px; font-weight: 600; color: var(--text-muted); }
    .kn-point { position: absolute; left: 5px; top: 50%; width: 6px; height: 6px; margin-top: -3px; border-radius: 50%; background: var(--electric-blue, #2563eb); }
    .kn-actions { position: absolute; right: 10px; bottom: 8px; display: flex; gap: 4px; opacity: 0; transition: opacity .12s ease; }
    .kn-ligne:hover .kn-actions, .kn-ligne:focus-within .kn-actions { opacity: 1; }
    .kn-action { width: 30px; height: 30px; display: grid; place-items: center; border-radius: 6px; border: 1px solid var(--border-color);
      background: var(--bg-card, #fff); color: var(--text-primary); cursor: pointer; }
    .kn-action svg { width: 15px; height: 15px; }
    .kn-action:hover { border-color: var(--electric-blue, #2563eb); color: var(--electric-blue, #2563eb); }
    .kn-action.is-danger:hover { border-color: #dc2626; color: #dc2626; }
    .kn-action:focus-visible { outline: 2px solid var(--electric-blue, #2563eb); outline-offset: 1px; }
    @media (hover: none) { .kn-actions { position: static; opacity: 1; align-self: center; padding-right: 10px; } }
  `],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class KyNotificationLigneComponent {
  @Input({ required: true }) n!: KyntusNotification;
  @Input() monAuthId: number | null = null;
  @Input() compacte = false;
  /** Horloge fournie par le parent (rafraîchit « il y a … »). */
  @Input() maintenant = Date.now();
  @Output() readonly ouvrir = new EventEmitter<KyntusNotification>();
  @Output() readonly marquer = new EventEmitter<KyntusNotification>();
  @Output() readonly supprimer = new EventEmitter<KyntusNotification>();

  readonly iconeMarquer = ICONE_MARQUER;
  readonly iconeSupprimer = ICONE_SUPPRIMER;
  readonly fond = fondPastille;

  get exp(): ExpediteurNotification {
    return expediteur(this.n, this.monAuthId);
  }

  /** Module affiché sous le message quand la première ligne montre une personne. */
  get module(): string | null {
    return this.exp.initiales ? expediteur({ source: this.n.source, sourceLabel: this.n.sourceLabel }).nom : null;
  }

  get icone(): string[] {
    return iconeModule(this.n.source);
  }

  get quand(): string {
    return depuis(this.n.createdAt, new Date(this.maintenant));
  }
}
