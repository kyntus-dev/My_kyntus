import { ChangeDetectionStrategy, Component, EventEmitter, Output, computed, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { messageErreur } from '../../lib/import-htel.util';
import {
  ligneConge, resumeAVenir, texteDerniere,
  type SynchroHtelAVenirEtat, type SynchroHtelAVenirRapport,
} from '../../lib/synchro-htel-a-venir.util';

/**
 * v119 — Congés validés dans HTEL (calendrier de présence), à venir ou en cours, absents de MyKyntus
 * (Admin / RH). Ils deviennent des congés validés : soldes déduits, absence visible dans le tableau de
 * présence et journées des plannings existants marquées en congé (sans régénération ni dépublication),
 * aucune notification. Un congé retiré de HTEL est retiré de MyKyntus. Une demande MyKyntus fait foi.
 * La synchronisation automatique (toutes les 4 heures) ne démarre qu'une fois cochée.
 */
@Component({
  selector: 'app-synchro-htel-a-venir',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="shav ky-card" aria-labelledby="shav-titre">
      <header class="shav-tete">
        <div>
          <h2 id="shav-titre">Congés HTEL validés (passés récents, en cours, à venir)</h2>
          <p>
            Congés accordés dans le calendrier de présence HTEL depuis le 1er janvier de l'an dernier (semaine dernière,
            semaine prochaine, fin d'année…) mais absents de MyKyntus. Ils apparaissent dans l'historique, le planning et
            le tableau de présence, et leurs jours sont déduits du solde. Personne n'est notifié ; les plannings ne sont
            ni régénérés ni dépubliés. Synchronisation automatique toutes les 4 heures (activée par défaut).
          </p>
        </div>
        <button type="button" class="shav-lien" (click)="basculer()" [attr.aria-expanded]="ouvert()">
          {{ ouvert() ? 'Masquer' : 'Ouvrir' }}
        </button>
      </header>

      @if (ouvert()) {
        <div class="shav-auto">
          <label>
            <input type="checkbox" [checked]="etat()?.auto ?? false" [disabled]="occupe() || etat() === null"
                   (change)="changerAuto($any($event.target).checked)" />
            <span><strong>Synchroniser automatiquement</strong> toutes les 4 heures (activée par défaut)</span>
          </label>
          <span class="shav-aide">{{ derniere() }}</span>
          @if (etat() && !etat()!.cleInterne) {
            <span class="shav-alerte">Clé interne absente sur le serveur : seule « Synchroniser maintenant » fonctionne.</span>
          }
        </div>

        <div class="shav-actions">
          <button type="button" class="ky-btn-secondary" [disabled]="occupe()" (click)="apercu()">
            {{ occupe() && !rapport() ? 'Lecture de HTEL…' : 'Aperçu (ne modifie rien)' }}
          </button>
          @if (!confirmation()) {
            <button type="button" class="ky-btn-primary" [disabled]="occupe()" (click)="confirmation.set(true)">Synchroniser maintenant…</button>
          } @else {
            <span>Reprendre les congés HTEL à venir et retirer ceux qui n'y sont plus ?</span>
            <button type="button" class="ky-btn-primary" [disabled]="occupe()" (click)="synchroniser()">
              {{ occupe() ? 'Synchronisation…' : 'Confirmer' }}
            </button>
            <button type="button" class="shav-lien" [disabled]="occupe()" (click)="confirmation.set(false)">Annuler</button>
          }
        </div>

        @if (erreur()) { <p class="shav-erreur" role="alert">{{ erreur() }}</p> }

        @if (rapport(); as r) {
          <div class="shav-resultat" [class.is-fait]="r.appliquee">
            <h3>{{ r.appliquee ? 'Synchronisation effectuée' : 'Aperçu' }}</h3>
            <dl class="shav-resume">
              @for (l of lignes(); track l.libelle) {
                <div [attr.data-ton]="l.ton"><dt>{{ l.libelle }}</dt><dd>{{ l.valeur }}</dd></div>
              }
            </dl>
            @if (r.ajoutes.length) {
              <details [open]="r.ajoutes.length <= 15">
                <summary>{{ r.appliquee ? 'Ajoutés' : 'À ajouter' }} ({{ r.ajoutes.length }})</summary>
                <ul>@for (c of r.ajoutes; track c.nom + c.du) {<li>{{ ligne(c) }}</li>}</ul>
              </details>
            }
            @if (r.retires.length) {
              <details open>
                <summary>{{ r.appliquee ? 'Retirés' : 'À retirer' }} — plus dans HTEL ({{ r.retires.length }})</summary>
                <ul>@for (c of r.retires; track c.nom + c.du) {<li>{{ ligne(c) }}</li>}</ul>
              </details>
            }
            @if (r.reattribues?.length) {
              <details open>
                <summary>{{ r.appliquee ? 'Replacés' : 'À replacer' }} chez l'agent de la liaison HTEL ({{ r.reattribues!.length }})</summary>
                <ul>@for (c of r.reattribues!; track c.nom + c.du) {<li>{{ ligne(c) }}</li>}</ul>
              </details>
            }
            @if (r.dejaDansMyKyntus.length) {
              <details>
                <summary>Déjà demandés dans MyKyntus, ignorés ({{ r.dejaDansMyKyntus.length }})</summary>
                <ul>@for (c of r.dejaDansMyKyntus; track c.nom + c.du) {<li>{{ ligne(c) }}</li>}</ul>
              </details>
            }
            @if (r.nonRattachees.length) {
              <details>
                <summary>Fiches HTEL non rattachées ({{ r.nonRattachees.length }}) — à relier dans « Liaisons HTEL »</summary>
                <ul>@for (p of r.nonRattachees; track p.htelId) {<li>{{ p.nom }} — HTEL {{ p.htelId }}{{ p.code ? ', ' + p.code : '' }} — {{ p.raison }}</li>}</ul>
              </details>
            }
            @if (r.erreurs.length) {
              <details open>
                <summary>Points à vérifier ({{ r.erreurs.length }})</summary>
                <ul>@for (e of r.erreurs; track e) {<li>{{ e }}</li>}</ul>
              </details>
            }
          </div>
        }
      }
    </section>
  `,
  styles: [`
    :host { display: block; margin-bottom: 16px; }
    .shav { padding: 16px 18px; }
    .shav-tete { display: flex; justify-content: space-between; gap: 16px; align-items: flex-start; }
    .shav h2 { margin: 0 0 4px; font-size: 1rem; color: var(--text-primary); }
    .shav h3 { margin: 0 0 10px; font-size: 0.92rem; color: var(--text-primary); }
    .shav p { margin: 0; color: var(--text-muted); font-size: 0.85rem; }
    .shav-auto { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 16px; margin-top: 14px; padding: 10px 12px;
      border: 1px solid var(--border-color); border-radius: 10px; background: color-mix(in srgb, var(--ky-blue, #2563eb) 6%, var(--bg-card)); font-size: 0.85rem; color: var(--text-primary); }
    .shav-auto label { display: inline-flex; align-items: center; gap: 8px; cursor: pointer; }
    .shav-aide { font-size: 0.8rem; color: var(--text-muted); }
    .shav-alerte { font-size: 0.8rem; color: var(--warning-text, #92400e); }
    .shav-actions { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; margin-top: 12px; font-size: 0.85rem; color: var(--text-primary); }
    .shav-erreur { margin-top: 10px !important; color: var(--danger-text, #b91c1c) !important; }
    .shav-resultat { margin-top: 14px; padding: 12px 14px; border: 1px solid var(--border-color); border-radius: 12px; }
    .shav-resultat.is-fait { border-color: var(--success-border, #6ee7b7); }
    .shav-resume { display: grid; grid-template-columns: repeat(auto-fill, minmax(260px, 1fr)); gap: 8px 16px; margin: 0 0 10px; }
    .shav-resume div { display: flex; flex-direction: column; gap: 2px; }
    .shav-resume dt { font-size: 0.75rem; color: var(--text-muted); }
    .shav-resume dd { margin: 0; font-weight: 700; color: var(--text-primary); font-size: 0.9rem; }
    .shav-resume div[data-ton='warn'] dd { color: var(--warning-text, #92400e); }
    .shav-resume div[data-ton='ok'] dd { color: var(--success-text, #065f46); }
    details { margin: 6px 0; font-size: 0.85rem; color: var(--text-primary); }
    summary { cursor: pointer; font-weight: 600; }
    details ul { margin: 6px 0 0; padding-left: 18px; max-height: 220px; overflow: auto; color: var(--text-muted); }
    .shav-lien { background: none; border: 0; padding: 4px 0; color: var(--electric-blue); font-weight: 600; cursor: pointer; font-size: 0.85rem; }
    .shav-lien:disabled { opacity: 0.5; cursor: not-allowed; }
    :host-context(body.theme-dark) .shav-lien { color: var(--soft-blue); }
  `],
})
export class SynchroHtelAVenirComponent {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/conges/import-htel/a-venir';
  /** Émis après une synchronisation : la page recharge sa liste. */
  @Output() readonly modifie = new EventEmitter<void>();

  readonly ouvert = signal(false);
  readonly occupe = signal(false);
  readonly erreur = signal('');
  readonly confirmation = signal(false);
  readonly rapport = signal<SynchroHtelAVenirRapport | null>(null);
  readonly etat = signal<SynchroHtelAVenirEtat | null>(null);
  readonly lignes = computed(() => (this.rapport() ? resumeAVenir(this.rapport()!) : []));
  readonly derniere = computed(() => texteDerniere(this.etat()));
  readonly ligne = ligneConge;

  async basculer(): Promise<void> {
    this.ouvert.set(!this.ouvert());
    if (this.ouvert()) await this.chargerEtat();
  }

  private async chargerEtat(): Promise<void> {
    try {
      this.etat.set(await firstValueFrom(this.http.get<SynchroHtelAVenirEtat>(`${this.base}/etat`)));
    } catch {
      /* lecture facultative : l'écran reste utilisable */
    }
  }

  async changerAuto(actif: boolean): Promise<void> {
    await this.appel(async () => {
      this.etat.set(await firstValueFrom(this.http.put<SynchroHtelAVenirEtat>(`${this.base}/auto`, null, { params: { actif: String(actif) } })));
    }, 'Réglage non enregistré.');
  }

  async apercu(): Promise<void> {
    await this.appel(async () => {
      this.rapport.set(await firstValueFrom(this.http.get<SynchroHtelAVenirRapport>(`${this.base}/apercu`)));
    }, 'Aperçu impossible.');
  }

  async synchroniser(): Promise<void> {
    await this.appel(async () => {
      this.rapport.set(await firstValueFrom(this.http.post<SynchroHtelAVenirRapport>(this.base, null)));
      this.confirmation.set(false);
      await this.chargerEtat();
      this.modifie.emit();
    }, 'Synchronisation impossible : rien n’a été modifié.');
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
