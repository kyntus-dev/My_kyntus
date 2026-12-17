import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterLink } from '@angular/router';
import { type Observable, catchError, of } from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CongeService } from '../../../../core/services/conge.service';
import { PointageService } from '../../../../core/services/pointage.service';
import { PlanningItService } from '../../../../core/services/planning-it.service';
import { PlanningService } from '../../../../core/services/planning.service';
import { NewsletterService, type EmployeeNewsletter } from '../../../../core/services/newsletter.service';
import { FormationTrainingService } from '../../../../core/services/formation-training.service';
import { KyntusSessionService } from '../../../../core/session/kyntus-session.service';
import {
  StatutDemandeLabels,
  TypeCongeLabels,
  StatutDemande,
  type DemandeCongeDto,
  type SoldeCongeDto,
} from '../../../../core/models/conge.models';
import type { PointageSuiviDto } from '../../../../core/models/pointage.models';
import type { PlanningItJourDto } from '../../../../core/models/planning-it.models';
import type { MyAssignedTrainingSessionDto } from '../../../../core/models/formation-training.models';
import { formatDuree, periode } from '../../../pointage/lib/pointage.util';
import { enAttentePlanning, joursAvant, maSemaineIt, resumeConges, resumeFormations } from './accueil-essentiel.util';

/**
 * v173 — « L'essentiel pour vous » sur l'accueil des rôles sans accueil de pilotage (voir
 * afficheEssentiel). Uniquement des données personnelles, lues par les mêmes API « moi » que les
 * pages du compte ; chaque bloc n'est chargé et affiché que si sa page est dans le menu du compte
 * (même droits que le menu latéral). Une API indisponible masque son bloc, sans message d'erreur.
 */
@Component({
  selector: 'app-accueil-essentiel',
  standalone: true,
  imports: [CommonModule, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './accueil-essentiel.component.html',
  styleUrls: ['./accueil-essentiel.component.css'],
})
export class AccueilEssentielComponent {
  /** Adresses des pages du menu du compte (sans paramètres). */
  readonly routes = input<ReadonlySet<string>>(new Set());

  private readonly conges = inject(CongeService);
  private readonly pointage = inject(PointageService);
  private readonly planningIt = inject(PlanningItService);
  private readonly planning = inject(PlanningService);
  private readonly newsletters = inject(NewsletterService);
  private readonly formations = inject(FormationTrainingService);
  private readonly session = inject(KyntusSessionService);
  private readonly destroyRef = inject(DestroyRef);

  readonly aujourdhui = new Date().toLocaleDateString('sv-SE');
  readonly typeLabels = TypeCongeLabels;
  readonly statutLabels = StatutDemandeLabels;
  readonly formatDuree = formatDuree;

  readonly solde = signal<SoldeCongeDto | null>(null);
  readonly demandes = signal<DemandeCongeDto[] | null>(null);
  readonly suivi = signal<PointageSuiviDto | null>(null);
  readonly semaineIt = signal<PlanningItJourDto[] | null>(null);
  readonly sessions = signal<MyAssignedTrainingSessionDto[] | null>(null);
  readonly changements = signal<number | null>(null);
  readonly exceptionnelles = signal<number | null>(null);
  readonly lettres = signal<EmployeeNewsletter[] | null>(null);

  readonly resume = computed(() => resumeConges(this.demandes() ?? [], this.aujourdhui));
  readonly formation = computed(() => resumeFormations(this.sessions() ?? [], this.aujourdhui));
  readonly nonLues = computed(() => (this.lettres() ?? []).filter((l) => !l.isRead));
  readonly demandesPlanning = computed(() => (this.changements() ?? 0) + (this.exceptionnelles() ?? 0));
  readonly afficheDemandesPlanning = computed(() => this.changements() !== null || this.exceptionnelles() !== null);
  readonly rien = computed(
    () =>
      !this.solde() && !this.demandes() && !this.suivi() && !this.semaineIt() && !this.sessions()
      && !this.afficheDemandesPlanning() && !this.lettres(),
  );

  private readonly charges = new Set<string>();

  constructor() {
    effect(() => {
      const r = this.routes();
      if (r.size) this.charger(r);
    });
  }

  a(route: string): boolean {
    return this.routes().has(route);
  }

  /** Appel sans message d'erreur : une API indisponible masque simplement son bloc. */
  private sur<T>(source: Observable<T>): Observable<T | null> {
    return source.pipe(catchError(() => of(null)), takeUntilDestroyed(this.destroyRef));
  }

  private une(cle: string): boolean {
    if (this.charges.has(cle)) return false;
    this.charges.add(cle);
    return true;
  }

  private charger(r: ReadonlySet<string>): void {
    if (r.has('/mes-conges') && this.une('conges')) {
      // Même identifiant que « Mes congés » : celui du jeton (dossier congés de la personne).
      const id = this.session.getSubjectId()?.trim();
      if (id) {
        this.sur(this.conges.getSolde(id)).subscribe((s) => this.solde.set(s));
        this.sur(this.conges.getDemandesByEmploye(id)).subscribe((d) => this.demandes.set(d));
      }
    }
    if (r.has('/pointage/mon-suivi') && this.une('pointage')) {
      const p = periode('paie');
      this.sur(this.pointage.monSuivi(p.du, p.au)).subscribe((s) => this.suivi.set(s));
    }
    if (r.has('/planning-it') && this.une('planning-it')) {
      this.sur(this.planningIt.semaine(this.aujourdhui)).subscribe((s) => this.semaineIt.set(maSemaineIt(s)));
    }
    const authId = this.session.getAuthUserId();
    if (authId && r.has('/mes-demandes-changement') && this.une('changements')) {
      this.sur(this.planning.getMyChangeRequests(authId)).subscribe((d) => this.changements.set(d ? enAttentePlanning(d) : null));
    }
    if (authId && r.has('/mes-demandes-exceptionnelles') && this.une('exceptionnelles')) {
      this.sur(this.planning.getMyExceptionalRequests(authId)).subscribe((d) => this.exceptionnelles.set(d ? enAttentePlanning(d) : null));
    }
    if ((r.has('/mes-formations') || r.has('/mes-sessions')) && this.une('formations')) {
      this.formations.listMyAssignedSessions().then((s) => this.sessions.set(s), () => this.sessions.set(null));
    }
    if (r.has('/mes-newsletters') && this.une('newsletters')) {
      this.sur(this.newsletters.getMyNewsletters()).subscribe((l) => this.lettres.set(l));
    }
  }

  // ── Présentation ────────────────────────────────────────────────────────────────────────────

  joursAvant(iso: string): number {
    return joursAvant(iso, this.aujourdhui);
  }

  plage(d: { dateDebut: string; dateFin: string }): string {
    const f = (v: string) => new Date(v).toLocaleDateString('fr-FR', { day: 'numeric', month: 'short' });
    return d.dateDebut.slice(0, 10) === d.dateFin.slice(0, 10) ? f(d.dateDebut) : `${f(d.dateDebut)} → ${f(d.dateFin)}`;
  }

  badgeConge(s: StatutDemande): string {
    return s === StatutDemande.Validee ? 'ky-badge--success' : 'ky-badge--warning';
  }

  soldePct(): number {
    const s = this.solde();
    return s && s.soldeInitial > 0 ? Math.min(100, Math.max(0, (s.soldeRestant / s.soldeInitial) * 100)) : 0;
  }

  nomJour(iso: string): string {
    return new Date(`${iso}T00:00:00`).toLocaleDateString('fr-FR', { weekday: 'short', day: 'numeric' });
  }

  statutIt(j: PlanningItJourDto): { texte: string; ton: string } {
    if (j.ferie) return { texte: j.ferie, ton: 'neutral' };
    switch (j.statut) {
      case 'Travail': return { texte: j.arrivee ? `Travail · ${j.arrivee}` : 'Travail', ton: 'info' };
      case 'Conge': return { texte: 'Congé', ton: 'success' };
      case 'Recup': return { texte: 'Récup', ton: 'warning' };
      case 'Repos': return { texte: 'Repos', ton: 'neutral' };
      default: return { texte: '—', ton: 'neutral' };
    }
  }

  dateCourte(iso: string): string {
    return new Date(iso).toLocaleDateString('fr-FR', { weekday: 'short', day: 'numeric', month: 'short' });
  }
}
