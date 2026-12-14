import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, input, output, signal } from '@angular/core';

export interface OptionChoix {
  valeur: string;
  libelle: string;
}

/**
 * v157 — Liste déroulante à choix multiple (cases à cocher) des filtres de l'export paie.
 * Aucune case cochée = pas de filtre (« Tous … »).
 */
@Component({
  selector: 'app-choix-multiple',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(document:click)': 'clicDocument($event)', '(document:keydown.escape)': 'ouvert.set(false)' },
  template: `
    <div class="pze-multi" [class.is-open]="ouvert()">
      <button type="button" class="ku-input pze-multi-bouton" [class.is-actif]="valeurs().length > 0"
              [attr.aria-label]="titre()" [attr.aria-expanded]="ouvert()" [title]="infobulle()" (click)="ouvert.set(!ouvert())">
        {{ libelle() }}
      </button>
      @if (ouvert()) {
        <div class="pze-multi-liste" role="group" [attr.aria-label]="titre()">
          <button type="button" class="ku-btn ku-btn--ghost ku-btn--sm" (click)="tout()" [disabled]="!valeurs().length">{{ tous() }}</button>
          @for (o of options(); track o.valeur) {
            <label class="ku-check">
              <input type="checkbox" [checked]="valeurs().includes(o.valeur)" (change)="basculer(o.valeur, $any($event.target).checked)" />
              {{ o.libelle }}
            </label>
          } @empty {
            <small class="pze-multi-vide">Aucun choix disponible</small>
          }
          <button type="button" class="ku-btn ku-btn--sm" (click)="ouvert.set(false)">Fermer</button>
        </div>
      }
    </div>
  `,
  styles: [`
    :host { display: block; min-width: 0; }
    .pze-multi { position: relative; }
    .pze-multi-bouton {
      width: 100%; text-align: left; cursor: pointer; white-space: nowrap; overflow: hidden; text-overflow: ellipsis;
      padding-right: 26px; position: relative;
    }
    .pze-multi-bouton::after { content: '▾'; position: absolute; right: 10px; top: 50%; transform: translateY(-50%); color: var(--text-muted); }
    .pze-multi-bouton.is-actif { border-color: var(--primary, #2563eb); font-weight: 600; }
    .pze-multi-liste {
      position: absolute; z-index: 30; top: calc(100% + 4px); left: 0; min-width: 260px; max-height: 320px; overflow: auto;
      display: flex; flex-direction: column; align-items: flex-start; gap: 6px; padding: 10px 12px;
      background: var(--bg-card, #fff); border: 1px solid var(--border-color); border-radius: var(--radius-md);
      box-shadow: 0 8px 24px rgba(15, 23, 42, 0.12);
    }
    .pze-multi-liste .ku-check { white-space: nowrap; }
    .pze-multi-vide { color: var(--text-muted); }
  `],
})
export class ChoixMultipleComponent {
  private readonly hote = inject(ElementRef<HTMLElement>);

  readonly options = input<readonly OptionChoix[]>([]);
  readonly valeurs = input<readonly string[]>([]);
  /** Libellé quand rien n'est coché, et du bouton qui retire tous les choix. */
  readonly tous = input('Tous');
  /** Libellé quand plusieurs choix sont cochés : « 3 » + pluriel. */
  readonly pluriel = input('choix');
  /** Préfixe éventuel du libellé (« Formation : »). */
  readonly prefixe = input('');
  readonly titre = input('');
  readonly valeursChange = output<string[]>();

  readonly ouvert = signal(false);

  private readonly libelles = computed(() => {
    const parValeur = new Map(this.options().map((o) => [o.valeur, o.libelle]));
    return this.valeurs().map((v) => parValeur.get(v) ?? v);
  });

  readonly libelle = computed(() => {
    const l = this.libelles();
    const texte = !l.length ? this.tous() : l.length === 1 ? l[0] : `${l.length} ${this.pluriel()}`;
    return this.prefixe() && l.length ? `${this.prefixe()} ${texte}` : texte;
  });

  readonly infobulle = computed(() => this.libelles().join(', ') || this.tous());

  basculer(valeur: string, coche: boolean): void {
    const reste = this.valeurs().filter((v) => v !== valeur);
    // Ordre des options conservé, pour un libellé stable.
    const choisis = coche ? [...reste, valeur] : reste;
    const ordre = this.options().map((o) => o.valeur);
    this.valeursChange.emit([...choisis].sort((a, b) => ordre.indexOf(a) - ordre.indexOf(b)));
  }

  tout(): void {
    this.valeursChange.emit([]);
  }

  clicDocument(e: Event): void {
    if (this.ouvert() && !this.hote.nativeElement.contains(e.target as Node)) this.ouvert.set(false);
  }
}
