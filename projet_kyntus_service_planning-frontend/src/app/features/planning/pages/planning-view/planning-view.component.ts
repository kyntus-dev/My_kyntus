import { Component, OnInit, ViewEncapsulation, ChangeDetectorRef, inject } from '@angular/core';
import { JournalActionsService } from '../../../../core/services/journal-actions.service';
import { FormsModule } from '@angular/forms';
import { CommonModule } from '@angular/common';
import { ActivatedRoute, Router } from '@angular/router';
import { switchMap } from 'rxjs/operators';
import { ABSENCE_TYPES } from '../../services/conge.service';
import { libelleAbsence } from '../../lib/absence-code.util';
import { KyntusSessionService } from '../../../../core/session/kyntus-session.service';
import { UserService } from '../../../users/services/user.service';
import {
  PlanningService,
  WeeklyPlanningResponse,
  EmployeePlanning,
  DayAssignment,
  ShiftSimple,
  ShiftOption,
  ShiftConfig,
  WeekShiftConfigResponse,
  SavePlanningCommentDto,
  SetSaturdayHistoryDto
} from '../../services/planning.service';
import { contractLevelLabel } from '../../../../core/hr/user-hr-display.util';
import { BodyPortalDirective } from '../../../../shared/directives/body-portal.directive';
import { downloadHtelPlanningExcel } from '../../lib/htel-planning-xlsx-export';
import { downloadPlanningWeekPdf } from '../../lib/planning-week-pdf-export';
import {
  collectHtelExportAgents,
  formatHtelDateHeader,
  htelCellBreakDisplay,
  htelCellStartDisplay,
  htelWeekDates,
  type HtelDayCell,
  type HtelExportAgentRow,
} from '../../lib/htel-planning-export.util';
import { isPiloteRole } from '../../../../core/org/org-role-assignment';
import { KyntusConfirmService } from '../../../../shared/components/kyntus-confirm/kyntus-confirm.service';
import { PlatformAccessService } from '../../../../core/platform-access/platform-access.service';
import { planningOverrideShiftOptions } from '../../lib/planning-override-shift-options.util';
import { quotaJourSemaine } from '../../lib/quota-jour-semaine.util';

/** Normalise une clé jour (EN technique ou FR affichage). */
function normalizeDayKey(day: string | null | undefined): string {
  return (day ?? '').trim().toLowerCase();
}

/** Alias EN/FR pour retrouver une affectation dans la grille. */
function dayKeyAliases(day: string): Set<string> {
  const groups = [
    ['monday', 'lundi'],
    ['tuesday', 'mardi'],
    ['wednesday', 'mercredi'],
    ['thursday', 'jeudi'],
    ['friday', 'vendredi'],
    ['saturday', 'samedi'],
    ['sunday', 'dimanche'],
  ];
  const key = normalizeDayKey(day);
  for (const g of groups) {
    if (g.includes(key)) return new Set(g);
  }
  return new Set([key]);
}

type PlanningGridRow =
  | { kind: 'header'; modeKey: string; modeTitle: string; modeIndex: number; count: number }
  | { kind: 'employee'; emp: EmployeePlanning; modeKey: string; modeTitle: string; modeIndex: number };

@Component({
  selector: 'app-planning-view',
  standalone: true,
  imports: [CommonModule, FormsModule, BodyPortalDirective],
  templateUrl: './planning-view.component.html',
  styleUrls: ['./planning-view.component.css'],
  encapsulation: ViewEncapsulation.None
})
export class PlanningViewComponent implements OnInit {
  private readonly journalActions = inject(JournalActionsService);

  readonly contractLevelLabel = contractLevelLabel;
  planning:     WeeklyPlanningResponse | null = null;
  shifts:       ShiftSimple[] = [];
  loading       = false;
  publishing    = false;
  /** v125 : « Enregistrer » en cours. */
  enregistrement = false;
  regenerating  = false;
  exporting     = false;
  exportingPdf  = false;
  showExportPreview = false;
  hasConsulted  = false;
  consulting    = false;
  canValidate   = false;
  /** v54 — Droit « Générer le planning › Agir » : régénérer ne demande pas le droit de valider. */
  canGenerer    = false;
  /** Édition grille (overrides, commentaires) — Admin/RH, brouillon ou publié. */
  canEdit = false;
  /** Provenance navigation (retour liste). */
  fromSource: 'validation' | 'equipe' | 'other' = 'other';
  readOnlyBanner = false;
  coverageOpen  = false;
  /** Label de shift dont le détail par mode est déplié (KPI bar multi-mode). */
  expandedShiftKpiLabel: string | null = null;
  error         = '';
  successMsg    = '';
  private planningUserId: number | null = null;

  /** Surbrillance depuis une demande de changement sans switch. */
  highlightAssignmentId: number | null = null;
  highlightUserId: number | null = null;
  highlightDay: string | null = null;
  changeRequestId: number | null = null;
  markingChangeRequest = false;

  // ── Override shift modal ──
  showOverride             = false;
  selectedAssignmentId     = 0;
  selectedEmployeeName     = '';
  selectedDay              = '';
  selectedNewShiftConfigId = 0;       // ✅ SubServiceShiftConfig (nouveau système)
  weekShiftConfigs: any[]  = [];      // ✅ configs chargées une fois pour lun–ven + sam

  // ── Override pause modal ──
  showBreakOverride         = false;
  selectedBreakAssignmentId = 0;
  selectedBreakEmployeeName = '';
  selectedBreakDay          = '';
  selectedNewBreakTime      = '';
  breakSlotOptions: ShiftOption[] = [];

  // ── Day insights modal (diagrammes) ──
  showDayInsights = false;
  insightsDay = '';
  insightsDateLabel = '';
  /** Index du point survolé + index du graphique (0 = global / mode i). */
  availHoverIndex: number | null = null;
  availHoverChartKey: string | null = null;
  availTooltipLeft = 50;
  availTooltipTop = 0;

  // ── Commentaire modal ──
  showCommentModal    = false;
  commentEmployeeId   = 0;
  commentEmployeeName = '';
  commentText         = '';
  savingComment       = false;
// ── Override FÉRIÉ modal ── (ajouter avec les autres variables)
showHolidayOverride         = false;
selectedHolidayEmployeeId   = 0;
selectedHolidayEmployeeName = '';
selectedHolidayAssignmentId = 0;
selectedHolidayDay          = '';
selectedHolidayAction       = 'shift'; // 'shift' | 'off'
selectedHolidayShiftId      = 0;
  // ── Override Samedi modal ──
  showSaturdayOverride         = false;
  selectedSaturdayEmployeeId   = 0;
  selectedSaturdayEmployeeName = '';
  selectedSaturdayAssignmentId = 0;
  selectedSaturdayAction       = ''; // 'work' = OFF → faire travailler | 'off' = WORK → mettre OFF
  selectedSaturdayShiftId      = 0;
  savingSaturday               = false;
  // v120 — horaires saisis à la main sur la case du samedi
  saturdayChoixShifts: any[]   = [];  // v120.1 — horaires du samedi puis ceux de la semaine (ex. 10h)
  saisieManuelleSamedi         = false;
  heureDebutSamedi             = '';
  heureFinSamedi               = '';
  horairesManuelsActuels       = false;
  private currentSubServiceId  = 0;
  saturdayShiftConfigs: any[]  = [];  // ✅ alias de weekShiftConfigs pour le modal samedi

  readonly htelCellStartDisplay = htelCellStartDisplay;
  readonly htelCellBreakDisplay = htelCellBreakDisplay;
  readonly days = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
  readonly dayLabels: Record<string, string> = {
    Monday: 'Lun', Tuesday: 'Mar', Wednesday: 'Mer',
    Thursday: 'Jeu', Friday: 'Ven', Saturday: 'Sam'
  };
  readonly absenceTypes = ABSENCE_TYPES;

  private readonly shiftColorPalette = [
    'shift-color-1', 'shift-color-2', 'shift-color-3', 'shift-color-4',
    'shift-color-5', 'shift-color-6', 'shift-color-7', 'shift-color-8',
  ];

  private shiftColorMap: Record<string, string> = {};

  constructor(
    private route: ActivatedRoute,
    private router: Router,
    private planningService: PlanningService,
    private userService: UserService,
    private session: KyntusSessionService,
    private confirmService: KyntusConfirmService,
    private cdr: ChangeDetectorRef,
    private access: PlatformAccessService,
  ) {}

  ngOnInit(): void {
    const qp = this.route.snapshot.queryParamMap;
    const from = (qp.get('from') || '').toLowerCase();
    this.fromSource =
      from === 'equipe' ? 'equipe' : from === 'validation' ? 'validation' : 'other';
    this.calculerDroits();
    // v115 — Les droits « Accès par rôle / par compte » se chargent en arrière-plan : lus avant la fin
    // du chargement, ils cachaient « Valider » à tout compte autre qu'Admin / RH (chef de projet,
    // superviseur) arrivé directement sur la page (lien, notification, rechargement).
    void this.access.ensureLoaded().catch(() => undefined).then(() => {
      this.calculerDroits();
      if (this.planning) this.canEdit = this.canEditPublishedOrDraft(this.planning.status);
      this.cdr.detectChanges();
    });

    const ha = Number(qp.get('highlightAssignmentId'));
    const hu = Number(qp.get('highlightUserId'));
    const cr = Number(qp.get('changeRequestId'));
    this.highlightAssignmentId = Number.isFinite(ha) && ha > 0 ? ha : null;
    this.highlightUserId = Number.isFinite(hu) && hu > 0 ? hu : null;
    this.highlightDay = qp.get('highlightDay');
    this.changeRequestId = Number.isFinite(cr) && cr > 0 ? cr : null;

    const id = this.route.snapshot.paramMap.get('id');
    if (id) {
      this.userService.getCurrentUser().subscribe({
        next: (user) => {
          this.planningUserId = user?.id ?? null;
          this.loadPlanning(+id);
        },
        error: () => {
          const authId = this.session.getAuthUserId();
          if (authId > 0) {
            this.userService.getUserByAuthId(authId).subscribe({
              next: (user) => {
                this.planningUserId = user?.id ?? null;
                this.loadPlanning(+id);
              },
              error: () => this.loadPlanning(+id),
            });
          } else {
            this.loadPlanning(+id);
          }
        },
      });
      this.loadShifts();
    }
    this.breakSlotOptions = this.planningService.getBreakSlotOptions();
  }

  /**
   * Droits de la page. RH/Admin : correction manuelle des brouillons même si le catalogue IAM est
   * incomplet ; la publication reste canValidate (bouton Valider). Superviseur et chef de projet :
   * « Valider les plannings › Valider » sur leur périmètre (contrôlé côté serveur).
   */
  private calculerDroits(): void {
    const role = this.session.getRole();
    const isAdminRh = role === 'Admin' || role === 'RH';
    this.canValidate = isAdminRh
      || (this.access.hasCatalog()
        && (this.access.canValidate('planning.publish') || this.access.canValidate('planning.validation')));
    // v54 : générer / régénérer relève du droit « Générer le planning », que le RP (chef de projet)
    // possède sur son périmètre. La publication reste au droit de validation.
    this.canGenerer = this.canValidate
      || (this.access.hasCatalog() && this.access.canAct('planning.generate'));
    this.readOnlyBanner = this.fromSource === 'equipe' || !this.canValidate;
  }

  // ── Chargement planning ────────────────────────────
  loadPlanning(id: number): void {
    this.loading = true;
    this.cdr.detectChanges();
    this.planningService.getById(id).subscribe({
      next: data => {
        this.planning = data;
        this.loading  = false;
        this.canEdit = this.canEditPublishedOrDraft(data.status);
        this.buildShiftColorMap(data);

        if (data.subServiceId && data.weekCode) {
          this.loadOverrideShiftConfigs(data.subServiceId, data.weekCode);
        }

        // Ouvrir l’écran = consultation : Valider actif tout de suite
        if (this.canValidate && data.status === 'Draft') {
          this.hasConsulted = true;
          this.recordConsultation();
        }

        this.cdr.detectChanges();
        if (this.highlightAssignmentId) {
          setTimeout(() => this.scrollToHighlightedCell(), 80);
        }
      },
      error: () => { this.loading = false; this.cdr.detectChanges(); }
    });
  }

  private applyOverrideShiftConfigs(r: WeekShiftConfigResponse | null | undefined): void {
    const opts = planningOverrideShiftOptions(r);
    this.weekShiftConfigs = opts.weekday;
    this.saturdayShiftConfigs = opts.saturday;
    this.saturdayChoixShifts = opts.saturdayChoix;
    this.cdr.detectChanges();
  }

  private loadOverrideShiftConfigs(subServiceId: number, weekCode: string): void {
    this.planningService.getShiftConfig(subServiceId, weekCode).subscribe({
      next: (r) => this.applyOverrideShiftConfigs(r),
      error: () => {
        this.planningService.getShiftTemplate(subServiceId).subscribe({
          next: (r) => this.applyOverrideShiftConfigs(r),
          error: () => this.applyOverrideShiftConfigs(null),
        });
      },
    });
  }

  /** Persiste la consultation côté API (requis pour publier) sans bloquer le bouton. */
  private recordConsultation(): void {
    if (!this.planning || !this.planningUserId || this.planning.status !== 'Draft') return;
    this.consulting = true;
    this.planningService.consultPlanning(this.planning.id, this.planningUserId).subscribe({
      next: () => {
        this.hasConsulted = true;
        this.consulting = false;
        this.cdr.detectChanges();
      },
      error: () => {
        this.consulting = false;
        this.cdr.detectChanges();
      },
    });
  }

  buildShiftColorMap(planning: WeeklyPlanningResponse): void {
    this.shiftColorMap = {};
    const labels = [...new Set(
      planning.assignments.flatMap(e => e.days.map(d => d.shiftLabel))
    )].filter(l => l !== 'CONGÉ' && l !== '—');

    labels.forEach((label, index) => {
      this.shiftColorMap[label] =
        this.shiftColorPalette[index % this.shiftColorPalette.length];
    });
  }

  loadShifts(): void {
    this.planningService.getShifts().subscribe({
      next: s => { this.shifts = s; this.cdr.detectChanges(); }
    });
  }

  getShiftColor(label: string): string {
    if (!label || label === 'CONGÉ' || label === '—') return 'shift-off-color';
    return this.shiftColorMap[label] ?? 'shift-color-1';
  }

  // ── Validation ────────────────────────────────────


  /**
   * v125 — « Enregistrer » : enregistre et VALIDE le planning (compté dans le prévu, visible dans
   * l'application), sans notification ni e-mail. « Envoyer les plannings » prévient ensuite.
   */
  async enregistrerPlanning(): Promise<void> {
    if (!this.planning || !this.canValidate || this.enregistrement) return;

    const under = this.planning.status === 'Draft' && this.planning.coverageReport?.hasUnderstaffing;
    if (under) {
      const details = (this.planning.coverageReport?.warnings ?? [])
        .filter(w => !w.includes('débutant'))
        .slice(0, 5)
        .join('\n');
      const ok = await this.confirmService.confirm({
        title: 'Enregistrer et valider le planning',
        message: `Points de couverture à vérifier.\n\n${details}\n\nValider quand même ?`,
        confirmLabel: 'Valider quand même',
      });
      if (!ok) return;
    }

    this.enregistrement = true;
    this.error = '';
    this.planningService.enregistrerPlanning(this.planning.id).subscribe({
      next: data => {
        this.planning = data;
        this.hasConsulted = true;
        this.enregistrement = false;
        this.canEdit = this.canEditPublishedOrDraft(data.status);
        this.successMsg = 'Planning enregistré et validé — compté dans le prévu. Personne n’a été prévenu : « Envoyer les plannings » pour l’envoyer aux équipes.';
        this.cdr.detectChanges();
        setTimeout(() => { this.successMsg = ''; this.cdr.detectChanges(); }, 6000);
      },
      error: err => {
        this.error = err.error?.message || 'Erreur lors de l’enregistrement du planning';
        this.enregistrement = false;
        this.cdr.detectChanges();
      }
    });
  }

  /** v125 — État de l'envoi d'un planning validé. */
  get etatEnvoi(): 'jamais' | 'modifie' | 'envoye' {
    const p = this.planning;
    if (!p?.envoyeLe) return 'jamais';
    if (p.enregistreLe && new Date(p.enregistreLe).getTime() > new Date(p.envoyeLe).getTime()) return 'modifie';
    return 'envoye';
  }

  /** v125 — « Envoyer les plannings » : prévient seulement les équipes (notification + e-mail). */
  async envoyerPlanning(): Promise<void> {
    if (!this.planning || !this.canValidate || this.publishing || this.planning.status !== 'Published') return;
    const agents = new Set((this.planning.assignments ?? []).map(a => a.userId)).size;
    const ok = await this.confirmService.confirm({
      title: 'Envoyer les plannings',
      message: this.etatEnvoi === 'envoye'
        ? `Ce planning a déjà été envoyé. Le renvoyer aux ${agents} agent(s) ?\nIls recevront de nouveau une notification et un e-mail.`
        : `Envoyer le planning ${this.planning.weekCode} aux ${agents} agent(s) ?\nChacun reçoit une notification et son planning par e-mail.`,
      confirmLabel: this.etatEnvoi === 'envoye' ? 'Renvoyer' : 'Envoyer',
    });
    if (!ok) return;

    this.publishing = true;
    this.error = '';
    this.planningService.envoyerPlanning(this.planning.id).subscribe({
      next: data => {
        this.planning = data;
        this.publishing = false;
        this.successMsg = 'Plannings envoyés — les équipes sont prévenues (notification et e-mail).';
        this.cdr.detectChanges();
        setTimeout(() => { this.successMsg = ''; this.cdr.detectChanges(); }, 6000);
      },
      error: err => {
        this.error = err.error?.message || 'Erreur lors de l’envoi des plannings';
        this.publishing = false;
        this.cdr.detectChanges();
      }
    });
  }


  /** Régénère le brouillon (semaine entière) ou un Published (jours restants → Draft à revalider). */
  async regeneratePlanning(): Promise<void> {
    // v54 : droit « Générer le planning » (le RP l'a sur son périmètre), pas celui de valider.
    if (!this.planning || !this.canGenerer) return;
    const isPublished = this.planning.status === 'Published';
    if (this.planning.status !== 'Draft' && !isPublished) return;

    const ok = await this.confirmService.confirm({
      title: 'Régénérer le planning',
      message: isPublished
        ? 'Régénérer les jours restants de ce planning publié ?\n\n' +
          'Les jours passés et aujourd’hui restent figés. Après 15h, demain est aussi figé.\n' +
          'Le planning repassera en brouillon : vous devrez le revalider pour le publier à l’équipe.'
        : 'Régénérer ce planning ?\n\nLes affectations et modifications manuelles de ce brouillon seront recalculées depuis le modèle de shifts.',
      confirmLabel: 'Régénérer',
      variant: 'warning',
    });
    if (!ok) return;

    this.regenerating = true;
    this.error = '';
    this.successMsg = '';

    this.planningService.generateFromConfig({
      subServiceId: this.planning.subServiceId,
      weekCode: this.planning.weekCode,
      weeklyPlanningId: this.planning.id,
    }).subscribe({
      next: () => {
        this.regenerating = false;
        this.successMsg = isPublished
          ? 'Planning régénéré — brouillon à revalider avant publication.'
          : 'Planning régénéré.';
        this.loadPlanning(this.planning!.id);
        setTimeout(() => { this.successMsg = ''; this.cdr.detectChanges(); }, 4000);
        this.cdr.detectChanges();
      },
      error: (err) => {
        this.regenerating = false;
        this.error = err.error?.message ?? 'Erreur régénération.';
        // v51 : la raison est enregistrée sur le planning — on recharge pour l'afficher.
        if (this.planning) this.loadPlanning(this.planning.id);
        this.cdr.detectChanges();
      },
    });
  }

  /**
   * v52 : cellule à plusieurs modes, modes de la semaine pas encore enregistrés par le superviseur.
   * Action explicite : génère tout de suite en reprenant les modes de la dernière semaine
   * enregistrée (mode par défaut pour les agents qui n'en ont pas).
   */
  async genererAvecModesRepris(): Promise<void> {
    if (!this.planning || !this.canGenerer || this.regenerating) return;
    const ok = await this.confirmService.confirm({
      title: 'Générer avec les modes repris',
      message:
        'Les modes de la semaine n\'ont pas été enregistrés par le superviseur.\n\n'
        + 'La grille sera générée tout de suite en reprenant les modes de la dernière semaine '
        + 'enregistrée ; les agents sans mode prennent le mode par défaut. Le superviseur pourra '
        + 'toujours les modifier, puis vous régénérerez.',
      confirmLabel: 'Générer',
      variant: 'warning',
    });
    if (!ok) return;

    this.regenerating = true;
    this.error = '';
    this.successMsg = '';
    this.planningService.generateFromConfig({
      subServiceId: this.planning.subServiceId,
      weekCode: this.planning.weekCode,
      weeklyPlanningId: this.planning.id,
      forcerModes: true,
    }).subscribe({
      next: () => {
        this.regenerating = false;
        this.successMsg = 'Planning généré avec les modes repris — contrôlez la grille puis validez.';
        this.loadPlanning(this.planning!.id);
        setTimeout(() => { this.successMsg = ''; this.cdr.detectChanges(); }, 5000);
        this.cdr.detectChanges();
      },
      error: (err) => {
        this.regenerating = false;
        this.error = err.error?.message ?? 'Erreur de génération.';
        if (this.planning) this.loadPlanning(this.planning.id);
        this.cdr.detectChanges();
      },
    });
  }

  /** v52 : le message rouge d'erreur répète le bandeau d'échec : on n'en affiche qu'un. */
  get erreurDistincte(): string {
    const e = (this.error ?? '').trim();
    const g = (this.planning?.generationErreur ?? '').trim();
    return e && g && e === g ? '' : e;
  }

  get coverageWarnings(): string[] {
    return this.planning?.coverageReport?.warnings ?? [];
  }

  get coverageQuotaWarnings(): string[] {
    return this.coverageWarnings.filter((w) => w.includes('(quota)'));
  }

  get coveragePresenceWarnings(): string[] {
    return this.coverageWarnings.filter(
      (w) => !w.includes('(quota)') && !w.includes('débutant'),
    );
  }

  get levelBalanceAnomalies(): { message: string }[] {
    return this.planning?.coverageReport?.levelBalanceAnomalies ?? [];
  }

  get hasLevelBalanceAnomaly(): boolean {
    return !!this.planning?.coverageReport?.hasLevelBalanceAnomaly;
  }

  daySynthesisFor(day: string) {
    return this.planning?.coverageReport?.daySynthesis?.find(d =>
      dayKeyAliases(day).has(normalizeDayKey(d.day))) ?? null;
  }

  get weekPerfKpis(): {
    plateau: number;
    plateauTarget: number;
    level: number;
    rotation: number;
    rotationOk: number;
    rotationTotal: number;
    extremeBreaks: number;
    extremeRotation: number;
    extremeRotationOk: number;
    extremeRotationTotal: number;
  } | null {
    const r = this.planning?.coverageReport;
    if (!r || r.plateauAvailabilityPercent == null) return null;
    const total = r.rotationEmployeesCount ?? 0;
    const violators = r.rotationViolatorsCount ?? 0;
    const extTotal = r.extremeRotationEmployeesCount ?? total;
    const extViolators = r.extremeRotationViolatorsCount ?? 0;
    return {
      plateau: r.plateauAvailabilityPercent,
      plateauTarget: r.plateauAvailabilityTargetPercent ?? 70,
      level: r.levelBalancePercent ?? 100,
      rotation: r.rotationCompliancePercent ?? 100,
      rotationOk: Math.max(0, total - violators),
      rotationTotal: total,
      extremeBreaks: r.extremeBreakCount ?? 0,
      extremeRotation: r.extremeRotationCompliancePercent ?? 100,
      extremeRotationOk: Math.max(0, extTotal - extViolators),
      extremeRotationTotal: extTotal,
    };
  }

  /** Couleur KPI : vert ≥90 / ambre ≥70 / rouge &lt;70 ; plateau vert si ≥ cible. */
  kpiTone(
    value: number | null | undefined,
    opts?: { plateauTarget?: number },
  ): 'ok' | 'warn' | 'bad' {
    const v = value ?? 100;
    if (opts?.plateauTarget != null) {
      return v >= opts.plateauTarget ? 'ok' : v >= 70 ? 'warn' : 'bad';
    }
    if (v >= 90) return 'ok';
    if (v >= 70) return 'warn';
    return 'bad';
  }

  /** Cas extrêmes : 0 = vert, 1–2 = ambre, ≥3 = rouge. */
  extremeTone(count: number | null | undefined): 'ok' | 'warn' | 'bad' {
    const n = count ?? 0;
    if (n <= 0) return 'ok';
    if (n <= 2) return 'warn';
    return 'bad';
  }

  formatKpiPct(value: number | null | undefined): string {
    if (value == null || Number.isNaN(value)) return '—';
    return `${Math.round(value * 10) / 10} %`;
  }

  openDayInsights(day: string, event?: Event): void {
    event?.stopPropagation();
    this.insightsDay = day;
    this.insightsDateLabel = this.planning?.weekStartDate
      ? this.getDateForDay(this.planning.weekStartDate, day)
      : '';
    this.showDayInsights = true;
  }

  closeDayInsights(): void {
    this.showDayInsights = false;
    this.insightsDay = '';
    this.insightsDateLabel = '';
    this.clearAvailHover();
  }

  get insightsSyn() {
    return this.insightsDay ? this.daySynthesisFor(this.insightsDay) : null;
  }

  get insightsTarget(): number {
    return this.planning?.coverageReport?.plateauAvailabilityTargetPercent ?? 70;
  }

  /** Modes présents sur les assignations (légende), ordre d’affichage stable. */
  getUniqueModeTitles(): string[] {
    return this.getOrderedModeKeys().map((m) => m.title);
  }

  get hasModeAssignments(): boolean {
    return this.getOrderedModeKeys().length > 0;
  }

  /**
   * KPI shifts : en multi-mode, une carte par label (effectif total),
   * détail modes via clic. Mono-mode : une carte par config (inchangé).
   */
  get shiftKpiCards(): {
    shiftLabel: string;
    requiredCount: number;
    percentage: number;
    expandable: boolean;
    modes: { modeTitle: string; requiredCount: number; percentage: number; startTime: string }[];
  }[] {
    const configs = this.planning?.shiftConfigs ?? [];
    if (!configs.length) return [];

    const multi =
      this.hasModeAssignments ||
      configs.some((c) => !!c.shiftModeTitle) ||
      new Set(configs.map((c) => c.shiftLabel)).size < configs.length;

    if (!multi) {
      return configs.map((c) => ({
        shiftLabel: c.shiftLabel,
        requiredCount: c.requiredCount,
        percentage: Number(c.percentage) || 0,
        expandable: false,
        modes: [],
      }));
    }

    const total = configs.reduce((s, c) => s + (c.requiredCount || 0), 0) || 1;
    const byLabel = new Map<string, ShiftConfig[]>();
    for (const c of configs) {
      const key = c.shiftLabel || '—';
      const list = byLabel.get(key) ?? [];
      list.push(c);
      byLabel.set(key, list);
    }

    return [...byLabel.entries()].map(([shiftLabel, list]) => {
      const requiredCount = list.reduce((s, c) => s + (c.requiredCount || 0), 0);
      const percentage = Math.round((requiredCount / total) * 1000) / 10;
      const modes = list
        .map((c) => ({
          modeTitle: (c.shiftModeTitle || '').trim() || 'Sans mode',
          requiredCount: c.requiredCount || 0,
          percentage: Number(c.percentage) || 0,
          startTime: c.startTime || '',
        }))
        .sort((a, b) => a.modeTitle.localeCompare(b.modeTitle, 'fr', { sensitivity: 'base' }));
      return {
        shiftLabel,
        requiredCount,
        percentage,
        expandable: modes.length > 1 || modes.some((m) => m.modeTitle !== 'Sans mode'),
        modes,
      };
    });
  }

  // ── v50 : cohérence effectif / quotas ──────────────────────────────────────

  /**
   * Postes demandés un jour de semaine (lundi → vendredi).
   *
   * v78 — Les shifts du samedi ne sont plus additionnés : ils concernent un autre jour. Avant, le
   * bandeau « N poste(s) demandés par jour » cumulait la semaine et le samedi et annonçait donc plus
   * de postes qu'aucun jour n'en demande réellement. Les modes restent additionnés : chaque agent
   * travaille dans un seul mode, et le quota de chaque mode est calé sur ses propres agents.
   */
  get quotaTotal(): number {
    return quotaJourSemaine(this.planning?.shiftConfigs ?? []);
  }

  /** Agents réellement présents dans la grille (une personne comptée une fois). */
  get effectifPlanifie(): number {
    const ids = new Set((this.planning?.assignments ?? []).map((a) => a.userId));
    return ids.size;
  }

  /** v51 : agents planifiables rattachés aujourd'hui à la cellule (ceux que la grille doit contenir). */
  get effectifCellule(): number {
    return this.planning?.planifiableEmployeeCount ?? this.planning?.totalEffectif ?? 0;
  }

  /**
   * v51 : diagnostic exact de la grille. Chaque cas a une cause et une action distinctes :
   * génération en échec, cellule vide, grille pas encore générée, effectif sous les quotas,
   * effectif modifié depuis la génération. null = tout est cohérent.
   */
  get alerteEffectif(): { titre: string; texte: string } | null {
    if (!this.planning) return null;
    const planifie = this.effectifPlanifie;
    const cellule = this.effectifCellule;
    const quotas = this.quotaTotal;
    const erreur = (this.planning.generationErreur ?? '').trim();

    if (erreur) {
      return {
        titre: 'La génération de cette semaine a échoué',
        texte: `${erreur} Corrigez la cause, puis cliquez sur « Régénérer ».`,
      };
    }
    if (planifie === 0 && cellule === 0) {
      return {
        titre: 'Aucun agent planifiable dans la cellule',
        texte: 'Le Planning ne compte aucun agent de production rattaché à cette cellule '
          + '(l\'encadrement n\'est jamais planifié). Affectez les agents dans Organisation RH, '
          + 'lancez « Synchro organisation », puis régénérez.',
      };
    }
    if (planifie === 0 && this.planning.modesEnAttente) {
      return {
        titre: 'Modes de la semaine non enregistrés',
        texte: 'Cette cellule fonctionne avec plusieurs modes : la génération attend que le '
          + 'superviseur enregistre les modes de la semaine (ou, à défaut, la date limite).',
      };
    }
    if (planifie === 0) {
      return {
        titre: 'Grille non générée',
        texte: `${cellule} agent(s) planifiable(s) sont rattachés à la cellule, mais la grille de `
          + 'cette semaine est vide. Cliquez sur « Régénérer » : en cas d\'échec, la raison '
          + 's\'affichera ici.',
      };
    }
    if (planifie !== cellule) {
      return {
        titre: 'Effectif modifié depuis la génération',
        texte: `La grille contient ${planifie} agent(s), la cellule en compte ${cellule} aujourd'hui. `
          + 'Régénérez pour repartir de l\'effectif actuel.',
      };
    }
    if (quotas > 0 && planifie < quotas) {
      return {
        titre: 'Effectif inférieur aux quotas',
        texte: `${planifie} agent(s) pour ${quotas} poste(s) demandés par jour : c'est l'origine des `
          + 'cases « MANQUE ». Ajustez les quotas (Configuration des horaires › Répartir) ou '
          + 'renforcez la cellule.',
      };
    }
    return null;
  }

  toggleShiftKpiDetail(label: string, expandable: boolean): void {
    if (!expandable) return;
    this.expandedShiftKpiLabel = this.expandedShiftKpiLabel === label ? null : label;
  }

  get isPiloteViewer(): boolean {
    return isPiloteRole(this.session.getRole() ?? '');
  }

  get hasSpecialCaseTickets(): boolean {
    return !this.isPiloteViewer && (this.planning?.assignments ?? []).some((e) => !!e.isSpecialCase);
  }

  get hasPlateauTrainingTickets(): boolean {
    return !this.isPiloteViewer && (this.planning?.assignments ?? []).some((e) => !!e.isPlateauTraining);
  }

  /**
   * Lignes grille : en multi-modes, en-têtes de groupe + employés triés par mode d’appartenance.
   * Mono-mode / sans mode : liste plate inchangée.
   */
  get planningGridRows(): PlanningGridRow[] {
    const assignments = this.planning?.assignments ?? [];
    if (!assignments.length) return [];

    const modes = this.getOrderedModeKeys();
    if (!modes.length) {
      return assignments.map((emp) => ({
        kind: 'employee' as const,
        emp,
        modeKey: '',
        modeTitle: '',
        modeIndex: -1,
      }));
    }

    const modeIndex = new Map(modes.map((m, i) => [m.key, i]));
    const buckets = new Map<string, EmployeePlanning[]>();
    for (const m of modes) buckets.set(m.key, []);
    const orphan: EmployeePlanning[] = [];

    for (const emp of assignments) {
      const home = this.getEmployeeHomeMode(emp);
      if (!home.key || !buckets.has(home.key)) {
        orphan.push(emp);
        continue;
      }
      buckets.get(home.key)!.push(emp);
    }

    const byName = (a: EmployeePlanning, b: EmployeePlanning) =>
      a.fullName.localeCompare(b.fullName, 'fr', { sensitivity: 'base' });

    const rows: PlanningGridRow[] = [];
    for (const m of modes) {
      const list = (buckets.get(m.key) ?? []).slice().sort(byName);
      if (!list.length) continue;
      const idx = modeIndex.get(m.key) ?? 0;
      rows.push({
        kind: 'header',
        modeKey: m.key,
        modeTitle: m.title,
        modeIndex: idx,
        count: list.length,
      });
      for (const emp of list) {
        rows.push({
          kind: 'employee',
          emp,
          modeKey: m.key,
          modeTitle: m.title,
          modeIndex: idx,
        });
      }
    }

    if (orphan.length) {
      const orphanIdx = modes.length;
      orphan.sort(byName);
      rows.push({
        kind: 'header',
        modeKey: 'orphan',
        modeTitle: 'Sans mode',
        modeIndex: orphanIdx,
        count: orphan.length,
      });
      for (const emp of orphan) {
        rows.push({
          kind: 'employee',
          emp,
          modeKey: 'orphan',
          modeTitle: 'Sans mode',
          modeIndex: orphanIdx,
        });
      }
    }

    return rows;
  }

  /** Mode d’appartenance hebdo = le plus fréquent hors congé/férié (priorité jours non-switch). */
  getEmployeeHomeMode(emp: EmployeePlanning): { key: string; title: string; profileId: number | null } {
    type Acc = { profileId: number | null; title: string; n: number; nonOverride: number };
    const counts = new Map<string, Acc>();

    for (const d of emp.days ?? []) {
      if (d.isOnLeave || d.isHoliday) continue;
      const title = (d.shiftModeTitle ?? '').trim();
      const profileId = d.shiftModeProfileId ?? null;
      if (!title && profileId == null) continue;
      const key = profileId != null ? `id:${profileId}` : `t:${title}`;
      const cur = counts.get(key) ?? { profileId, title, n: 0, nonOverride: 0 };
      cur.n++;
      if (!d.isModeOverride) cur.nonOverride++;
      if (!cur.title && title) cur.title = title;
      if (cur.profileId == null && profileId != null) cur.profileId = profileId;
      counts.set(key, cur);
    }

    if (!counts.size) return { key: '', title: '', profileId: null };

    const best = [...counts.entries()].sort((a, b) => {
      if (b[1].nonOverride !== a[1].nonOverride) return b[1].nonOverride - a[1].nonOverride;
      if (b[1].n !== a[1].n) return b[1].n - a[1].n;
      return a[1].title.localeCompare(b[1].title, 'fr', { numeric: true });
    })[0];

    return { key: best[0], title: best[1].title || 'Mode', profileId: best[1].profileId };
  }

  private getOrderedModeKeys(): { key: string; title: string }[] {
    const map = new Map<string, string>();
    for (const emp of this.planning?.assignments ?? []) {
      for (const d of emp.days ?? []) {
        const title = (d.shiftModeTitle ?? '').trim();
        const profileId = d.shiftModeProfileId ?? null;
        if (!title && profileId == null) continue;
        const key = profileId != null ? `id:${profileId}` : `t:${title}`;
        if (!map.has(key)) map.set(key, title || `Mode ${profileId}`);
        else if (title && map.get(key)?.startsWith('Mode ')) map.set(key, title);
      }
    }
    return [...map.entries()]
      .map(([key, title]) => ({ key, title }))
      .sort((a, b) => a.title.localeCompare(b.title, 'fr', { numeric: true, sensitivity: 'base' }));
  }

  modeRowClass(modeIndex: number): string {
    if (modeIndex < 0) return '';
    return `row-mode-${modeIndex % 8}`;
  }

  /** Index couleur mode pour une cellule jour (override inclus), sinon fallback ligne. */
  modeIndexForAssignment(
    a: { shiftModeTitle?: string | null; shiftModeProfileId?: number | null } | null | undefined,
    fallback: number
  ): number {
    if (!a) return fallback >= 0 ? fallback % 8 : 0;
    const title = (a.shiftModeTitle ?? '').trim();
    const profileId = a.shiftModeProfileId ?? null;
    if (!title && profileId == null) return fallback >= 0 ? fallback % 8 : 0;
    const key = profileId != null ? `id:${profileId}` : `t:${title}`;
    const modes = this.getOrderedModeKeys();
    const idx = modes.findIndex((m) => m.key === key);
    if (idx >= 0) return idx % 8;
    return fallback >= 0 ? fallback % 8 : 0;
  }

  /** Groupes de quotas par mode pour le modal insights. */
  quotaGroupsByMode(syn = this.insightsSyn): { title: string; shifts: NonNullable<typeof syn>['shifts'] }[] {
    const shifts = syn?.shifts ?? [];
    if (!shifts.length) return [];
    const hasModes = shifts.some((s) => !!s.shiftModeTitle);
    if (!hasModes) return [{ title: '', shifts }];
    const map = new Map<string, typeof shifts>();
    for (const s of shifts) {
      const key = s.shiftModeTitle?.trim() || 'Sans mode';
      const list = map.get(key) ?? [];
      list.push(s);
      map.set(key, list);
    }
    return [...map.entries()].map(([title, group]) => ({ title, shifts: group }));
  }

  availHoverPoint(timeline?: { time: string; presentCount: number; onBreakCount: number; availableCount: number; availabilityPercent: number }[] | null) {
    const pts = timeline ?? this.insightsSyn?.availabilityTimeline ?? [];
    if (this.availHoverIndex == null || this.availHoverIndex < 0 || this.availHoverIndex >= pts.length) {
      return null;
    }
    return pts[this.availHoverIndex];
  }

  clearAvailHover(): void {
    this.availHoverIndex = null;
    this.availHoverChartKey = null;
  }

  onAvailChartMove(
    event: MouseEvent,
    chartKey: string,
    timeline?: { time: string; availabilityPercent: number }[] | null,
  ): void {
    const pts = timeline ?? this.insightsSyn?.availabilityTimeline ?? [];
    if (pts.length === 0) {
      this.clearAvailHover();
      return;
    }

    this.availHoverChartKey = chartKey;
    const el = event.currentTarget as HTMLElement;
    const rect = el.getBoundingClientRect();
    const xPct = Math.max(0, Math.min(1, (event.clientX - rect.left) / Math.max(1, rect.width)));
    const n = pts.length;
    const idx = n === 1 ? 0 : Math.round(xPct * (n - 1));
    this.availHoverIndex = idx;
    this.availTooltipLeft = n === 1 ? 50 : (idx / (n - 1)) * 100;
    const pct = Math.max(0, Math.min(100, Number(pts[idx].availabilityPercent)));
    this.availTooltipTop = ((40 - pct * 0.38) / 48) * 100;
  }

  isAvailChartHovered(chartKey: string): boolean {
    return this.availHoverChartKey === chartKey && this.availHoverIndex != null;
  }

  /** SVG polyline points for availability % (viewBox 0 0 100 40). */
  availabilityChartPoints(timeline?: { availabilityPercent: number }[] | null): { x: number; y: number }[] {
    const pts = timeline ?? this.insightsSyn?.availabilityTimeline ?? [];
    if (pts.length === 0) return [];
    const n = pts.length;
    return pts.map((p, i) => ({
      x: n === 1 ? 50 : (i / (n - 1)) * 100,
      y: 40 - Math.max(0, Math.min(100, Number(p.availabilityPercent))) * 0.38,
    }));
  }

  availHoverMarker(chartKey: string, timeline?: { availabilityPercent: number }[] | null): { x: number; y: number } | null {
    if (!this.isAvailChartHovered(chartKey) || this.availHoverIndex == null) return null;
    const pts = this.availabilityChartPoints(timeline);
    return pts[this.availHoverIndex] ?? null;
  }

  availabilityPolyline(timeline?: { availabilityPercent: number }[] | null): string {
    return this.availabilityChartPoints(timeline)
      .map((p) => `${p.x.toFixed(2)},${p.y.toFixed(2)}`)
      .join(' ');
  }

  availabilityAreaPath(timeline?: { availabilityPercent: number }[] | null): string {
    const pts = this.availabilityChartPoints(timeline);
    if (pts.length === 0) return '';
    const line = pts.map((p) => `L ${p.x.toFixed(2)} ${p.y.toFixed(2)}`).join(' ');
    const lastX = pts[pts.length - 1].x;
    return `M 0 40 ${line} L ${lastX.toFixed(2)} 40 Z`;
  }

  targetLineY(targetPercent?: number): number {
    const t = targetPercent ?? this.insightsTarget;
    return 40 - Math.max(0, Math.min(100, t)) * 0.38;
  }

  availabilityTickLabels(timeline?: { time: string }[] | null): { x: number; label: string }[] {
    const pts = timeline ?? this.insightsSyn?.availabilityTimeline ?? [];
    if (pts.length === 0) return [];
    const n = pts.length;
    const indexes =
      n <= 8
        ? pts.map((_, i) => i)
        : [0, Math.floor((n - 1) / 3), Math.floor((2 * (n - 1)) / 3), n - 1].filter(
            (v, i, a) => a.indexOf(v) === i,
          );
    return indexes.map((i) => ({
      x: n === 1 ? 50 : (i / (n - 1)) * 100,
      label: pts[i].time,
    }));
  }

  maxQuotaCount(syn = this.insightsSyn): number {
    const shifts = syn?.shifts ?? [];
    if (!shifts.length) return 1;
    return Math.max(1, ...shifts.map((s) => Math.max(s.assignedCount, s.requiredCount)));
  }

  maxLevelCount(syn = this.insightsSyn): number {
    if (!syn) return 1;
    if (syn.day === 'Saturday') {
      return Math.max(1, syn.saturdayBeginners ?? 0, syn.saturdaySeniors ?? 0);
    }
    const shifts = syn.shifts ?? [];
    if (!shifts.length) return 1;
    return Math.max(
      1,
      ...shifts.map((s) => Math.max(s.beginnerCount ?? 0, s.seniorCount ?? 0)),
    );
  }

  /** Chips actionnables sous l’en-tête de jour (sous-effectif, excédent, débutant seul). */
  dayDecisionChips(day: string): { label: string; kind: 'shortage' | 'surplus' | 'alone' }[] {
    const syn = this.daySynthesisFor(day);
    if (!syn) return [];
    const chips: { label: string; kind: 'shortage' | 'surplus' | 'alone' }[] = [];

    if (day === 'Saturday') {
      const beginners = syn.saturdayBeginners ?? 0;
      const seniors = syn.saturdaySeniors ?? 0;
      if (beginners > 0 && seniors === 0) {
        chips.push({ label: 'Débutant seul · samedi', kind: 'alone' });
      }
      return chips;
    }

    if (!syn.shifts?.length) return chips;

    for (const s of syn.shifts) {
      const delta = s.delta ?? 0;
      if (delta < 0) {
        chips.push({ label: `Manque ${Math.abs(delta)} · ${s.shiftLabel}`, kind: 'shortage' });
      } else if (delta > 0) {
        chips.push({ label: `Excédent ${delta} · ${s.shiftLabel}`, kind: 'surplus' });
      }
      if (s.hasLevelBalanceAnomaly) {
        chips.push({
          label: `Débutant seul · ${this.shiftKindContext(s.shiftKind)}`,
          kind: 'alone',
        });
      }
    }
    return chips;
  }

  private shiftKindContext(kind?: string): string {
    switch ((kind ?? '').toLowerCase()) {
      case 'opening':
        return 'ouverture';
      case 'closing':
        return 'fermeture';
      default:
        return 'milieu';
    }
  }

  daySynthTooltip(day: string): string {
    const parts = this.dayDecisionChips(day).map((c) => c.label);
    const syn = this.daySynthesisFor(day);
    if (syn?.leaveCount) parts.unshift(`${syn.leaveCount} absence(s)`);
    return parts.join(' · ');
  }

  dayHasLevelAnomaly(day: string): boolean {
    const syn = this.daySynthesisFor(day);
    if (day === 'Saturday') {
      const beginners = syn?.saturdayBeginners ?? 0;
      const seniors = syn?.saturdaySeniors ?? 0;
      return beginners > 0 && seniors === 0;
    }
    return !!syn?.shifts?.some(s => s.hasLevelBalanceAnomaly);
  }

  getAssignment(employee: EmployeePlanning, day: string): DayAssignment | null {
    const aliases = dayKeyAliases(day);
    return employee.days.find(d => aliases.has(normalizeDayKey(d.day))) ?? null;
  }

  isHighlightedAssignment(a: DayAssignment | null): boolean {
    if (!a || !this.highlightAssignmentId) return false;
    return a.assignmentId === this.highlightAssignmentId;
  }

  isHighlightedEmployee(emp: EmployeePlanning): boolean {
    return this.highlightUserId != null && emp.userId === this.highlightUserId;
  }

  private scrollToHighlightedCell(): void {
    const el = document.querySelector('.cell-change-request-highlight');
    if (el) {
      el.scrollIntoView({ behavior: 'smooth', block: 'center', inline: 'center' });
    }
  }

  markChangeRequestTreated(): void {
    if (!this.changeRequestId || this.markingChangeRequest) return;
    const authUserId = this.session.getAuthUserId();
    if (!authUserId) {
      this.error = 'Session invalide — reconnectez-vous.';
      return;
    }
    this.markingChangeRequest = true;
    this.planningService.approveChangeRequest(this.changeRequestId, authUserId).subscribe({
      next: () => {
        this.markingChangeRequest = false;
        this.successMsg = 'Demande marquée comme traitée.';
        this.changeRequestId = null;
        this.highlightAssignmentId = null;
        this.highlightUserId = null;
        this.highlightDay = null;
        this.cdr.detectChanges();
        setTimeout(() => this.goToChangeRequests(), 800);
      },
      error: (err) => {
        this.markingChangeRequest = false;
        this.error = err.error?.message ?? 'Impossible de clôturer la demande.';
        this.cdr.detectChanges();
      },
    });
  }

  goToChangeRequests(): void {
    void this.router.navigate(['/planning/change-requests']);
  }

  openExportPreview(): void {
    if (!this.planning) return;
    this.showExportPreview = true;
    this.cdr.detectChanges();
  }

  closeExportPreview(): void {
    this.showExportPreview = false;
  }

  get htelExportPreviewRows(): HtelExportAgentRow[] {
    return this.planning ? collectHtelExportAgents([this.planning]) : [];
  }

  get htelExportHeaderDates(): Date[] {
    return this.planning ? htelWeekDates(this.planning.weekStartDate) : [];
  }

  formatHtelHeaderDate(date: Date): string {
    return formatHtelDateHeader(date);
  }

  htelStartCellClass(cell: HtelDayCell): string {
    if (cell.kind === 'absence') return 'export-htel-cp';
    if (cell.kind === 'f') return 'export-htel-f';
    return '';
  }

  async exportPlanningPdf(): Promise<void> {
    if (!this.planning || this.exportingPdf) return;
    this.exportingPdf = true;
    this.error = '';
    try {
      await downloadPlanningWeekPdf(this.planning, {
        getAbsenceLabel: v => this.getAbsenceLabel(v),
        shiftColorMap: this.shiftColorMap,
        statusLabel: this.getStatusLabel(this.planning.status),
      });
      this.successMsg = `Export PDF — ${this.planning.weekCode}`;
    } catch (err) {
      console.error(err);
      this.error = 'Impossible d’exporter le PDF.';
    } finally {
      this.exportingPdf = false;
      this.cdr.detectChanges();
    }
  }

  async exportPlanningWeek(): Promise<void> {
    if (!this.planning || this.exporting) return;
    this.exporting = true;
    this.error = '';
    try {
      await downloadHtelPlanningExcel([this.planning]);
      this.successMsg = `Export Excel — ${this.planning.weekCode}`;
      this.journalActions.declarerExport(`Export Excel du planning — semaine ${this.planning.weekCode}`, this.planning.subServiceName);
    } catch (err) {
      console.error(err);
      this.error = 'Impossible d’exporter le planning.';
    } finally {
      this.exporting = false;
      this.cdr.detectChanges();
    }
  }

  // ── Override SHIFT (lun–ven) ──────────────────────
  openOverride(employee: EmployeePlanning, day: string, event: Event): void {
    event.stopPropagation();
    if (!this.canEdit) return;
    if (day === 'Saturday') return;
    const assignment = this.getAssignment(employee, day);
    if (!assignment || assignment.isOnLeave) return;

    this.selectedAssignmentId     = assignment.assignmentId;
    this.selectedEmployeeName     = employee.fullName;
    this.selectedDay              = this.dayLabels[day] ?? day;
    this.selectedNewShiftConfigId = 0; // ✅ reset
    this.showOverride             = true;
    this.cdr.detectChanges();
  }

  closeOverride(): void {
    this.showOverride = false;
    this.cdr.detectChanges();
  }

  private afterManualOverride(message: string): void {
    // v125 : un planning déjà envoyé ou enregistré compte aussitôt dans le prévu ; sinon il faut
    // « Enregistrer ». « Envoyer les plannings » prévient les équipes.
    this.successMsg = message.replace(
      'validez pour republier.',
      '« Enregistrer » pour valider le changement, puis « Envoyer les plannings » pour prévenir les équipes.');
    if (this.planning) this.loadPlanning(this.planning.id);
    this.cdr.detectChanges();
    setTimeout(() => { this.successMsg = ''; this.cdr.detectChanges(); }, 4000);
  }

  confirmOverride(): void {
    if (!this.selectedNewShiftConfigId) return; // ✅

    this.planningService.overrideShift({
      shiftAssignmentId:          this.selectedAssignmentId,
      newShiftId:                 0,                             // ancien système inutilisé
      newSubServiceShiftConfigId: this.selectedNewShiftConfigId  // ✅ nouveau système
    }).subscribe({
      next: () => {
        this.showOverride = false;
        this.afterManualOverride('Shift modifié — validez pour republier.');
      },
      error: err => {
        this.error = `Erreur : ${err.error?.message ?? 'Erreur serveur'}`;
        this.cdr.detectChanges();
      }
    });
  }

  // ── Override PAUSE ────────────────────────────────
  openBreakOverride(employee: EmployeePlanning, day: string, event: Event): void {
    event.stopPropagation();
    if (!this.canEdit) return;
    const assignment = this.getAssignment(employee, day);
    if (!assignment || assignment.isOnLeave || !assignment.breakTime) return;

    this.selectedBreakAssignmentId = assignment.assignmentId;
    this.selectedBreakEmployeeName = employee.fullName;
    this.selectedBreakDay          = this.dayLabels[day] ?? day;
    this.selectedNewBreakTime      = assignment.breakTime;
    this.breakSlotOptions          = this.resolveBreakSlotOptions(assignment);
    this.showBreakOverride         = true;
    this.cdr.detectChanges();
  }

  private resolveBreakSlotOptions(assignment: DayAssignment): ShiftOption[] {
    const cfg = this.planning?.shiftConfigs?.find(
      (c) => c.shiftLabel === assignment.shiftLabel || c.startTime === assignment.startTime
    );
    const duration = cfg?.breakDurationMinutes && cfg.breakDurationMinutes > 0
      ? cfg.breakDurationMinutes
      : 60;
    const slots = cfg?.breakSlots?.length
      ? cfg.breakSlots
      : this.planningService.getBreakSlotOptions().map((o) => o.value);

    return slots.map((start) => {
      const end = this.addMinutesToTime(start, duration);
      return {
        value: start,
        label: end ? `${start} → ${end}` : start,
      };
    });
  }

  private addMinutesToTime(time: string, minutes: number): string {
    const [h, m] = time.split(':').map(Number);
    if (Number.isNaN(h) || Number.isNaN(m)) return '';
    const total = h * 60 + m + minutes;
    const eh = Math.floor(total / 60) % 24;
    const em = total % 60;
    return `${eh.toString().padStart(2, '0')}:${em.toString().padStart(2, '0')}`;
  }

  closeBreakOverride(): void {
    this.showBreakOverride = false;
    this.cdr.detectChanges();
  }

  confirmBreakOverride(): void {
    if (!this.selectedNewBreakTime) return;
    this.planningService.overrideBreakTime({
      shiftAssignmentId: this.selectedBreakAssignmentId,
      newBreakTime:      this.selectedNewBreakTime
    }).subscribe({
      next: () => {
        this.showBreakOverride = false;
        this.afterManualOverride('Pause modifiée — validez pour republier.');
      },
      error: err => {
        this.error = `Erreur : ${err.error?.message ?? 'Erreur serveur'}`;
        this.cdr.detectChanges();
      }
    });
  }

  // ── Override SAMEDI ───────────────────────────────
  openSaturdayOverride(employee: EmployeePlanning, event: Event): void {
    event.stopPropagation();
    if (!this.canEdit) return;
    if (!this.planning || !this.canEditPublishedOrDraft(this.planning.status)) return;

    const assignment = this.getAssignment(employee, 'Saturday');

    this.selectedSaturdayEmployeeId   = employee.userId;
    this.selectedSaturdayEmployeeName = employee.fullName;
    this.selectedSaturdayAssignmentId = assignment?.assignmentId ?? 0;
    this.selectedSaturdayAction       = assignment && !assignment.isOnLeave ? 'off' : 'work';
    this.selectedSaturdayShiftId      = 0;
    // v120 — horaires de la case (saisis à la main ou ceux de l'horaire) proposés pour une saisie manuelle.
    const travaille = !!assignment && !assignment.isOnLeave && !assignment.isHoliday;
    this.horairesManuelsActuels       = travaille && !!assignment?.horairesManuels;
    this.saisieManuelleSamedi         = this.horairesManuelsActuels;
    this.heureDebutSamedi             = travaille ? (assignment?.startTime ?? '') : '';
    this.heureFinSamedi               = travaille ? (assignment?.endTime ?? '') : '';
    this.showSaturdayOverride         = true;

    if (this.saturdayShiftConfigs.length === 0 && this.planning.subServiceId && this.planning.weekCode) {
      this.loadOverrideShiftConfigs(this.planning.subServiceId, this.planning.weekCode);
    }

    this.cdr.detectChanges();
  }

  closeSaturdayOverride(): void {
    this.showSaturdayOverride = false;
    this.cdr.detectChanges();
  }

  confirmSaturdayOverride(): void {
  if (!this.planning) return;
  this.savingSaturday = true;
  this.error          = '';
 
  if (this.selectedSaturdayAction === 'off') {
    // ✅ FIX — WORK → OFF :
    // 1. Supprimer l'assignation samedi en base
    // 2. Sauvegarder dans l'historique
    this.planningService.setSaturdayOff(
      this.planning.id,
      this.selectedSaturdayEmployeeId
    ).subscribe({
      next: () => {
        // Sauvegarder dans l'historique (non bloquant)
        const dto: SetSaturdayHistoryDto = {
          subServiceId: this.planning!.subServiceId,
          weekCode:     this.planning!.weekCode,
          entries:      [{ userId: this.selectedSaturdayEmployeeId, workedSaturday: false }]
        };
        this.planningService.saveSaturdayHistory(dto).subscribe();
 
        this.savingSaturday       = false;
        this.showSaturdayOverride = false;
        this.afterManualOverride('Samedi mis à OFF — validez pour republier.');
      },
      error: err => {
        this.savingSaturday = false;
        this.error = `Erreur : ${err.error?.message ?? 'Erreur serveur'}`;
        this.cdr.detectChanges();
      }
    });
 
  } else {
    // OFF → WORK
    if (!this.samediPretATravailler) {
      this.savingSaturday = false;
      return;
    }
 
    const manuel = this.saisieManuelleSamedi && !!this.heureDebutSamedi && !!this.heureFinSamedi;
    this.planningService.overrideSaturdayShift({
      shiftAssignmentId:          this.selectedSaturdayAssignmentId,
      newSubServiceShiftConfigId: this.selectedSaturdayShiftId,
      weeklyPlanningId:           this.planning.id,
      userId:                     this.selectedSaturdayEmployeeId,
      heureDebut:                 manuel ? this.heureDebutSamedi : null,
      heureFin:                   manuel ? this.heureFinSamedi : null
    }).subscribe({
      next: () => {
        // Sauvegarder dans l'historique
        const dto: SetSaturdayHistoryDto = {
          subServiceId: this.planning!.subServiceId,
          weekCode:     this.planning!.weekCode,
          entries: [{ userId: this.selectedSaturdayEmployeeId, workedSaturday: true }]
        };
        this.planningService.saveSaturdayHistory(dto).subscribe();
 
        this.savingSaturday       = false;
        this.showSaturdayOverride = false;
        this.afterManualOverride('Samedi mis à jour — validez pour republier.');
      },
      error: err => {
        this.savingSaturday = false;
        this.error = `Erreur : ${err.error?.message ?? 'Erreur serveur'}`;
        this.cdr.detectChanges();
      }
    });
  }
}

  /** v120 — « Faire travailler » : un shift choisi, ou des horaires saisis à la main. */
  get samediPretATravailler(): boolean {
    return !!this.selectedSaturdayShiftId
      || (this.saisieManuelleSamedi && !!this.heureDebutSamedi && !!this.heureFinSamedi);
  }

  /**
   * v120.1 — Agent qui travaille ce samedi : changer de shift (liste complète, ex. 10h) et/ou saisir les
   * horaires à la main. Sans shift choisi, le shift le plus proche des heures saisies est retenu.
   */
  get samediModifiable(): boolean {
    const manuelComplet = this.saisieManuelleSamedi && !!this.heureDebutSamedi && !!this.heureFinSamedi;
    const retourPrevu = this.horairesManuelsActuels && !this.saisieManuelleSamedi;
    return !!this.selectedSaturdayShiftId || manuelComplet || retourPrevu;
  }

  enregistrerHorairesSamedi(effacer = false): void {
    if (!this.planning) return;
    const manuel = !effacer && this.saisieManuelleSamedi && !!this.heureDebutSamedi && !!this.heureFinSamedi;
    const shift = effacer ? 0 : this.selectedSaturdayShiftId;
    const retour = effacer || (!manuel && !shift && this.horairesManuelsActuels);
    if (!manuel && !shift && !retour) return;
    this.savingSaturday = true;
    this.error          = '';
    this.planningService.overrideSaturdayShift({
      shiftAssignmentId:          this.selectedSaturdayAssignmentId,
      newSubServiceShiftConfigId: shift,
      weeklyPlanningId:           this.planning.id,
      userId:                     this.selectedSaturdayEmployeeId,
      heureDebut:                 manuel ? this.heureDebutSamedi : null,
      heureFin:                   manuel ? this.heureFinSamedi : null,
      effacerHorairesManuels:     retour && !shift
    }).subscribe({
      next: () => {
        this.savingSaturday       = false;
        this.showSaturdayOverride = false;
        this.afterManualOverride(retour && !shift
          ? 'Samedi revenu à l’horaire prévu — validez pour republier.'
          : 'Samedi modifié — validez pour republier.');
      },
      error: err => {
        this.savingSaturday = false;
        this.error = `Erreur : ${err.error?.message ?? 'Erreur serveur'}`;
        this.cdr.detectChanges();
      }
    });
  }

  private getSubServiceIdFromPlanning(): number {
    return this.planning?.subServiceId ?? 0;
  }
// ── Override FÉRIÉ ─── (ajouter avec les autres méthodes)
openHolidayOverride(employee: EmployeePlanning, day: string, event: Event): void {
  event.stopPropagation();
  if (!this.canEdit) return;
  if (!this.planning || !this.canEditPublishedOrDraft(this.planning.status)) return;

  const assignment = this.getAssignment(employee, day);
  if (!assignment || !assignment.isHoliday) return;

  this.selectedHolidayEmployeeId   = employee.userId;
  this.selectedHolidayEmployeeName = employee.fullName;
  this.selectedHolidayAssignmentId = assignment.assignmentId;
  this.selectedHolidayDay          = this.dayLabels[day] ?? day;
  this.selectedHolidayAction       = 'shift';
  this.selectedHolidayShiftId      = 0;
  this.showHolidayOverride         = true;
  this.cdr.detectChanges();
}

closeHolidayOverride(): void {
  this.showHolidayOverride = false;
  this.cdr.detectChanges();
}

confirmHolidayOverride(): void {
  if (!this.planning) return;

  if (this.selectedHolidayAction === 'off') {
    // Mettre en repos — réutiliser setSaturdayOff ou overrideShift avec repos
    this.planningService.overrideShift({
      shiftAssignmentId:          this.selectedHolidayAssignmentId,
      newShiftId:                 0,
      newSubServiceShiftConfigId: 0  // 0 = repos
    }).subscribe({
      next: () => {
        this.showHolidayOverride = false;
        this.afterManualOverride('Jour modifié en repos — validez pour republier.');
      },
      error: err => {
        this.error = `Erreur : ${err.error?.message ?? 'Erreur serveur'}`;
        this.cdr.detectChanges();
      }
    });
  } else {
    if (!this.selectedHolidayShiftId) return;
    this.planningService.overrideShift({
      shiftAssignmentId:          this.selectedHolidayAssignmentId,
      newShiftId:                 0,
      newSubServiceShiftConfigId: this.selectedHolidayShiftId
    }).subscribe({
      next: () => {
        this.showHolidayOverride = false;
        this.afterManualOverride('Shift assigné — validez pour republier.');
      },
      error: err => {
        this.error = `Erreur : ${err.error?.message ?? 'Erreur serveur'}`;
        this.cdr.detectChanges();
      }
    });
  }
}
  // ── COMMENTAIRE ───────────────────────────────────
  openCommentModal(employee: EmployeePlanning, event: Event): void {
    event.stopPropagation();
    if (!this.canEdit) return;
    this.commentEmployeeId   = employee.userId;
    this.commentEmployeeName = employee.fullName;
    this.commentText         = employee.managerComment ?? '';
    this.showCommentModal    = true;
    this.error               = '';
    this.cdr.detectChanges();
  }

  closeCommentModal(): void {
    this.showCommentModal = false;
    this.cdr.detectChanges();
  }

  saveComment(): void {
    if (!this.commentText.trim() || !this.planning) return;
    this.savingComment = true;
    this.error         = '';

    const authUserId = this.session.getAuthUserId();
    if (!authUserId) {
      this.error = 'Session expirée — veuillez vous reconnecter.';
      this.savingComment = false;
      this.cdr.detectChanges();
      return;
    }

    this.userService.getCurrentUser().pipe(
      switchMap((user) => {
        const dto: SavePlanningCommentDto = {
          weeklyPlanningId: this.planning!.id,
          userId:           this.commentEmployeeId,
          comment:          this.commentText.trim(),
          createdBy:        user.id,
        };
        return this.planningService.saveComment(dto);
      }),
    ).subscribe({
      next: () => {
        this.savingComment    = false;
        this.showCommentModal = false;
        this.successMsg       = 'Commentaire sauvegardé !';
        this.loadPlanning(this.planning!.id);
        this.cdr.detectChanges();
        setTimeout(() => { this.successMsg = ''; this.cdr.detectChanges(); }, 3000);
      },
      error: err => {
        this.savingComment = false;
        this.error = `Erreur : ${err.error?.message ?? 'Erreur serveur'}`;
        this.cdr.detectChanges();
      }
    });
  }

  async deleteComment(employee: EmployeePlanning, event: Event): Promise<void> {
    event.stopPropagation();
    if (!this.canEdit || !this.planning) return;
    const ok = await this.confirmService.confirm({
      title: 'Supprimer le commentaire',
      message: `Supprimer le commentaire pour ${employee.fullName} ?`,
      confirmLabel: 'Supprimer',
      variant: 'danger',
    });
    if (!ok) return;

    this.planningService.deleteComment(this.planning.id, employee.userId)
      .subscribe({
        next: () => {
          this.loadPlanning(this.planning!.id);
          this.cdr.detectChanges();
        },
        error: err => {
          this.error = `Erreur : ${err.error?.message ?? 'Erreur serveur'}`;
          this.cdr.detectChanges();
        }
      });
  }

  // ── Stats ─────────────────────────────────────────
  getShiftCount(shiftLabel: string): number {
    if (!this.planning) return 0;
    return this.planning.assignments.reduce((total, emp) =>
      total + emp.days.filter(d => d.shiftLabel === shiftLabel).length, 0);
  }

  getUniqueShiftLabels(): string[] {
    if (!this.planning) return [];
    return Object.keys(this.shiftColorMap);
  }

  // ── Navigation ────────────────────────────────────
  goBack(): void { this.goBackToWeekList(); }

  /** Retour à la liste selon la provenance (validation RH ou Planning Équipe). */
  goBackToWeekList(): void {
    const qp = this.route.snapshot.queryParamMap;
    const weekCode =
      qp.get('weekCode') ||
      this.planning?.weekCode ||
      undefined;
    const weekStartRaw = this.planning?.weekStartDate;
    const weekStart = weekStartRaw ? weekStartRaw.split('T')[0] : undefined;

    if (this.fromSource === 'equipe') {
      void this.router.navigate(['/planning/equipe']);
      return;
    }

    void this.router.navigate(['/planning/validation'], {
      queryParams: {
        ...(weekCode ? { weekCode } : {}),
        ...(weekStart ? { weekStart } : {}),
      },
    });
  }

  getStatusClass(status: string): string {
    return ({ Draft: 'st-draft', Published: 'st-published' } as any)[status] ?? '';
  }

  getStatusLabel(status: string): string {
    return ({ Draft: 'À valider', Published: 'Validé' } as any)[status] ?? status;
  }

  /** RH/Admin : correction manuelle valable sur brouillon et après validation. */
  private canEditPublishedOrDraft(status: string | null | undefined): boolean {
    return this.canValidate && (status === 'Draft' || status === 'Published');
  }
  
  getAbsenceLabel(value: string | null): string {
  // v63.3 : la cause exacte (arrêt maladie, absence…) ; « Absence » si elle n'est pas connue.
  return libelleAbsence(value);
}
getShiftNumber(label: string): string {
  // "Shift 1" → "1" | "Shift 2" → "2"
  const match = label?.match(/\d+/);
  return match ? match[0] : label;
}
  /** v64 : date ISO (yyyy-MM-dd) d'un jour de la semaine affichée. */
  private isoDateForDay(day: string): string | null {
    const start = this.planning?.weekStartDate?.slice(0, 10);
    const offset = this.days.indexOf(day);
    if (!start || offset < 0) return null;
    const [y, m, d] = start.split('-').map(Number);
    const date = new Date(Date.UTC(y, m - 1, d + offset));
    return date.toISOString().slice(0, 10);
  }

  /** v64 : jour hors contrat (avant la date d'entrée réelle, après la date de sortie) : case grisée. */
  horsContrat(emp: EmployeePlanning, day: string): string | null {
    const iso = this.isoDateForDay(day);
    if (!iso) return null;
    const entree = emp.dateEntreeContrat?.slice(0, 10);
    const sortie = emp.dateSortieContrat?.slice(0, 10);
    const fr = (v: string) => v.split('-').reverse().join('/');
    if (entree && iso < entree) return `Hors contrat : entrée le ${fr(entree)}`;
    if (sortie && iso > sortie) return `Hors contrat : sorti le ${fr(sortie)}`;
    return null;
  }

  estSousTraitant(emp: EmployeePlanning): boolean {
    return emp.typeEmploye === 'SOUS_TRAITANT';
  }

  getDateForDay(weekStartDate: string, day: string): string {
    const offsets: Record<string, number> = {
      Monday: 0, Tuesday: 1, Wednesday: 2,
      Thursday: 3, Friday: 4, Saturday: 5
    };
    const d = new Date(weekStartDate);
    d.setDate(d.getDate() + (offsets[day] ?? 0));
    return d.getDate() + '/' + (d.getMonth() + 1);
  }
}
