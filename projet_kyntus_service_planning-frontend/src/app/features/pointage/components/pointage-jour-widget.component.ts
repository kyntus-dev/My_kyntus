import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterLink } from '@angular/router';
import { PointageService } from '../../../core/services/pointage.service';
import { AuthService } from '../../../core/services/auth.service';
import { ROLE_SETS } from '../../../core/org/kyntus-role-names';
import type { PointageAujourdhuiDto } from '../../../core/models/pointage.models';
import { calculerDepuisPointages, formatHeure, formatHeuresMinutes, formatHms, productionDuChoix, secondesDuJour } from '../lib/heure-sortie.util';
import { STATUT_LABELS } from '../lib/pointage.util';
import { friseDuJour } from '../lib/frise.util';

/**
 * v171 — Présentation des maquettes : carte marine et frise de la journée. Mêmes données, mêmes liens.
 *
 * Carte « Ma journée » du tableau de bord : arrivée, production en cours, heure de sortie
 * (formules de l'Excel), et raccourcis selon le profil. Masquée si le compte n'a pas de
 * fiche Planning (aucune erreur affichée sur l'accueil).
 */
@Component({
  selector: 'app-pointage-jour-widget',
  standalone: true,
  imports: [CommonModule, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (jour(); as j) {
      <section class="pjw" aria-label="Ma journée">
        <div class="pjw-head">
          <span class="pjw-eyebrow">Ma journée · {{ now() | date: 'EEEE d MMMM' }}</span>
          @if (statut()) {
            <span class="pjw-statut" [class.pjw-statut--ok]="resultat()?.termine">{{ statut() }}</span>
          }
        </div>

        @if (resultat(); as r) {
          <div class="pjw-figures">
            <div><span>Arrivée</span><b>{{ j.pointages[0].slice(0, 5) }}</b></div>
            <div><span>Production</span><b>{{ formatHms(r.productionRealiseeSecondes > 0 ? r.productionRealiseeSecondes : 0).slice(0, 5) }}</b>
              <small>/ {{ formatHeuresMinutes(production()) }}</small></div>
            <div><span>Sortie prévue</span><b class="pjw-exit">{{ formatHeure(r.sortieSecondes) }}</b></div>
            <div><span>Il reste</span><b>{{ r.resteSecondes > 0 ? formatHms(r.resteSecondes).slice(0, 5) : 'Terminé' }}</b></div>
          </div>
          <div class="pjw-avancement" role="progressbar" aria-label="Production réalisée" aria-valuemin="0" aria-valuemax="100" [attr.aria-valuenow]="pourcent() | number: '1.0-0'">
            <span [style.width.%]="pourcent()"></span>
          </div>
        } @else if (j.pointages.length) {
          <p class="pjw-titre">Arrivée enregistrée à <b>{{ j.pointages[0].slice(0, 5) }}</b> · {{ j.pointages.length }} pointage(s) aujourd’hui.</p>
        } @else if (j.jourTravaille) {
          <p class="pjw-titre">Aucun pointage reçu aujourd’hui pour l’instant.
            @if (j.arriveePrevue) { Arrivée prévue à <b>{{ j.arriveePrevue }}</b>. }</p>
        } @else {
          <p class="pjw-titre">Pas de production prévue aujourd’hui.</p>
        }

        @if (frise(); as f) {
          <div class="pjw-frise" role="img" [attr.aria-label]="'Frise de la journée : ' + j.pointages.length + ' pointage(s)'">
            <div class="pjw-piste">
              @for (s of f.segments; track $index) {
                <span class="pjw-seg" [class.pjw-seg--pause]="s.type === 'pause'" [class.pjw-seg--ouvert]="s.enCours"
                      [style.left.%]="s.debut" [style.width.%]="s.largeur"></span>
              }
              @if (f.maintenant !== null) { <span class="pjw-maintenant" [style.left.%]="f.maintenant"></span> }
            </div>
            <div class="pjw-graduations" aria-hidden="true">
              @for (g of f.graduations; track g.label) { <span [style.left.%]="g.position">{{ g.label }}</span> }
            </div>
          </div>
        }

        <nav class="pjw-links" aria-label="Raccourcis pointage">
          @if (j.accesCalculSortie) { <a routerLink="/pointage/heure-de-sortie" class="pjw-btn pjw-btn--plein">Heure de sortie</a> }
          <a routerLink="/pointage/mon-suivi" class="pjw-btn">Mon suivi</a>
          @if (equipe()) {
            <a routerLink="/pointage/prevu-realise" class="pjw-btn">Prévu / réalisé</a>
            <a routerLink="/pointage/equipe" class="pjw-btn">Équipe</a>
          }
          @if (admin()) { <a routerLink="/pointage/regimes" class="pjw-btn">Régimes horaires</a> }
        </nav>
      </section>
    }
  `,
  styles: [`
    /* v171 — Carte « Ma journée » des maquettes : bleu marine, frise de la journée (06:00 → 22:00). */
    :host { display: block; }
    .pjw {
      display: flex; flex-direction: column; gap: 14px; height: 100%; box-sizing: border-box;
      padding: 18px 20px; border-radius: 18px; color: #fff;
      background: linear-gradient(135deg, #0d2e5b 0%, #123e78 100%);
      box-shadow: 0 14px 34px rgb(13 46 91 / 0.22);
    }
    :host-context(body.theme-dark) .pjw {
      background: linear-gradient(135deg, #12305a 0%, #173d70 100%);
      border: 1px solid rgb(148 184 233 / 0.18); box-shadow: 0 14px 34px rgb(0 0 0 / 0.35);
    }
    .pjw-head { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 8px 12px; }
    .pjw-eyebrow { font-size: 0.74rem; font-weight: 600; color: rgb(255 255 255 / 0.72); }
    .pjw-statut { padding: 3px 10px; border-radius: 999px; font-size: 0.72rem; font-weight: 700;
      background: rgb(255 255 255 / 0.14); color: #fff; }
    .pjw-statut--ok { background: #2dd4bf; color: #04302c; }
    .pjw-titre { margin: 0; font: 600 1rem/1.45 var(--font-display, 'Space Grotesk', sans-serif); color: #fff; }
    .pjw-titre b { color: #5eead4; }
    .pjw-figures { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 10px; }
    .pjw-figures span { display: block; font-size: 0.7rem; font-weight: 600; color: rgb(255 255 255 / 0.66); }
    .pjw-figures b { font: 700 1.3rem var(--font-display, 'Space Grotesk', sans-serif); font-variant-numeric: tabular-nums; color: #fff; }
    .pjw-figures small { margin-left: 4px; white-space: nowrap; font-size: 0.7rem; color: rgb(255 255 255 / 0.66); }
    .pjw-exit { color: #5eead4 !important; }
    .pjw-avancement { height: 6px; border-radius: 999px; background: rgb(255 255 255 / 0.14); overflow: hidden; }
    .pjw-avancement span { display: block; height: 100%; border-radius: inherit; background: #5eead4; transition: width 0.4s ease; }
    .pjw-frise { display: flex; flex-direction: column; gap: 6px; }
    .pjw-piste { position: relative; height: 22px; border-radius: 8px; background: rgb(255 255 255 / 0.1); overflow: hidden; }
    .pjw-seg { position: absolute; top: 0; bottom: 0; background: #2dd4bf; }
    .pjw-seg--pause { background: #f5b74b; }
    .pjw-seg--ouvert { background-image: linear-gradient(90deg, transparent, rgb(255 255 255 / 0.28)); }
    .pjw-maintenant { position: absolute; top: -3px; bottom: -3px; width: 2px; margin-left: -1px; background: #fff; border-radius: 2px; }
    .pjw-graduations { position: relative; height: 14px; font-size: 0.66rem; color: rgb(255 255 255 / 0.6); font-variant-numeric: tabular-nums; }
    .pjw-graduations span { position: absolute; transform: translateX(-50%); }
    .pjw-graduations span:first-child { transform: none; }
    .pjw-graduations span:last-child { transform: translateX(-100%); }
    .pjw-links { display: flex; flex-wrap: wrap; gap: 8px; margin-top: auto; }
    .pjw-btn {
      display: inline-flex; align-items: center; min-height: 32px; padding: 0 12px; border-radius: 10px;
      font-size: 0.78rem; font-weight: 600; text-decoration: none; color: #fff;
      background: rgb(255 255 255 / 0.1); border: 1px solid rgb(255 255 255 / 0.22);
      transition: background-color 0.15s ease;
    }
    .pjw-btn:hover { background: rgb(255 255 255 / 0.2); }
    .pjw-btn:focus-visible { outline: 2px solid #5eead4; outline-offset: 2px; }
    .pjw-btn--plein { background: #fff; color: #0d2e5b; border-color: #fff; }
    .pjw-btn--plein:hover { background: #eef3fa; }
    @media (max-width: 640px) { .pjw-figures { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
  `],
})
export class PointageJourWidgetComponent implements OnInit {
  private readonly svc = inject(PointageService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  readonly formatHms = formatHms;
  readonly formatHeure = formatHeure;
  readonly formatHeuresMinutes = formatHeuresMinutes;

  readonly now = signal(new Date());
  readonly jour = signal<PointageAujourdhuiDto | null>(null);
  readonly equipe = signal(false);
  readonly admin = signal(false);

  /** Production du jour : choix mémorisé dans « Heure de sortie », sinon planning ou régime. */
  readonly production = computed(() => {
    const j = this.jour();
    return productionDuChoix(j?.choixProduction, this.now()) ?? productionDuChoix(j?.productionBase) ?? j?.productionPrevueMinutes ?? 0;
  });

  readonly resultat = computed(() => {
    const j = this.jour();
    // Production et heure de sortie : seulement pour les personnes choisies par l'Admin (régime horaire).
    if (!j?.pointages.length || !j.accesCalculSortie) return null;
    // Même calcul que la page « Heure de sortie » : d'après les pointages du jour.
    return calculerDepuisPointages(j.pointages, this.production(), this.now());
  });
  /** v171 — Frise de la journée, dessinée d'après les pointages reçus (rien sans pointage). */
  readonly frise = computed(() => {
    const j = this.jour();
    if (!j?.pointages.length) return null;
    return friseDuJour(j.pointages, secondesDuJour(this.now()));
  });
  readonly pourcent = computed(() => Math.min(100, Math.max(0, (this.resultat()?.avancement ?? 0) * 100)));
  readonly statut = computed(() => {
    const r = this.resultat();
    if (r) return r.termine ? 'Done ✅' : 'LOADING…';
    const j = this.jour();
    return j ? STATUT_LABELS[j.statut] : '';
  });

  ngOnInit(): void {
    const role = (this.auth.getRole() || '').trim();
    this.equipe.set(ROLE_SETS.congesEquipe.some((r) => r.toLowerCase() === role.toLowerCase()));
    this.admin.set(role.toLowerCase() === 'admin');
    // Rafraîchi toutes les 30 s : suffisant pour l'accueil (la page dédiée compte les secondes).
    const timer = setInterval(() => this.now.set(new Date()), 30_000);
    this.destroyRef.onDestroy(() => clearInterval(timer));
    this.svc.aujourdhui().subscribe({
      next: (j) => this.jour.set(j),
      error: () => this.jour.set(null),
    });
  }
}
