import { Component, OnInit, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { KyntusPageHeaderComponent } from '../../../../shared/components/ui/kyntus-page-header.component';
import { PlanningService } from '../../services/planning.service';
import { KyntusSessionService } from '../../../../core/session/kyntus-session.service';
import { KyntusRoleNames } from '../../../../core/org/kyntus-role-names';
import { KyntusConfirmService } from '../../../../shared/components/kyntus-confirm/kyntus-confirm.service';
import { formatWeekLabel, toApiWeekCode, buildWeekSelectOptions, REQUEST_PERIOD_OPTIONS, type RequestFilterPeriod, type WeekSelectOption } from '../../utils/week-code.util';
import { PlatformAccessService } from '../../../../core/platform-access/platform-access.service';

function apiMessage(err: unknown): string {
  const e = err as { error?: { message?: string } | string; message?: string };
  if (typeof e?.error === 'string' && e.error.trim()) return e.error;
  if (e?.error && typeof e.error === 'object' && e.error.message) return e.error.message;
  if (typeof e?.message === 'string' && e.message.trim()) return e.message;
  return '';
}

@Component({
  selector: 'app-planning-exceptional-requests',
  standalone: true,
  imports: [CommonModule, FormsModule, KyntusPageHeaderComponent],
  templateUrl: './planning-exceptional-requests.component.html',
  styleUrls: ['./planning-exceptional-requests.component.css'],
})
export class PlanningExceptionalRequestsComponent implements OnInit {
  /** v72 — Droits « Accès par rôle / par compte » : une action n'apparaît que si le serveur l'accepte. */
  readonly droits = inject(PlatformAccessService);
  requests: any[] = [];
  loading = false;
  error = '';
  toast = '';
  filterStatus = 'Pending';
  filterWeek = '';
  filterPeriod: RequestFilterPeriod = 'thisMonth';
  readonly periodOptions = REQUEST_PERIOD_OPTIONS;
  readonly weekOptions: WeekSelectOption[] = buildWeekSelectOptions(20, 4);
  authUserId = 0;
  rejectId: number | null = null;
  rejectReason = '';

  isAdmin = false;
  isRh = false;
  canSupervisorAct = false;
  /** v150 — Superviseur, RP (chef de projet), Manager ou Admin : leur validation est définitive (sans RH). */
  valideSansRh = false;
  canRhAct = false;

  readonly formatWeekLabel = formatWeekLabel;

  get recapTotal(): number {
    return this.requests.length;
  }

  get recapPending(): number {
    return this.requests.filter((r) => {
      const s = String(r?.status ?? r?.Status ?? '');
      return s === 'PendingSupervisor' || s === 'PendingRh' || s === 'Pending';
    }).length;
  }

  get recapApproved(): number {
    return this.requests.filter((r) => String(r?.status ?? r?.Status) === 'Approved').length;
  }

  get recapRejected(): number {
    return this.requests.filter((r) => String(r?.status ?? r?.Status) === 'Rejected').length;
  }

  get filterScopeLabel(): string {
    if (this.filterWeek) return formatWeekLabel(this.filterWeek);
    return this.periodOptions.find((o) => o.value === this.filterPeriod)?.label ?? 'Tout';
  }

  constructor(
    private planning: PlanningService,
    private session: KyntusSessionService,
    private cdr: ChangeDetectorRef,
    private router: Router,
    private confirmService: KyntusConfirmService,
  ) {}

  ngOnInit(): void {
    void this.droits.ensureLoaded();
    const role = this.session.getRole() ?? '';
    const allowed =
      role === KyntusRoleNames.Admin ||
      role === KyntusRoleNames.RH ||
      role === KyntusRoleNames.Superviseur ||
      role === 'Manager' ||
      role === KyntusRoleNames.ReferentTechnique ||
      role === KyntusRoleNames.Coach ||
      role === KyntusRoleNames.ChefDeProjet ||
      role === KyntusRoleNames.Rp;

    if (!allowed) {
      void this.router.navigate(['/mes-plannings']);
      return;
    }

    this.isAdmin = role === KyntusRoleNames.Admin;
    this.isRh = role === KyntusRoleNames.RH;
    this.canRhAct = this.isAdmin || this.isRh;
    this.canSupervisorAct =
      this.isAdmin ||
      (!this.isRh &&
        (role === KyntusRoleNames.Superviseur ||
          role === 'Manager' ||
          role === KyntusRoleNames.ReferentTechnique ||
          role === KyntusRoleNames.ChefDeProjet ||
          role === KyntusRoleNames.Coach ||
          role === KyntusRoleNames.Rp));

    this.valideSansRh =
      this.isAdmin ||
      role === KyntusRoleNames.Superviseur ||
      role === 'Manager' ||
      role === KyntusRoleNames.ChefDeProjet ||
      role === KyntusRoleNames.Rp;

    if (this.isRh && !this.isAdmin) {
      this.filterStatus = 'Pending';
    } else if (this.valideSansRh && !this.isAdmin) {
      // v150 : le superviseur / RP traite aussi les demandes « en attente RH » de son périmètre.
      this.filterStatus = 'Pending';
    } else if (this.canSupervisorAct && !this.isAdmin) {
      this.filterStatus = 'PendingSupervisor';
    }

    this.authUserId = this.session.getAuthUserId() ?? 0;
    this.reload();
  }

  onPeriodChange(): void {
    this.filterWeek = '';
    this.reload();
  }

  onWeekChange(): void {
    this.reload();
  }

  reload(): void {
    this.loading = true;
    this.error = '';
    const weekApi = this.filterWeek ? toApiWeekCode(this.filterWeek) : undefined;
    const period = weekApi ? undefined : this.filterPeriod;
    this.planning
      .getExceptionalRequests(
        this.filterStatus || undefined,
        weekApi || undefined,
        this.authUserId,
        undefined,
        period,
      )
      .subscribe({
        next: (list) => {
          this.requests = list ?? [];
          this.loading = false;
          this.cdr.detectChanges();
        },
        error: () => {
          this.loading = false;
          this.error = 'Impossible de charger les demandes exceptionnelles.';
          this.cdr.detectChanges();
        },
      });
  }

  canSupervisorApprove(r: any): boolean {
    const s = r?.status ?? r?.Status;
    // v150 : superviseur / RP : aussi une demande « en attente RH » (validation définitive). Les RH et l'Admin
    // gardent leurs boutons RH pour ce statut.
    const enAttente = s === 'PendingSupervisor' || (s === 'PendingRh' && this.valideSansRh && !this.canRhAct);
    return this.canSupervisorAct && enAttente && this.droits.autorise('planning.exceptional-requests', 'Act');
  }

  /** v150 — Date et heure de dépôt de la demande. */
  dateDemande(r: any): string | null {
    return r?.createdAt ?? r?.CreatedAt ?? null;
  }

  canRhApprove(r: any): boolean {
    return this.rhPeutTrancher(r) && this.droits.autorise('planning.exceptional-requests', 'Act');
  }

  /** v72 — Refus RH : droit « Valider » de la rubrique (contrôlé par le serveur). */
  canRhReject(r: any): boolean {
    return this.rhPeutTrancher(r) && this.droits.autorise('planning.exceptional-requests', 'Validate');
  }

  /** v218 — RH tranche aussi une demande « en attente superviseur » (l'Admin a déjà les boutons du superviseur). */
  private rhPeutTrancher(r: any): boolean {
    const s = r?.status ?? r?.Status;
    return this.canRhAct && (s === 'PendingRh' || (s === 'PendingSupervisor' && !this.canSupervisorAct));
  }

  statusLabel(status: string): string {
    switch (status) {
      case 'PendingSupervisor':
        return 'En attente superviseur';
      case 'PendingRh':
        return 'En attente RH';
      case 'Approved':
        return 'Approuvée';
      case 'Rejected':
        return 'Refusée';
      case 'Cancelled':
        return 'Annulée';
      default:
        return status;
    }
  }

  async supervisorApprove(id: number): Promise<void> {
    const ok = await this.confirmService.confirm({
      title: this.valideSansRh ? 'Valider la demande' : 'Valider (référent)',
      message: this.valideSansRh
        ? 'Valider définitivement cette demande ? Le shift sera imposé à la génération du planning (sans attendre RH).'
        : 'Envoyer cette demande à RH pour validation finale ?',
      confirmLabel: 'Valider',
      cancelLabel: 'Annuler',
      variant: 'default',
    });
    if (!ok) return;
    this.planning.supervisorApproveExceptionalRequest(id, this.authUserId).subscribe({
      next: () => {
        this.toast = this.valideSansRh ? 'Demande approuvée.' : 'Transmise à RH.';
        this.reload();
      },
      error: (err) => {
        this.toast = apiMessage(err) || 'Validation impossible.';
        this.cdr.detectChanges();
      },
    });
  }

  async rhApprove(id: number): Promise<void> {
    const ok = await this.confirmService.confirm({
      title: 'Approuver (RH)',
      message: 'Approuver cette demande ? Le shift sera imposé à la génération.',
      confirmLabel: 'Approuver',
      cancelLabel: 'Annuler',
      variant: 'default',
    });
    if (!ok) return;
    this.planning.rhApproveExceptionalRequest(id, this.authUserId).subscribe({
      next: () => {
        this.toast = 'Demande approuvée.';
        this.reload();
      },
      error: (err) => {
        this.toast = apiMessage(err) || 'Approbation impossible.';
        this.cdr.detectChanges();
      },
    });
  }

  openReject(id: number): void {
    this.rejectId = id;
    this.rejectReason = '';
  }

  closeReject(): void {
    this.rejectId = null;
    this.rejectReason = '';
  }

  async confirmReject(): Promise<void> {
    if (this.rejectId == null) return;
    if (!this.rejectReason.trim()) {
      this.toast = 'Motif de refus obligatoire.';
      return;
    }
    const id = this.rejectId;
    const row = this.requests.find((r) => r.id === id || r.Id === id);
    const status = String(row?.status ?? row?.Status ?? '');

    // v150 : un superviseur / RP refuse aussi une demande « en attente RH » (circuit superviseur).
    const call =
      this.rhPeutTrancher(row)
        ? this.planning.rhRejectExceptionalRequest(id, this.authUserId, this.rejectReason.trim())
        : this.planning.supervisorRejectExceptionalRequest(id, this.authUserId, this.rejectReason.trim());

    call.subscribe({
      next: () => {
        this.closeReject();
        this.toast = 'Demande refusée.';
        this.reload();
      },
      error: (err) => {
        this.toast = apiMessage(err) || 'Refus impossible.';
        this.cdr.detectChanges();
      },
    });
  }

  downloadJustification(id: number): void {
    this.planning.downloadExceptionalJustification(id, this.authUserId).subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `justificatif-${id}`;
        a.click();
        URL.revokeObjectURL(url);
      },
      error: (err) => {
        this.toast = apiMessage(err) || 'Téléchargement impossible.';
        this.cdr.detectChanges();
      },
    });
  }
}
