import { CommonModule } from '@angular/common';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { DOCUMENT } from '@angular/common';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { Subscription } from 'rxjs';
import * as echarts from 'echarts/core';
import type { EChartsCoreOption } from 'echarts/core';
import { BarChart, LineChart, PieChart } from 'echarts/charts';
import { GridComponent, LegendComponent, TooltipComponent } from 'echarts/components';
import { CanvasRenderer } from 'echarts/renderers';
import { NgxEchartsDirective, provideEchartsCore } from 'ngx-echarts';
import { KY_TRAITEMENT } from '../../shared/components/ky-traitement/ky-traitement.components';
import { kyntusThemeCourant } from '../../core/theme/kyntus-theme.service';
import { GlpiDashboardService } from './glpi-dashboard.service';
import type { GlpiAlertes, GlpiEtat, GlpiFiltres, GlpiListe, GlpiTableau } from './glpi-dashboard.models';
import {
  PERIODES_RAPIDES, type PeriodeRapide, bornesPeriode, cartesKpi, classementSupport, filtresParDefaut, formatDate,
  adresseInvalide, formatNombre, formatPeriode, fraicheur, lienGlpi, lignes, nombreFiltres, nomPas, titreSegment,
} from './glpi-dashboard.util';
import {
  lireTheme, optionsCategories, optionsEtages, optionsEvolution, optionsStatuts, optionsSupport,
} from './glpi-dashboard.charts';

echarts.use([BarChart, LineChart, PieChart, GridComponent, LegendComponent, TooltipComponent, CanvasRenderer]);

/**
 * Dashboard GLPI — lecture seule. Les chiffres sont calculés par le service GLPI selon les règles
 * validées ; cet écran ne fait qu'afficher, filtrer et ouvrir la liste des tickets derrière un chiffre.
 */
@Component({
  selector: 'app-glpi-dashboard',
  standalone: true,
  imports: [CommonModule, FormsModule, NgxEchartsDirective, ...KY_TRAITEMENT],
  providers: [provideEchartsCore({ echarts })],
  templateUrl: './glpi-dashboard.component.html',
  styleUrl: './glpi-dashboard.component.css',
})
export class GlpiDashboardComponent {
  private readonly api = inject(GlpiDashboardService);
  private readonly destroyRef = inject(DestroyRef);

  readonly periodes = PERIODES_RAPIDES;
  readonly chartInit = { renderer: 'canvas' as const };
  readonly fmt = formatNombre;
  readonly fmtDate = formatDate;
  readonly lien = lienGlpi;
  readonly nomPas = nomPas;
  private readonly document = inject(DOCUMENT);
  /** Horloge de l'écran : fait vivre « actualisé il y a … » entre deux lectures. */
  private readonly maintenant = signal(Date.now());
  readonly actualisation = signal(false);

  readonly filtres = signal<GlpiFiltres>(filtresParDefaut(new Date()));
  readonly periodeRapide = signal<PeriodeRapide | null>('30j');
  readonly tableau = signal<GlpiTableau | null>(null);
  readonly chargement = signal(false);
  readonly erreur = signal<string | null>(null);
  readonly etatIndispo = signal<GlpiEtat | null>(null);
  readonly modeSupport = signal<'resolus' | 'clos' | 'tous'>('tous');
  readonly filtresOuverts = signal(false);

  readonly segment = signal<string | null>(null);
  readonly liste = signal<GlpiListe | null>(null);
  readonly listeChargement = signal(false);
  readonly listeErreur = signal<string | null>(null);

  readonly cartes = computed(() => (this.tableau() ? cartesKpi(this.tableau()!) : []));
  readonly nbFiltres = computed(() => nombreFiltres(this.filtres()));
  readonly libellePeriode = computed(() => formatPeriode(this.filtres().debut, this.filtres().fin));
  readonly fraicheurTexte = computed(() => fraicheur(this.tableau()?.etat.luLe ?? null, new Date(this.maintenant())));
  readonly enDirect = computed(() => !!this.tableau() && !this.tableau()!.etat.erreur);
  readonly titreListe = computed(() => (this.segment() ? titreSegment(this.segment()!, this.tableau()) : ''));
  readonly classement = computed(() => classementSupport(this.tableau()?.supportIt ?? [], this.modeSupport()));
  readonly totalSupport = computed(() => this.classement().reduce((n, m) => n + m[this.modeSupport()], 0));

  private theme = computed(() => {
    const sombre = kyntusThemeCourant() === 'dark';
    return lireTheme(sombre);
  });
  readonly optEtages = computed<EChartsCoreOption>(() => (this.tableau() ? optionsEtages(this.tableau()!, this.theme()) : {}));
  readonly optStatuts = computed<EChartsCoreOption>(() => (this.tableau() ? optionsStatuts(this.tableau()!, this.theme()) : {}));
  readonly optEvolution = computed<EChartsCoreOption>(() => (this.tableau() ? optionsEvolution(this.tableau()!, this.theme()) : {}));
  readonly optSupport = computed<EChartsCoreOption>(() =>
    this.tableau() ? optionsSupport(this.tableau()!.supportIt, this.modeSupport(), this.theme()) : {});
  readonly optCategories = computed<EChartsCoreOption>(() => (this.tableau() ? optionsCategories(this.tableau()!, this.theme()) : {}));
  readonly hauteurSupport = computed(() => Math.max(220, (this.tableau()?.supportIt.length ?? 0) * (this.modeSupport() === 'tous' ? 46 : 30) + 50));

  private appel?: Subscription;
  private appelListe?: Subscription;

  // ── v93d — alertes mail ──
  readonly alertesOuvert = signal(false);
  readonly alertes = signal<GlpiAlertes | null>(null);
  readonly alertesChargement = signal(false);
  readonly alertesErreur = signal<string | null>(null);
  readonly alertesMessage = signal<string | null>(null);
  readonly alertesEnCours = signal(false);
  readonly saisieActive = signal(true);
  readonly saisieDestinataires = signal('');
  readonly saisieMots = signal('');

  ouvrirAlertes(): void {
    this.alertesOuvert.set(true);
    this.alertesMessage.set(null);
    this.alertesErreur.set(null);
    this.alertesChargement.set(true);
    this.api.alertes()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (a) => { this.remplirAlertes(a); this.alertesChargement.set(false); },
        error: (e: HttpErrorResponse) => {
          this.alertesChargement.set(false);
          this.alertesErreur.set(e.error?.message ?? 'Réglages des alertes indisponibles.');
        },
      });
  }

  private remplirAlertes(a: GlpiAlertes): void {
    this.alertes.set(a);
    this.saisieActive.set(a.active);
    this.saisieDestinataires.set(a.destinataires.join('\n'));
    this.saisieMots.set(a.motsCles.join('\n'));
  }

  enregistrerAlertes(): void {
    const destinataires = lignes(this.saisieDestinataires());
    const motsCles = lignes(this.saisieMots());
    const invalide = adresseInvalide(destinataires);
    this.alertesMessage.set(null);
    if (invalide) { this.alertesErreur.set(`Adresse mail invalide : « ${invalide} ».`); return; }
    if (this.saisieActive() && !destinataires.length) { this.alertesErreur.set('Indiquez au moins un destinataire.'); return; }
    this.alertesErreur.set(null);
    this.alertesEnCours.set(true);
    this.api.reglerAlertes({ active: this.saisieActive(), destinataires, motsCles })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (a) => { this.remplirAlertes(a); this.alertesEnCours.set(false); this.alertesMessage.set('Réglages enregistrés.'); },
        error: (e: HttpErrorResponse) => {
          this.alertesEnCours.set(false);
          this.alertesErreur.set(e.error?.message ?? 'Enregistrement impossible.');
        },
      });
  }

  testerAlertes(): void {
    const destinataires = lignes(this.saisieDestinataires());
    const invalide = adresseInvalide(destinataires);
    this.alertesMessage.set(null);
    if (invalide) { this.alertesErreur.set(`Adresse mail invalide : « ${invalide} ».`); return; }
    if (!destinataires.length) { this.alertesErreur.set('Indiquez au moins un destinataire.'); return; }
    this.alertesErreur.set(null);
    this.alertesEnCours.set(true);
    this.api.testerAlertes(destinataires)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (r) => { this.alertesEnCours.set(false); this.alertesMessage.set(r.message); },
        error: (e: HttpErrorResponse) => {
          this.alertesEnCours.set(false);
          this.alertesErreur.set(e.error?.message ?? 'Envoi du mail de test impossible.');
        },
      });
  }

  constructor() {
    this.charger();
    // À chaud : le tableau se recharge tout seul au rythme des relectures de GLPI (60 s par défaut),
    // seulement quand l'onglet est visible ; sans voile de chargement, les chiffres changent en place.
    let derniere = Date.now();
    const minuterie = setInterval(() => {
      this.maintenant.set(Date.now());
      const rythme = (this.tableau()?.etat.actualisationSecondes ?? 60) * 1000;
      if (this.document.visibilityState !== 'visible' || this.chargement() || this.actualisation()) return;
      if (Date.now() - derniere >= rythme) {
        derniere = Date.now();
        this.charger(true);
      }
    }, 5000);
    const auRetour = () => {
      if (this.document.visibilityState === 'visible' && this.tableau()) {
        derniere = Date.now();
        this.charger(true);
      }
    };
    this.document.addEventListener('visibilitychange', auRetour);
    this.destroyRef.onDestroy(() => {
      clearInterval(minuterie);
      this.document.removeEventListener('visibilitychange', auRetour);
    });
  }

  /** « Actualiser » : relit GLPI tout de suite, puis recharge le tableau. */
  actualiserMaintenant(): void {
    if (this.actualisation()) return;
    this.actualisation.set(true);
    this.api.actualiser()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => { this.actualisation.set(false); this.charger(); },
        error: () => { this.actualisation.set(false); this.charger(); },
      });
  }

  /** silencieux = mise à jour automatique : pas de voile, et une erreur passagère garde les derniers chiffres. */
  charger(silencieux = false): void {
    this.appel?.unsubscribe();
    if (!silencieux) {
      this.chargement.set(true);
      this.erreur.set(null);
    }
    this.appel = this.api.tableau(this.filtres())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (t) => {
          this.tableau.set(t);
          this.etatIndispo.set(null);
          this.erreur.set(null);
          this.chargement.set(false);
        },
        error: (e: HttpErrorResponse) => {
          this.chargement.set(false);
          if (silencieux && this.tableau()) return;
          if (e.status === 503) {
            this.etatIndispo.set((e.error?.etat as GlpiEtat) ?? null);
            this.erreur.set(e.error?.message ?? 'Données GLPI indisponibles.');
          } else if (e.status === 403) {
            this.erreur.set('Vous n’avez pas le droit « Dashboard GLPI ».');
          } else {
            this.erreur.set(e.error?.message ?? 'Le tableau de bord GLPI n’a pas pu être chargé.');
          }
        },
      });
  }

  choisirPeriode(cle: PeriodeRapide): void {
    this.periodeRapide.set(cle);
    this.filtres.update((f) => ({ ...f, ...bornesPeriode(cle, new Date()) }));
    this.charger();
  }

  changerDate(champ: 'debut' | 'fin', valeur: string): void {
    if (!valeur) return;
    this.periodeRapide.set(null);
    this.filtres.update((f) => {
      const n: GlpiFiltres = champ === 'debut' ? { ...f, debut: valeur } : { ...f, fin: valeur };
      // Bornes inversées : l'autre borne suit la date choisie.
      if (n.debut > n.fin) {
        if (champ === 'debut') n.fin = n.debut;
        else n.debut = n.fin;
      }
      return n;
    });
    this.charger();
  }

  changerFiltre(champ: 'etage' | 'type' | 'statut' | 'categorie' | 'technicien', valeur: string | number | null): void {
    const v = valeur === '' || valeur === null || valeur === undefined
      ? null
      : champ === 'type' || champ === 'categorie' || champ === 'technicien' ? Number(valeur) : String(valeur);
    this.filtres.update((f) => ({ ...f, [champ]: v }) as GlpiFiltres);
    this.charger();
  }

  reinitialiser(): void {
    this.periodeRapide.set('30j');
    this.filtres.set(filtresParDefaut(new Date()));
    this.charger();
  }

  ouvrir(segment: string | null | undefined): void {
    if (!segment) return;
    this.segment.set(segment);
    this.liste.set(null);
    this.listeErreur.set(null);
    this.listeChargement.set(true);
    this.appelListe?.unsubscribe();
    this.appelListe = this.api.tickets(this.filtres(), segment)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (l) => {
          this.liste.set(l);
          this.listeChargement.set(false);
        },
        error: (e: HttpErrorResponse) => {
          this.listeChargement.set(false);
          this.listeErreur.set(e.error?.message ?? 'La liste des tickets n’a pas pu être chargée.');
        },
      });
  }

  fermer(): void {
    this.appelListe?.unsubscribe();
    this.segment.set(null);
  }

  /** Clic sur une barre, une part ou un point : ouvre les tickets correspondants. */
  clicGraphique(e: { data?: unknown }): void {
    const seg = (e?.data as { segment?: string } | undefined)?.segment;
    this.ouvrir(seg);
  }

  tonStatut(cle: string): 'ok' | 'warn' | 'bad' | 'neutre' {
    return cle === 'resolu' || cle === 'clos' ? 'ok' : cle === 'en-attente' ? 'warn' : cle === 'nouveau' ? 'bad' : 'neutre';
  }
}
