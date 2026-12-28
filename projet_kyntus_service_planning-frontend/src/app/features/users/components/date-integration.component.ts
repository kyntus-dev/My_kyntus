import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { formatHttpErrorMessage } from '../../../core/lib/http-error-message.util';
import { IntegrationProductionDto, PresenceService } from '../../../core/services/presence.service';
import { KyntusToastService } from '../../../shared/components/ui/kyntus-toast.service';

/** « 2026-12-17 » → « 17/12/2026 ». */
const dateFr = (iso: string | null): string => (iso ? iso.slice(0, 10).split('-').reverse().join('/') : '—');

/**
 * v202 — Date d'intégration en production, pour un agent dont la formation est terminée (Admin / RH).
 * Enregistrée à part de la fiche ; rien n'est corrigé automatiquement. Invisible si l'agent n'a jamais été en formation.
 */
@Component({
  selector: 'app-date-integration',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (infos(); as i) {
      @if (i.aEteEnFormation) {
        <div class="form-group di">
          <label for="dateIntegrationProduction">Date d’intégration en production</label>
          <p class="hint">Après la fin de formation : la paie commence ce jour-là, les jours d’avant ne sont pas payés.
            Date automatique : {{ dateFr(i.dateAutomatique) }} (jour où « En formation » a été décoché, ou fin prévue).</p>
          <div class="di-ligne">
            <input class="ky-input" id="dateIntegrationProduction" type="date" [value]="valeur()"
                   (input)="valeur.set($any($event.target).value)" (keydown.enter)="$event.preventDefault()" [disabled]="occupe()" />
            <button type="button" class="ky-btn ky-btn--primary" (click)="enregistrer(valeur())" [disabled]="occupe() || !valeur() || !modifiee()">
              Enregistrer cette date
            </button>
            @if (i.dateSaisie) {
              <button type="button" class="ky-btn" (click)="enregistrer(null)" [disabled]="occupe()">Revenir à la date automatique</button>
            }
          </div>
          @if (avantEntree()) {
            <p class="hint">Attention : la date d’entrée ({{ dateFr(i.dateEntree) }}) est plus tard, la paie ne commencera qu’à cette date.</p>
          }
        </div>
      }
    }
  `,
  styles: [`.di { margin-top: 1rem; } .di-ligne { display: flex; flex-wrap: wrap; gap: .5rem; align-items: center; } .di-ligne input { max-width: 12rem; }`],
})
export class DateIntegrationComponent {
  private readonly api = inject(PresenceService);
  private readonly toast = inject(KyntusToastService);

  readonly guid = input.required<string>();
  readonly infos = signal<IntegrationProductionDto | null>(null);
  readonly valeur = signal('');
  readonly occupe = signal(false);
  readonly dateFr = dateFr;

  readonly modifiee = computed(() => this.valeur() !== (this.infos()?.dateSaisie?.slice(0, 10) ?? ''));
  readonly avantEntree = computed(() => {
    const entree = this.infos()?.dateEntree?.slice(0, 10);
    return !!entree && !!this.valeur() && this.valeur() < entree;
  });

  constructor() {
    effect((onCleanup) => {
      const g = this.guid().trim();
      if (!g) return;
      // Sans le droit (403) ou sans fiche : le champ reste simplement invisible.
      const s = this.api.integration(g).subscribe({ next: (i) => this.recevoir(i), error: () => this.infos.set(null) });
      onCleanup(() => s.unsubscribe());
    });
  }

  async enregistrer(date: string | null): Promise<void> {
    this.occupe.set(true);
    try {
      this.recevoir(await firstValueFrom(this.api.definirIntegration(this.guid().trim(), date)));
      this.toast.success(date ? `Intégration en production : ${dateFr(date)}.` : 'Date automatique rétablie.');
    } catch (err) {
      this.toast.error(formatHttpErrorMessage(err, 'Date non enregistrée.'));
    } finally {
      this.occupe.set(false);
    }
  }

  private recevoir(i: IntegrationProductionDto): void {
    this.infos.set(i);
    this.valeur.set(i.dateSaisie?.slice(0, 10) ?? '');
  }
}
