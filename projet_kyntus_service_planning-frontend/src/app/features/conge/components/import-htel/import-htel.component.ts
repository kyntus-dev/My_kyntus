import { ChangeDetectionStrategy, Component, EventEmitter, Output, computed, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import {
  dateFinParDefaut, formatJour, formatJours, messageErreur, resume, veille,
  type AnnulationImportHtel, type ImportHtelRapport,
} from '../../lib/import-htel.util';

/**
 * v95 — Reprise de l'historique des congés HTEL (Admin / RH). L'aperçu ne modifie rien ; l'import crée les
 * congés validés (soldes déduits), sans toucher planning, présences ni notifications ; relancer ne crée aucun
 * doublon ; « Annuler la reprise » retire exactement ce qui a été repris.
 */
@Component({
  selector: 'app-import-htel-conges',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="ihtel ky-card" aria-labelledby="ihtel-titre">
      <header class="ihtel-tete">
        <div>
          <h2 id="ihtel-titre">Reprise de l'historique HTEL</h2>
          <p>
            Congés pris avant MyKyntus, lus dans le calendrier de présence HTEL. Ils deviennent des congés validés
            (soldes déduits), visibles par chacun selon son périmètre. Les plannings, présences et notifications ne
            sont pas modifiés ; un congé déjà présent dans MyKyntus fait foi.
          </p>
        </div>
        <button type="button" class="ihtel-lien" (click)="ouvert.set(!ouvert())" [attr.aria-expanded]="ouvert()">
          {{ ouvert() ? 'Masquer' : 'Ouvrir' }}
        </button>
      </header>

      @if (ouvert()) {
        <div class="ihtel-champs">
          <label><span>Année</span>
            <input type="number" min="2020" max="2100" [value]="annee()" (change)="changerAnnee($any($event.target).value)" />
          </label>
          <label><span>Congés commencés avant le</span>
            <input type="date" [value]="avant()" (change)="changerAvant($any($event.target).value)" />
          </label>
          <span class="ihtel-aide">soit jusqu'au {{ veilleAvant() }} inclus</span>
          <button type="button" class="ky-btn-secondary" [disabled]="occupe()" (click)="apercu()">
            {{ occupe() && !rapport() ? 'Lecture de HTEL…' : 'Aperçu (ne modifie rien)' }}
          </button>
        </div>

        @if (erreur()) { <p class="ihtel-erreur" role="alert">{{ erreur() }}</p> }

        @if (rapport(); as r) {
          <div class="ihtel-resultat" [class.is-fait]="r.applique">
            <h3>{{ r.applique ? 'Reprise effectuée' : 'Aperçu' }} — {{ r.annee }}, congés commencés avant le {{ jour(r.avant) }}</h3>
            <dl class="ihtel-resume">
              @for (l of lignes(); track l.libelle) {
                <div [attr.data-ton]="l.ton"><dt>{{ l.libelle }}</dt><dd>{{ l.valeur }}</dd></div>
              }
            </dl>

            @if (r.nonRattachees.length) {
              <details>
                <summary>Fiches HTEL avec congés non rattachées ({{ r.nonRattachees.length }}) — à relier dans « Liaisons HTEL »</summary>
                <ul>@for (p of r.nonRattachees; track p.htelId) {<li>{{ p.nom }} — HTEL {{ p.htelId }}{{ p.code ? ', ' + p.code : '' }} — {{ p.periodes }} période(s) — {{ p.raison }}</li>}</ul>
              </details>
            }
            @if (r.soldesNegatifs.length) {
              <details>
                <summary>Soldes négatifs après reprise ({{ r.soldesNegatifs.length }}) — à traiter par les RH</summary>
                <ul>@for (s of r.soldesNegatifs; track s.employeId + s.annee) {<li>{{ s.nom }} — {{ s.annee }} : {{ jours(s.soldeRestant) }}</li>}</ul>
              </details>
            }
            @if (r.recouvrements.length) {
              <details>
                <summary>Périodes ignorées car déjà dans MyKyntus ({{ r.recouvrements.length }})</summary>
                <ul>@for (x of r.recouvrements; track x.nom + x.du) {<li>{{ x.nom }} — du {{ jour(x.du) }} au {{ jour(x.au) }}</li>}</ul>
              </details>
            }
            @if (r.erreurs.length) {
              <details open>
                <summary>Points à vérifier ({{ r.erreurs.length }})</summary>
                <ul>@for (e of r.erreurs; track e) {<li>{{ e }}</li>}</ul>
              </details>
            }

            @if (!r.applique && r.importees > 0) {
              <div class="ihtel-actions">
                @if (!confirmation()) {
                  <button type="button" class="ky-btn-primary" [disabled]="occupe()" (click)="confirmation.set(true)">
                    Reprendre {{ r.importees }} congé(s)
                  </button>
                } @else {
                  <span>Reprendre {{ r.importees }} congé(s) ({{ jours(r.joursImportes) }}) et déduire les soldes ?</span>
                  <button type="button" class="ky-btn-primary" [disabled]="occupe()" (click)="importer()">
                    {{ occupe() ? 'Reprise…' : 'Confirmer' }}
                  </button>
                  <button type="button" class="ihtel-lien" [disabled]="occupe()" (click)="confirmation.set(false)">Annuler</button>
                }
              </div>
            }
          </div>
        }

        <div class="ihtel-annulation">
          @if (!confirmationAnnulation()) {
            <button type="button" class="ihtel-lien ihtel-lien--danger" [disabled]="occupe()" (click)="confirmationAnnulation.set(true)">
              Annuler toute la reprise HTEL…
            </button>
          } @else {
            <span>Retirer tous les congés repris de HTEL et rendre leurs jours aux soldes ?</span>
            <button type="button" class="ky-btn-secondary" [disabled]="occupe()" (click)="annuler()">Confirmer le retrait</button>
            <button type="button" class="ihtel-lien" [disabled]="occupe()" (click)="confirmationAnnulation.set(false)">Non</button>
          }
          @if (bilanAnnulation()) { <p role="status">{{ bilanAnnulation() }}</p> }
        </div>
      }
    </section>
  `,
  styles: [`
    :host { display: block; margin-bottom: 16px; }
    .ihtel { padding: 16px 18px; }
    .ihtel-tete { display: flex; justify-content: space-between; gap: 16px; align-items: flex-start; }
    .ihtel h2 { margin: 0 0 4px; font-size: 1rem; color: var(--text-primary); }
    .ihtel h3 { margin: 0 0 10px; font-size: 0.92rem; color: var(--text-primary); }
    .ihtel p { margin: 0; color: var(--text-muted); font-size: 0.85rem; }
    .ihtel-champs { display: flex; flex-wrap: wrap; align-items: flex-end; gap: 10px 14px; margin-top: 14px; }
    .ihtel-champs label { display: flex; flex-direction: column; gap: 3px; font-size: 0.75rem; font-weight: 600; color: var(--text-muted); }
    .ihtel-champs input { height: 34px; padding: 0 10px; border: 1px solid var(--border-color); border-radius: 8px; background: var(--bg-card); color: var(--text-primary); font: inherit; font-size: 0.85rem; }
    .ihtel-champs input[type=number] { width: 96px; }
    .ihtel-aide { font-size: 0.8rem; color: var(--text-muted); padding-bottom: 8px; }
    .ihtel-erreur { margin-top: 10px !important; color: var(--danger-text, #b91c1c) !important; }
    .ihtel-resultat { margin-top: 14px; padding: 12px 14px; border: 1px solid var(--border-color); border-radius: 12px; }
    .ihtel-resultat.is-fait { border-color: var(--success-border, #6ee7b7); }
    .ihtel-resume { display: grid; grid-template-columns: repeat(auto-fill, minmax(260px, 1fr)); gap: 8px 16px; margin: 0 0 10px; }
    .ihtel-resume div { display: flex; flex-direction: column; gap: 2px; }
    .ihtel-resume dt { font-size: 0.75rem; color: var(--text-muted); }
    .ihtel-resume dd { margin: 0; font-weight: 700; color: var(--text-primary); font-size: 0.9rem; }
    .ihtel-resume div[data-ton='warn'] dd { color: var(--warning-text, #92400e); }
    .ihtel-resume div[data-ton='ok'] dd { color: var(--success-text, #065f46); }
    details { margin: 6px 0; font-size: 0.85rem; color: var(--text-primary); }
    summary { cursor: pointer; font-weight: 600; }
    details ul { margin: 6px 0 0; padding-left: 18px; max-height: 220px; overflow: auto; color: var(--text-muted); }
    .ihtel-actions, .ihtel-annulation { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; margin-top: 12px; font-size: 0.85rem; color: var(--text-primary); }
    .ihtel-annulation { border-top: 1px dashed var(--border-color); padding-top: 10px; }
    .ihtel-lien { background: none; border: 0; padding: 4px 0; color: var(--electric-blue); font-weight: 600; cursor: pointer; font-size: 0.85rem; }
    .ihtel-lien--danger { color: var(--danger-text, #b91c1c); }
    .ihtel-lien:disabled { opacity: 0.5; cursor: not-allowed; }
    :host-context(body.theme-dark) .ihtel-lien:not(.ihtel-lien--danger) { color: var(--soft-blue); }
  `],
})
export class ImportHtelCongesComponent {
  private readonly http = inject(HttpClient);
  /** Émis après une reprise ou une annulation : la page recharge sa liste. */
  @Output() readonly modifie = new EventEmitter<void>();

  readonly ouvert = signal(false);
  readonly annee = signal(new Date().getFullYear());
  readonly avant = signal(dateFinParDefaut(new Date()));
  readonly occupe = signal(false);
  readonly erreur = signal('');
  readonly rapport = signal<ImportHtelRapport | null>(null);
  readonly confirmation = signal(false);
  readonly confirmationAnnulation = signal(false);
  readonly bilanAnnulation = signal('');
  readonly lignes = computed(() => (this.rapport() ? resume(this.rapport()!) : []));
  readonly veilleAvant = computed(() => veille(this.avant()));
  readonly jour = formatJour;
  readonly jours = formatJours;

  changerAnnee(v: string): void {
    const n = Number(v);
    if (Number.isInteger(n)) this.annee.set(n);
    this.rapport.set(null);
  }

  changerAvant(v: string): void {
    if (v) this.avant.set(v);
    this.rapport.set(null);
  }

  private params(): Record<string, string> {
    return { annee: String(this.annee()), avant: this.avant() };
  }

  async apercu(): Promise<void> {
    await this.appel(async () => {
      this.rapport.set(await firstValueFrom(this.http.get<ImportHtelRapport>('/api/conges/import-htel/apercu', { params: this.params() })));
    }, 'Aperçu impossible.');
  }

  async importer(): Promise<void> {
    await this.appel(async () => {
      this.rapport.set(await firstValueFrom(this.http.post<ImportHtelRapport>('/api/conges/import-htel', null, { params: this.params() })));
      this.confirmation.set(false);
      this.modifie.emit();
    }, 'Reprise impossible : rien n’a été modifié.');
  }

  async annuler(): Promise<void> {
    await this.appel(async () => {
      const r = await firstValueFrom(this.http.post<AnnulationImportHtel>('/api/conges/import-htel/annuler', null));
      this.bilanAnnulation.set(`${r.congesRetires} congé(s) retiré(s), ${formatJours(r.joursRendus)} rendu(s) aux soldes.`);
      this.confirmationAnnulation.set(false);
      this.rapport.set(null);
      this.modifie.emit();
    }, 'Annulation impossible : rien n’a été modifié.');
  }

  private async appel(action: () => Promise<void>, defaut: string): Promise<void> {
    this.occupe.set(true);
    this.erreur.set('');
    try {
      await action();
    } catch (e) {
      this.erreur.set(messageErreur(e, defaut));
    } finally {
      this.occupe.set(false);
    }
  }
}
