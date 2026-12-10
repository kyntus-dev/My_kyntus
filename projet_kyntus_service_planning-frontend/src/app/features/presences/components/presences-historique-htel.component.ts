import { ChangeDetectionStrategy, Component, EventEmitter, Output, inject, signal, computed } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import {
  anneesHistorique, resumeHistoriqueHtel,
  type AnnulationPresencesHtelRapport, type ImportPresencesHtelRapport,
} from '../lib/historique-htel.util';

/**
 * v125 — Historique du calendrier de présence HTEL (Admin, RH, portée « Toute l'entreprise » avec Modifier) :
 * motifs d'absence, absences partielles, retards / pauses autorisés, commentaires, manquements et éléments de
 * paie repris dans les tableaux MyKyntus. Aperçu d'abord ; une saisie MyKyntus et une paie validée ne sont
 * jamais touchées ; relançable ; annulable.
 */
@Component({
  selector: 'app-presences-historique-htel',
  standalone: true,
  imports: [DatePipe, FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="phh" aria-labelledby="phh-titre">
      <header class="phh-tete">
        <div>
          <h2 id="phh-titre">Historique HTEL (calendrier de présence)</h2>
          <p>Reprend de HTEL, pour les journées passées : motifs d'absence, absences partielles, retards et pauses
            autorisés, commentaires, manquements et éléments de paie. Une saisie faite dans MyKyntus et une période de
            paie validée ne sont jamais modifiées. Relançable à tout moment ; annulable.</p>
        </div>
        <button type="button" class="phh-lien" (click)="ouvert.set(!ouvert())" [attr.aria-expanded]="ouvert()">
          {{ ouvert() ? 'Masquer' : 'Ouvrir' }}
        </button>
      </header>

      @if (ouvert()) {
        <div class="phh-actions">
          <label>Année
            <select [ngModel]="annee()" (ngModelChange)="annee.set(+$event); rapport.set(null)" [disabled]="occupe()">
              @for (a of annees; track a) { <option [value]="a">{{ a }}</option> }
            </select>
          </label>
          <button type="button" class="ku-btn" [disabled]="occupe()" (click)="apercu()">
            {{ occupe() && !rapport() ? 'Lecture de HTEL…' : 'Aperçu (ne modifie rien)' }}
          </button>
          <button type="button" class="ky-btn-primary" [disabled]="occupe() || !rapport() || rapport()!.appliquee" (click)="appliquer()">
            Reprendre l'historique {{ annee() }}
          </button>
          <button type="button" class="phh-lien phh-danger" [disabled]="occupe()" (click)="annuler()">Annuler la reprise {{ annee() }}…</button>
        </div>

        @if (erreur()) { <p class="phh-erreur" role="alert">{{ erreur() }}</p> }
        @if (annulation(); as a) {
          <p class="phh-ok">Reprise {{ a.annee }} annulée : {{ a.jours }} journée(s), {{ a.manquements }} manquement(s),
            {{ a.evp }} élément(s) de paie retirés{{ a.joursPaieValidee ? ' (' + a.joursPaieValidee + ' en paie validée, gardés)' : '' }}.</p>
        }

        @if (rapport(); as r) {
          <div class="phh-resultat" [class.is-fait]="r.appliquee">
            <h3>{{ r.appliquee ? 'Reprise effectuée' : 'Aperçu' }} — {{ r.annee }} <small>({{ r.le | date: 'dd/MM/yyyy HH:mm' }})</small></h3>
            <dl class="phh-resume">
              @for (l of lignes(); track l.libelle) {
                <div [attr.data-ton]="l.ton"><dt>{{ l.libelle }}</dt><dd>{{ l.valeur }}</dd></div>
              }
            </dl>
            @if (r.exemples.length) {
              <details open>
                <summary>Exemples avant / après ({{ r.exemples.length }})</summary>
                <table class="phh-table">
                  <thead><tr><th>Agent</th><th>Jour</th><th>Avant</th><th>Après</th></tr></thead>
                  <tbody>
                    @for (e of r.exemples; track e.agent + e.jour + e.apres) {
                      <tr><td>{{ e.agent }}</td><td>{{ e.jour | date: 'dd/MM/yyyy' }}</td><td>{{ e.avant }}</td><td>{{ e.apres }}</td></tr>
                    }
                  </tbody>
                </table>
              </details>
            }
            @if (r.codesInconnus.length) {
              <details open>
                <summary>Motifs HTEL inconnus de MyKyntus, non repris ({{ r.codesInconnus.length }}) — gardés dans le commentaire</summary>
                <ul>@for (c of r.codesInconnus; track c.code) {<li>{{ c.code }}{{ c.libelle ? ' — ' + c.libelle : '' }} : {{ c.journees }} journée(s)</li>}</ul>
              </details>
            }
            @if (r.nonRattaches.length) {
              <details>
                <summary>Fiches HTEL non reliées ({{ r.nonRattaches.length }}) — à relier dans « Liaisons HTEL »</summary>
                <ul>@for (n of r.nonRattaches; track n.htelId) {<li>{{ n.nom }} — HTEL {{ n.htelId }} — {{ n.journees }} journée(s) — {{ n.raison }}</li>}</ul>
              </details>
            }
            @if (r.erreurs.length) {
              <ul class="phh-erreurs">@for (e of r.erreurs; track e) {<li>{{ e }}</li>}</ul>
            }
          </div>
        }
      }
    </section>
  `,
  styles: [`
    .phh { border: 1px solid var(--ky-border, #e2e8f0); border-radius: 12px; padding: 14px 16px; margin: 12px 0; background: var(--ky-surface, #fff); }
    .phh-tete { display: flex; gap: 12px; justify-content: space-between; align-items: flex-start; }
    .phh-tete h2 { font-size: 15px; margin: 0 0 4px; }
    .phh-tete p { margin: 0; font-size: 13px; color: var(--ky-text-muted, #64748b); max-width: 900px; }
    .phh-lien { background: none; border: 0; color: var(--ky-primary, #1e3a8a); cursor: pointer; font-weight: 600; white-space: nowrap; }
    .phh-danger { color: #b91c1c; }
    .phh-actions { display: flex; flex-wrap: wrap; gap: 10px; align-items: center; margin-top: 12px; }
    .phh-actions label { display: flex; gap: 6px; align-items: center; font-size: 13px; }
    .phh-erreur { color: #b91c1c; margin-top: 10px; }
    .phh-ok { color: #15803d; margin-top: 10px; }
    .phh-resultat { margin-top: 12px; }
    .phh-resultat h3 { font-size: 14px; margin: 0 0 8px; }
    .phh-resume { display: grid; grid-template-columns: repeat(auto-fill, minmax(230px, 1fr)); gap: 6px 14px; margin: 0 0 10px; }
    .phh-resume div { display: flex; justify-content: space-between; gap: 8px; font-size: 13px; border-bottom: 1px dashed var(--ky-border, #e2e8f0); }
    .phh-resume dd { margin: 0; font-weight: 600; }
    .phh-resume [data-ton='warn'] dd { color: #b45309; }
    .phh-resume [data-ton='ok'] dd { color: #15803d; }
    .phh-table { width: 100%; border-collapse: collapse; font-size: 12.5px; margin-top: 6px; }
    .phh-table th, .phh-table td { text-align: left; padding: 4px 6px; border-bottom: 1px solid var(--ky-border, #e2e8f0); vertical-align: top; }
    details { margin: 8px 0; font-size: 13px; }
    summary { cursor: pointer; font-weight: 600; }
    .phh-erreurs { color: #b45309; font-size: 13px; }
  `],
})
export class PresencesHistoriqueHtelComponent {
  @Output() readonly modifie = new EventEmitter<void>();
  private readonly http = inject(HttpClient);
  private readonly base = '/api/planning/presences/historique-htel';

  readonly annees = anneesHistorique();
  readonly ouvert = signal(false);
  readonly annee = signal(this.annees[0]);
  readonly occupe = signal(false);
  readonly erreur = signal<string | null>(null);
  readonly rapport = signal<ImportPresencesHtelRapport | null>(null);
  readonly annulation = signal<AnnulationPresencesHtelRapport | null>(null);
  readonly lignes = computed(() => (this.rapport() ? resumeHistoriqueHtel(this.rapport()!) : []));

  private params() { return new HttpParams().set('annee', String(this.annee())); }

  apercu(): Promise<void> {
    return this.executer(() => firstValueFrom(this.http.get<ImportPresencesHtelRapport>(`${this.base}/apercu`, { params: this.params() })),
      'Aperçu impossible.');
  }

  appliquer(): Promise<void> {
    if (!confirm(`Reprendre l'historique HTEL ${this.annee()} dans les tableaux ? Les saisies MyKyntus et les paies validées ne sont pas touchées.`))
      return Promise.resolve();
    return this.executer(async () => {
      const r = await firstValueFrom(this.http.post<ImportPresencesHtelRapport>(this.base, null, { params: this.params() }));
      this.modifie.emit();
      return r;
    }, 'Reprise impossible.');
  }

  async annuler(): Promise<void> {
    if (!confirm(`Retirer tout ce que la reprise HTEL a écrit pour ${this.annee()} ? Les saisies MyKyntus restent.`)) return;
    this.occupe.set(true);
    this.erreur.set(null);
    try {
      this.annulation.set(await firstValueFrom(this.http.delete<AnnulationPresencesHtelRapport>(this.base, { params: this.params() })));
      this.rapport.set(null);
      this.modifie.emit();
    } catch (e) {
      this.erreur.set(this.message(e, 'Annulation impossible.'));
    } finally {
      this.occupe.set(false);
    }
  }

  private async executer(appel: () => Promise<ImportPresencesHtelRapport>, defaut: string): Promise<void> {
    this.occupe.set(true);
    this.erreur.set(null);
    this.annulation.set(null);
    try {
      this.rapport.set(await appel());
    } catch (e) {
      this.erreur.set(this.message(e, defaut));
    } finally {
      this.occupe.set(false);
    }
  }

  private message(err: unknown, defaut: string): string {
    const e = err as { error?: { message?: string } | null; status?: number } | null;
    if (e?.status === 403) return 'Réservé à ceux qui modifient le tableau des présences de toute l’entreprise (Admin, RH).';
    if (e?.status === 504) return 'HTEL met trop de temps à répondre : réessayez dans un instant.';
    return e?.error?.message?.trim() || defaut;
  }
}
