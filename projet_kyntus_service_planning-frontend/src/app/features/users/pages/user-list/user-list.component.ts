import { HttpErrorResponse } from '@angular/common/http';
import { messageHttpLisible } from '../../../../shared/utils/message-erreur';
import { Component, OnInit, OnDestroy, ChangeDetectorRef, ViewChild, ElementRef, inject } from '@angular/core';
import { JournalActionsService } from '../../../../core/services/journal-actions.service';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { UserService, type OrgGroupScope } from '../../services/user.service';
import { User } from '../../users-module';
import { copyTextToClipboard } from '../../../../core/lib/clipboard.util';
import { LucideIconComponent } from '../../../../shared/lucide-icon.component';
import { AlertTriangle, Award, Eye, History, KeyRound, Pencil, Search, Trash2 } from 'lucide';
import type { OrgAssignmentsOverview } from '../../../prime/services/prime-org-api.service';
import { PilotRotationHistoryModalComponent } from '../../../prime/components/pilot-rotation-history-modal.component';
import { BodyPortalDirective } from '../../../../shared/directives/body-portal.directive';
import { EmployeeDeactivateDialogComponent } from '../../components/employee-deactivate-dialog.component';
import { EmployeeHardDeleteDialogComponent } from '../../components/employee-hard-delete-dialog.component';
import { peutSupprimerDefinitivement } from '../../lib/suppression-definitive.util';
import { PlatformAccessService } from '../../../../core/platform-access/platform-access.service';
import { KyntusSessionService } from '../../../../core/session/kyntus-session.service';
import {
  enrichUserOrgPerimeter,
  orgCellLabel,
  orgDepartmentLabel,
  orgServiceIsCelluleMirror,
  type UserOrgPerimeterView,
} from '../../../../core/org/user-org-perimeter';
import { EmployeeRosterService } from '../../services/employee-roster.service';
import {
  EMPLOYEE_STATUS_SCOPES,
  EMPTY_ORG_FILTER,
  buildOrgFilterOptions,
  matchesOrgFilter,
  matchesStatusScope,
  normalizeOrgFilter,
  parseStatusScope,
  type EmployeeOrgFilter,
  type EmployeeOrgFilterOptions,
  type EmployeeStatusScope,
} from '../../lib/employee-list-filters';
import {
  contractLevelLabel,
  expertiseLevelLabel,
  matriculeDisplay,
  formatSeniorityDuration,
  seniorityReferenceDate,
  telephoneDisplay,
  userMatchesSearch,
} from '../../../../core/hr/user-hr-display.util';
import { TYPE_EMPLOYE_OPTIONS, typeEmployeCode, typeEmployeLibelle } from '../../../../core/hr/type-employe.util';
import { libelleMail } from '../../lib/mail-interne.util';
import { badgeTypeFormation } from '../../../../core/hr/type-formation.util';
import { resolveUserGuid } from '../../../../core/lib/user-guid.util';
import { KyntusConfirmService } from '../../../../shared/components/kyntus-confirm/kyntus-confirm.service';
import { KyntusToastService } from '../../../../shared/components/ui/kyntus-toast.service';
import { KyIfAdminAllowedDirective } from '../../../../shared/directives/ky-if-admin-allowed.directive';

@Component({
  selector: 'app-user-list',
  standalone: true,
  imports: [
    CommonModule,
    FormsModule,
    LucideIconComponent,
    PilotRotationHistoryModalComponent,
    BodyPortalDirective,
    EmployeeDeactivateDialogComponent,
    EmployeeHardDeleteDialogComponent,
    KyIfAdminAllowedDirective,
  ],
  templateUrl: './user-list.component.html',
  styleUrls: ['./user-list.component.css']
})
export class UserListComponent implements OnInit, OnDestroy {
  private readonly journalActions = inject(JournalActionsService);
  readonly icons = {
    warn: AlertTriangle,
    eye: Eye,
    edit: Pencil,
    trash: Trash2,
    search: Search,
    history: History,
    level: Award,
    key: KeyRound,
  };
  readonly orgCellLabel = orgCellLabel;
  readonly orgDepartmentLabel = orgDepartmentLabel;
  readonly orgServiceIsCelluleMirror = orgServiceIsCelluleMirror;
  readonly contractLevelLabel = contractLevelLabel;
  readonly expertiseLevelLabel = expertiseLevelLabel;
  readonly matriculeDisplay = matriculeDisplay;
  readonly telephoneDisplay = telephoneDisplay;
  users: User[] = [];
  filteredUsers: User[] = [];
  private perimeterByUserId = new Map<number, UserOrgPerimeterView>();
  searchTerm = '';
  /** Filtres d'organisation en cascade : libellés exacts du fichier (activité › pôle › cellule). */
  orgFilter: EmployeeOrgFilter = { ...EMPTY_ORG_FILTER };
  orgFilterOptions: EmployeeOrgFilterOptions = { activites: [], poles: [], cellules: [] };
  statusFilter: EmployeeStatusScope = 'all';
  /** v64 : filtre Type d'employé ('' = tous, SALARIE, SOUS_TRAITANT). */
  typeFilter: '' | 'SALARIE' | 'SOUS_TRAITANT' = '';
  readonly typeEmployeOptions = TYPE_EMPLOYE_OPTIONS;
  readonly statusScopes = EMPLOYEE_STATUS_SCOPES;
  exporting: EmployeeStatusScope | null = null;
  loading = false;
  error: string | null = null;

  rotationHistoryOpen = false;
  rotationHistoryEmployeeId = '';
  rotationHistoryEmployeeName = '';

  levelModalOpen = false;
  levelModalUser: User | null = null;
  levelDraft: 1 | 2 | 3 = 1;
  levelSaving = false;
  levelError = '';
  resetCredentials: { email: string; password: string; firstName?: string; lastName?: string } | null = null;
  resetCredentialRows: { email: string; password: string; firstName?: string; lastName?: string }[] = [];
  resetCredentialErrors: string[] = [];
  showResetPassword = false;
  resettingUserId: number | null = null;
  downloadingCredentialsExcel = false;

  private orgOverview: OrgAssignmentsOverview | null = null;
  groupResetOpen = false;
  groupResetScope: OrgGroupScope = 'Cellule';
  groupResetFilterPoleId = '';
  groupResetFilterCelluleId = '';
  groupResetNodeId = '';
  groupResetting = false;
  /** v131 — Mot de passe commun de première connexion (changement imposé à la connexion). */
  groupResetCommun = false;
  groupResetMotDePasse = '';

  constructor(
    private userService: UserService,
    private roster: EmployeeRosterService,
    private router: Router,
    private confirmService: KyntusConfirmService,
    private toastService: KyntusToastService,
    private cdr: ChangeDetectorRef
  ) {}

  /** v47 : une adresse provisoire s'affiche « Sans mail interne ». */
  libelleMail(email: string | null | undefined): string {
    return libelleMail(email);
  }

  ngOnInit(): void {
    this.restoreListView();
    this.loadUsers();
  }

  userPerimeter(user: User): UserOrgPerimeterView {
    return this.perimeterByUserId.get(user.id) ?? enrichUserOrgPerimeter(user, [], null, []);
  }

  loadUsers(): void {
    this.loading = true;
    this.error = null;
    this.roster.load().subscribe({
      next: ({ users, overview, perimeters }) => {
        this.users = users;
        this.orgOverview = overview;
        this.perimeterByUserId = perimeters;
        this.normalizeFilters();
        this.applySearch();
        this.loading = false;
        this.cdr.detectChanges();
      },
      error: (err) => {
        this.error = err instanceof HttpErrorResponse ? messageHttpLisible(err, 'Impossible de charger la liste des employés.') : 'Impossible de charger la liste des employés.';
        this.loading = false;
        this.cdr.detectChanges();
      },
    });
  }

  onSearch(): void {
    this.currentPage = 1;
    this.applySearch();
    this.saveListView();
    this.resetTableScroll();
  }

  onOrgFilterChange(level: keyof EmployeeOrgFilter, value: string): void {
    const next = { ...this.orgFilter, [level]: value || '' };
    // Changer l'activité vide le pôle et la cellule ; changer le pôle vide la cellule.
    if (level === 'activite') { next.pole = ''; next.cellule = ''; }
    if (level === 'pole') next.cellule = '';
    this.orgFilter = next;
    this.onFiltersChanged();
  }

  onStatusFilterChange(value: string): void {
    this.statusFilter = parseStatusScope(value);
    this.onFiltersChanged();
  }

  onTypeFilterChange(value: string): void {
    this.typeFilter = parseTypeFilter(value);
    this.onFiltersChanged();
  }

  typeCode(user: User): 'SALARIE' | 'SOUS_TRAITANT' {
    return typeEmployeCode(user.hrProfile?.typeEmploye, user.hrProfile?.numeroCarteAutoentrepreneur);
  }

  typeLibelle(user: User): string {
    return typeEmployeLibelle(user.hrProfile?.typeEmploye, user.hrProfile?.numeroCarteAutoentrepreneur);
  }

  /** Répartition Salariés / Sous-traitants de la liste filtrée (hors filtre type). */
  get typeCounts(): { salaries: number; sousTraitants: number } {
    let sousTraitants = 0;
    for (const u of this.filteredUsers) if (this.typeCode(u) === 'SOUS_TRAITANT') sousTraitants++;
    return { salaries: this.filteredUsers.length - sousTraitants, sousTraitants };
  }

  get hasActiveFilters(): boolean {
    return !!(this.orgFilter.activite || this.orgFilter.pole || this.orgFilter.cellule
      || this.statusFilter !== 'all' || this.typeFilter);
  }

  clearFilters(): void {
    this.orgFilter = { ...EMPTY_ORG_FILTER };
    this.statusFilter = 'all';
    this.typeFilter = '';
    this.onFiltersChanged();
  }

  private onFiltersChanged(): void {
    this.currentPage = 1;
    this.refreshOrgFilterOptions();
    this.applySearch();
    this.saveListView();
    this.resetTableScroll();
  }

  private applySearch(): void {
    const term = this.searchTerm.toLowerCase().trim();
    this.filteredUsers = this.users.filter((user) =>
      (!term || userMatchesSearch(user, term))
      && matchesStatusScope(user.isActive, this.statusFilter)
      && (!this.typeFilter || this.typeCode(user) === this.typeFilter)
      && matchesOrgFilter(this.userPerimeter(user), this.orgFilter));
    this.currentPage = Math.min(this.currentPage, this.totalPages);
  }

  /** Les listes ne proposent que les activités, pôles et cellules réellement présents (selon le statut choisi). */
  private refreshOrgFilterOptions(): void {
    this.orgFilterOptions = buildOrgFilterOptions(this.statusScopedPerimeters(), this.orgFilter);
  }

  private statusScopedPerimeters(): UserOrgPerimeterView[] {
    return this.users
      .filter((u) => matchesStatusScope(u.isActive, this.statusFilter))
      .map((u) => this.userPerimeter(u));
  }

  private normalizeFilters(): void {
    this.orgFilter = normalizeOrgFilter(this.orgFilter, this.statusScopedPerimeters());
    this.refreshOrgFilterOptions();
  }

  get emptyStateMessage(): string {
    if (this.searchTerm.trim()) return `Aucun employé ne correspond à « ${this.searchTerm.trim()} ».`;
    return 'Aucun employé ne correspond aux filtres choisis.';
  }

  async exportEmployees(scope: EmployeeStatusScope): Promise<void> {
    if (this.exporting) return;
    this.exporting = scope;
    try {
      const count = await this.roster.exportExcel(
        { users: this.users, overview: this.orgOverview, perimeters: this.perimeterByUserId },
        scope,
      );
      if (count === 0) this.toastService.error('Aucun employé à exporter pour ce statut.');
      else {
        this.toastService.success(`${count} employé(s) exporté(s).`);
        this.journalActions.declarerExport('Export Excel des employés', `${count} employé(s) — ${scope}`);
      }
    } catch {
      this.toastService.error("Échec de l'export Excel.");
    } finally {
      this.exporting = null;
      this.cdr.detectChanges();
    }
  }

  getAnciennete(user: User): string {
    return formatSeniorityDuration(seniorityReferenceDate(user));
  }

  // Only display preferences are persisted; never employee records or credentials.
  readonly columnChoices = [
    { key: 'organisation', label: 'Organisation' },
    { key: 'type', label: "Type d'employé" },
    { key: 'matricule', label: 'Matricule' },
    { key: 'telephone', label: 'Téléphone' },
    { key: 'embauche', label: "Date d’embauche" },
    { key: 'anciennete', label: 'Ancienneté' },
  ];
  visibleColumns = ['organisation', 'type', 'anciennete'];
  currentPage = 1;
  pageSize = 25;
  private readonly viewKey = 'kyntus.employee-list.view.v1';
  private readonly typeColumnSeenKey = 'kyntus.employee-list.type-column.v64';
  private restoredScrollTop = 0;
  private restoredScrollLeft = 0;
  private tableElement?: HTMLElement;
  private restoreFrame = 0;
  actionUser: User | null = null;
  actionTop = 0;
  actionLeft = 0;
  private actionTrigger: HTMLElement | null = null;

  @ViewChild('employeeTable') set employeeTable(ref: ElementRef<HTMLElement> | undefined) {
    this.tableElement = ref?.nativeElement;
    if (this.tableElement) {
      this.restoreFrame = requestAnimationFrame(() => {
        this.tableElement?.scrollTo(this.restoredScrollLeft, this.restoredScrollTop);
      });
    }
  }

  get totalPages(): number { return Math.max(1, Math.ceil(this.filteredUsers.length / this.pageSize)); }
  get pagedUsers(): User[] {
    const start = (this.currentPage - 1) * this.pageSize;
    return this.filteredUsers.slice(start, start + this.pageSize);
  }
  get firstItem(): number { return this.filteredUsers.length ? (this.currentPage - 1) * this.pageSize + 1 : 0; }
  get lastItem(): number { return Math.min(this.currentPage * this.pageSize, this.filteredUsers.length); }
  showColumn(key: string): boolean { return this.visibleColumns.includes(key); }
  toggleColumn(key: string): void {
    this.visibleColumns = this.showColumn(key)
      ? this.visibleColumns.filter(k => k !== key) : [...this.visibleColumns, key];
    this.saveListView();
  }
  changePage(page: number): void {
    this.currentPage = Math.max(1, Math.min(this.totalPages, page));
    this.resetTableScroll();
    this.saveListView();
  }
  changePageSize(value: number): void {
    this.pageSize = [25, 50, 100].includes(Number(value)) ? Number(value) : 25;
    this.changePage(1);
  }
  private resetTableScroll(): void {
    this.restoredScrollTop = 0;
    this.tableElement?.scrollTo({ top: 0 });
  }
  rememberScroll(event: Event): void {
    const el = event.target as HTMLElement;
    this.restoredScrollTop = el.scrollTop;
    this.restoredScrollLeft = el.scrollLeft;
  }
  private saveListView(): void {
    try {
      sessionStorage.setItem(this.viewKey, JSON.stringify({
        searchTerm: this.searchTerm, orgFilter: this.orgFilter, statusFilter: this.statusFilter,
        typeFilter: this.typeFilter,
        currentPage: this.currentPage, pageSize: this.pageSize,
        visibleColumns: this.visibleColumns, scrollTop: this.restoredScrollTop,
        scrollLeft: this.restoredScrollLeft,
      }));
    } catch { /* Storage can be disabled by the browser. */ }
  }
  private restoreListView(): void {
    try {
      const v = JSON.parse(sessionStorage.getItem(this.viewKey) || '{}');
      if (!v || typeof v !== 'object') return;
      this.searchTerm = typeof v.searchTerm === 'string' ? v.searchTerm.slice(0, 300) : '';
      const f = v.orgFilter && typeof v.orgFilter === 'object' ? v.orgFilter : {};
      const text = (x: unknown) => (typeof x === 'string' ? x.slice(0, 300) : '');
      this.orgFilter = { activite: text(f.activite), pole: text(f.pole), cellule: text(f.cellule) };
      this.statusFilter = parseStatusScope(v.statusFilter);
      this.typeFilter = parseTypeFilter(v.typeFilter);
      this.currentPage = Number.isSafeInteger(v.currentPage) && v.currentPage > 0 ? v.currentPage : 1;
      this.pageSize = [25, 50, 100].includes(v.pageSize) ? v.pageSize : 25;
      if (Array.isArray(v.visibleColumns)) {
        const vues: string[] = v.visibleColumns.filter((k: unknown): k is string => typeof k === 'string');
        // v64 : la nouvelle colonne Type s'affiche une première fois pour les vues enregistrées avant elle.
        if (!sessionStorage.getItem(this.typeColumnSeenKey) && !vues.includes('type')) vues.push('type');
        sessionStorage.setItem(this.typeColumnSeenKey, '1');
        this.visibleColumns = this.columnChoices.map(c => c.key).filter(k => vues.includes(k));
      }
      this.restoredScrollTop = Number.isFinite(v.scrollTop) ? Math.max(0, v.scrollTop) : 0;
      this.restoredScrollLeft = Number.isFinite(v.scrollLeft) ? Math.max(0, v.scrollLeft) : 0;
    } catch { /* Invalid preferences must not prevent opening the list. */ }
  }
  ngOnDestroy(): void {
    cancelAnimationFrame(this.restoreFrame);
    this.saveListView();
  }
  openActions(user: User, event: Event): void {
    event.stopPropagation();
    this.actionTrigger = event.currentTarget as HTMLElement;
    const rect = this.actionTrigger.getBoundingClientRect();
    this.actionLeft = Math.max(8, Math.min(rect.right - 264, window.innerWidth - 272));
    this.actionTop = Math.max(8, Math.min(rect.bottom + 6, window.innerHeight - 320));
    this.actionUser = user;
    this.cdr.detectChanges();
    document.getElementById('employee-actions-panel')?.querySelector<HTMLButtonElement>('button')?.focus();
  }
  closeActions(): void {
    this.actionUser = null;
    this.actionTrigger?.focus();
  }
  actionKeydown(event: KeyboardEvent): void {
    if (event.key === 'Escape') { event.preventDefault(); this.closeActions(); return; }
    if (event.key !== 'Tab') return;
    const buttons = Array.from((event.currentTarget as HTMLElement).querySelectorAll<HTMLButtonElement>('button:not(:disabled)'));
    const first = buttons[0], last = buttons[buttons.length - 1];
    if (event.shiftKey && document.activeElement === first) { event.preventDefault(); last?.focus(); }
    else if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first?.focus(); }
  }
  runAction(action: 'level' | 'history' | 'reset' | 'deactivate' | 'reactivate' | 'hard-delete', user: User): void {
    this.closeActions();
    if (action === 'level') this.openLevelModal(user);
    else if (action === 'history') this.openPilotRotationHistory(user);
    else if (action === 'reset') void this.resetPassword(user);
    else if (action === 'deactivate') this.deactivateTarget = user;
    else if (action === 'hard-delete') { this.hardDeleteErreur = null; this.hardDeleteTarget = user; }
    else void this.reactivateUser(user);
  }

  private readonly platformAccess = inject(PlatformAccessService);
  private readonly session = inject(KyntusSessionService);

  /** v67 — « Supprimer définitivement » : Admin et RH, droit « Utilisateurs › Supprimer ». */
  peutSupprimerDefinitivement(): boolean {
    return peutSupprimerDefinitivement(this.session.getRole(), this.platformAccess.canDelete('admin.users'));
  }

  /** v67 — Compte en cours de suppression définitive (boîte de confirmation ouverte). */
  hardDeleteTarget: User | null = null;
  hardDeleting = false;
  hardDeleteErreur: string | null = null;

  confirmHardDelete(confirmation: string): void {
    const user = this.hardDeleteTarget;
    if (!user || this.hardDeleting) return;
    this.hardDeleting = true;
    this.hardDeleteErreur = null;
    this.userService.supprimerDefinitivement(user.id, confirmation).subscribe({
      next: () => {
        this.hardDeleting = false;
        this.hardDeleteTarget = null;
        this.toastService.success(`${user.lastName} ${user.firstName} : compte supprimé définitivement.`);
        this.loadUsers();
      },
      error: (err) => {
        this.hardDeleting = false;
        // Le message (données à conserver, refus…) reste dans la boîte : la personne choisit ensuite.
        this.hardDeleteErreur = err?.error?.message ?? 'Suppression impossible.';
        this.cdr.detectChanges();
      },
    });
  }

  goimport(): void { this.router.navigate(['/import']); }
  /** v63 — Mise à jour des fiches depuis le fichier RH de référence / fiches incomplètes. */
  ouvrirFichesReference(onglet?: 'incompletes' | 'historique'): void {
    this.router.navigate(['/users/fiches-reference'], onglet ? { queryParams: { onglet } } : {});
  }
  viewUser(id: number): void { this.router.navigate(['/users', id]); }
  editUser(id: number): void { this.router.navigate(['/users', 'edit', id]); }
  createUser(): void { this.router.navigate(['/users/create']); }

  openPilotRotationHistory(user: User, event?: Event): void {
    event?.stopPropagation();
    const guid = resolveUserGuid(user);
    if (!guid) {
      this.toastService.error('Identifiant employé (GUID) introuvable — historique indisponible.');
      return;
    }
    this.rotationHistoryEmployeeId = guid;
    this.rotationHistoryEmployeeName = `${user.firstName ?? ''} ${user.lastName ?? ''}`.trim();
    this.rotationHistoryOpen = true;
  }

  closePilotRotationHistory(): void {
    this.rotationHistoryOpen = false;
    this.rotationHistoryEmployeeId = '';
    this.rotationHistoryEmployeeName = '';
  }

  openLevelModal(user: User, event?: Event): void {
    event?.stopPropagation();
    this.levelModalUser = user;
    this.levelDraft = (user.level === 2 || user.level === 3 ? user.level : 1) as 1 | 2 | 3;
    this.levelError = '';
    this.levelModalOpen = true;
  }

  closeLevelModal(): void {
    this.levelModalOpen = false;
    this.levelModalUser = null;
    this.levelError = '';
  }

  saveContractLevel(): void {
    if (!this.levelModalUser) return;
    this.levelSaving = true;
    this.levelError = '';
    this.userService.patchContractualLevel(this.levelModalUser.id, this.levelDraft).subscribe({
      next: (updated) => {
        this.users = this.users.map((u) =>
          u.id === updated.id ? { ...u, level: updated.level } : u,
        );
        this.applySearch();
        this.levelSaving = false;
        this.closeLevelModal();
        this.cdr.detectChanges();
      },
      error: (err) => {
        this.levelSaving = false;
        this.levelError = err?.error?.message ?? 'Échec de la mise à jour du niveau.';
        this.cdr.detectChanges();
      },
    });
  }

  /** Collaborateur en cours de désactivation (boîte de dialogue ouverte). */
  deactivateTarget: User | null = null;
  deactivating = false;

  confirmDeactivate(dateSortie: string): void {
    const user = this.deactivateTarget;
    if (!user || this.deactivating) return;
    this.deactivating = true;
    this.userService.deactivateUser(user.id, dateSortie).subscribe({
      next: () => {
        this.deactivating = false;
        this.deactivateTarget = null;
        this.toastService.success(`${user.lastName} ${user.firstName} est désactivé(e). Son historique est conservé.`);
        this.loadUsers();
      },
      error: (err) => {
        this.deactivating = false;
        this.toastService.error(err?.error?.message ?? 'Désactivation impossible.');
        this.cdr.detectChanges();
      },
    });
  }

  async reactivateUser(user: User): Promise<void> {
    const ok = await this.confirmService.confirm({
      title: 'Réactiver le collaborateur',
      message: `Réactiver ${user.lastName} ${user.firstName} ? Il pourra de nouveau se connecter ; pensez à vérifier son affectation.`,
      confirmLabel: 'Réactiver',
    });
    if (!ok) return;
    this.userService.reactivateUser(user.id).subscribe({
      next: () => {
        this.toastService.success(`${user.lastName} ${user.firstName} est réactivé(e).`);
        this.loadUsers();
      },
      error: (err) => this.toastService.error(err?.error?.message ?? 'Réactivation impossible.'),
    });
  }

  async resetPassword(user: User, event?: Event): Promise<void> {
    event?.stopPropagation();
    if (this.resettingUserId != null) return;
    const ok = await this.confirmService.confirm({
      title: 'Réinitialiser le mot de passe',
      message: `Réinitialiser le mot de passe de ${user.email} ?`,
      confirmLabel: 'Réinitialiser',
    });
    if (!ok) return;
    this.resettingUserId = user.id;
    this.userService.resetPassword(user.id).subscribe({
      next: (result) => {
        this.resetCredentials = {
          email: result.email,
          password: result.temporaryPassword,
          firstName: result.firstName ?? user.firstName,
          lastName: result.lastName ?? user.lastName,
        };
        this.resetCredentialRows = [this.resetCredentials];
        this.resetCredentialErrors = [];
        this.showResetPassword = true;
        this.resettingUserId = null;
        // v38 : ce qui empêchait la connexion et a été corrigé (compte réactivé, e-mail, verrouillage).
        if (result.corrections?.length) this.toastService.info(`Compte de connexion corrigé : ${result.corrections.join(' ')}`, 9000);
        this.cdr.detectChanges();
      },
      error: (err) => {
        this.resettingUserId = null;
        this.toastService.error(err?.error?.message ?? 'Échec de la réinitialisation.');
        this.cdr.detectChanges();
      },
    });
  }

  closeResetCredentials(): void {
    this.resetCredentials = null;
    this.resetCredentialRows = [];
    this.resetCredentialErrors = [];
    this.showResetPassword = false;
  }

  async copyResetPassword(): Promise<void> {
    if (!this.resetCredentials?.password) return;
    try {
      await copyTextToClipboard(this.resetCredentials.password);
    } catch (err) {
      console.error('copyResetPassword', err);
      this.toastService.error('Impossible de copier le mot de passe.');
    }
  }

  openGroupReset(): void {
    this.groupResetOpen = true;
    this.groupResetScope = 'Cellule';
    this.groupResetFilterPoleId = '';
    this.groupResetFilterCelluleId = '';
    this.groupResetNodeId = '';
    this.groupResetCommun = false;
    this.groupResetMotDePasse = '';
  }

  closeGroupReset(): void {
    if (this.groupResetting) return;
    this.groupResetOpen = false;
    this.groupResetMotDePasse = '';
  }

  onGroupResetScopeChange(scope: OrgGroupScope): void {
    this.groupResetScope = scope;
    this.groupResetNodeId = '';
    if (scope === 'Pole') {
      this.groupResetFilterCelluleId = '';
    }
  }

  onGroupResetPoleFilterChange(): void {
    this.groupResetFilterCelluleId = '';
    this.groupResetNodeId = '';
  }

  onGroupResetCelluleFilterChange(): void {
    this.groupResetNodeId = '';
  }

  groupResetPoles(): { id: string; name: string }[] {
    return this.orgOverview?.etages ?? [];
  }

  groupResetCellules(): { id: string; name: string; etageId: string }[] {
    const all = this.orgOverview?.services ?? [];
    if (!this.groupResetFilterPoleId) return all;
    return all.filter((c) => c.etageId === this.groupResetFilterPoleId);
  }

  groupResetServices(): { id: string; name: string; serviceId: string }[] {
    const all = this.orgOverview?.sousServices ?? [];
    if (this.groupResetFilterCelluleId) {
      return all.filter((s) => s.serviceId === this.groupResetFilterCelluleId);
    }
    if (this.groupResetFilterPoleId) {
      const celluleIds = new Set(
        (this.orgOverview?.services ?? [])
          .filter((c) => c.etageId === this.groupResetFilterPoleId)
          .map((c) => c.id),
      );
      return all.filter((s) => celluleIds.has(s.serviceId));
    }
    return all;
  }

  groupResetNodeOptions(): { id: string; label: string }[] {
    if (this.groupResetScope === 'Pole') {
      return this.groupResetPoles().map((p) => ({ id: p.id, label: p.name }));
    }
    if (this.groupResetScope === 'Cellule') {
      const poles = new Map(this.groupResetPoles().map((p) => [p.id, p.name]));
      return this.groupResetCellules().map((c) => ({
        id: c.id,
        label: poles.get(c.etageId) ? `${c.name} — ${poles.get(c.etageId)}` : c.name,
      }));
    }
    const cellules = new Map((this.orgOverview?.services ?? []).map((s) => [s.id, s.name]));
    return this.groupResetServices().map((s) => ({
      id: s.id,
      label: cellules.get(s.serviceId) ? `${s.name} — ${cellules.get(s.serviceId)}` : s.name,
    }));
  }

  groupResetNodeLabel(): string {
    return this.groupResetNodeOptions().find((n) => n.id === this.groupResetNodeId)?.label ?? '';
  }

  groupResetScopeLabel(): string {
    if (this.groupResetScope === 'Pole') return 'pôle';
    if (this.groupResetScope === 'Cellule') return 'cellule';
    return 'service';
  }

  groupEmployeeGuids(): string[] {
    const nodeId = this.groupResetNodeId;
    if (!nodeId) return [];
    return (this.orgOverview?.employees ?? [])
      .filter((e) => {
        if (this.groupResetScope === 'Pole') return e.poleId === nodeId;
        if (this.groupResetScope === 'Cellule') return e.celluleId === nodeId;
        return e.serviceId === nodeId;
      })
      .map((e) => e.id)
      .filter(Boolean);
  }

  groupResetPreviewUsers(): User[] {
    const guids = new Set(this.groupEmployeeGuids());
    return this.users.filter((u) => {
      if (u.isActive === false) return false;
      if ((u.roleName ?? '').toLowerCase() === 'admin') return false;
      const guid = resolveUserGuid(u);
      return !!guid && guids.has(guid);
    });
  }

  groupResetPreviewCount(): number {
    return this.groupResetPreviewUsers().length;
  }

  groupResetDirectoryCount(): number {
    return this.groupEmployeeGuids().length;
  }

  orgOverviewHasNodes(): boolean {
    const overview = this.orgOverview;
    if (!overview) return false;
    return !!(overview.etages?.length || overview.services?.length || overview.sousServices?.length);
  }

  async confirmGroupReset(): Promise<void> {
    if (!this.groupResetNodeId || this.groupResetting) return;
    const count = this.groupResetPreviewCount();
    const node = this.groupResetNodeLabel();
    const commun = this.groupResetCommun && this.groupResetMotDePasse.trim().length >= 12;
    const ok = await this.confirmService.confirm({
      title: commun ? 'Mot de passe commun de première connexion' : 'Régénérer les mots de passe du groupe',
      message: commun
        ? `Donner le mot de passe commun à ${count} employé(s) du ${this.groupResetScopeLabel()} « ${node} » ? Leurs mots de passe actuels cesseront de fonctionner ; à leur connexion (e-mail + mot de passe commun), chacun devra choisir son propre mot de passe. Les comptes Administrateur sont exclus.`
        : count
        ? `Régénérer les mots de passe de ${count} employé(s) du ${this.groupResetScopeLabel()} « ${node} » ? Les mots de passe actuels cesseront de fonctionner immédiatement. Les comptes Administrateur sont exclus.`
        : `Aucun compte Planning visible pour le ${this.groupResetScopeLabel()} « ${node} ». Lancer quand même la régénération côté serveur ?`,
      confirmLabel: 'Régénérer',
      variant: 'danger',
    });
    if (!ok) return;

    this.groupResetting = true;
    this.userService.resetPasswordsByGroup({
      scope: this.groupResetScope,
      nodeId: this.groupResetNodeId,
      employeeGuids: this.groupEmployeeGuids(),
      ...(commun ? { motDePasseCommun: this.groupResetMotDePasse.trim() } : {}),
    }).subscribe({
      next: (result) => {
        this.groupResetting = false;
        this.groupResetOpen = false;
        this.groupResetMotDePasse = '';
        if (commun) {
          // v131 — Rien à afficher ni à télécharger : le mot de passe commun est connu de l'Admin / RH.
          this.resetCredentialErrors = result.errors ?? [];
          if (result.resetCount > 0)
            this.toastService.success(`${result.resetCount} compte(s) : mot de passe commun appliqué, changement imposé à la connexion${result.failedCount ? `, ${result.failedCount} échec(s)` : ''}.`);
          else
            this.toastService.error(result.failedCount ? `Aucun compte mis à jour (${result.failedCount} échec(s)) : ${(result.errors ?? []).slice(0, 2).join(' ; ')}` : 'Aucun employé actif trouvé dans ce groupe.');
          this.cdr.detectChanges();
          return;
        }
        this.resetCredentialRows = (result.items ?? []).map((item) => ({
          email: item.email,
          password: item.temporaryPassword,
          firstName: item.firstName,
          lastName: item.lastName,
        }));
        this.resetCredentialErrors = result.errors ?? [];
        this.resetCredentials = this.resetCredentialRows.length === 1 ? this.resetCredentialRows[0] : null;
        this.showResetPassword = this.resetCredentialRows.length <= 1;
        if (result.resetCount > 0) {
          this.toastService.success(
            `${result.resetCount} mot(s) de passe régénéré(s)${result.failedCount ? `, ${result.failedCount} échec(s)` : ''}.`,
          );
        } else if (result.failedCount > 0) {
          this.toastService.error(`Aucun mot de passe régénéré (${result.failedCount} échec(s)).`);
        } else {
          this.toastService.error('Aucun employé actif trouvé dans ce groupe.');
        }
        this.cdr.detectChanges();
      },
      error: (err) => {
        this.groupResetting = false;
        this.toastService.error(err?.error?.message ?? 'Échec de la régénération par groupe.');
        this.cdr.detectChanges();
      },
    });
  }

  async downloadResetCredentialsExcel(): Promise<void> {
    if (!this.resetCredentialRows.length || this.downloadingCredentialsExcel) return;
    this.downloadingCredentialsExcel = true;
    try {
      const { downloadCredentialsExcel } = await import('../../../../core/lib/credentials-excel.util');
      await downloadCredentialsExcel(
        this.resetCredentialRows,
        {
          fileNamePrefix: this.resetCredentialRows.length > 1
            ? 'identifiants-mykyntus-reinit-groupe'
            : 'identifiants-mykyntus-reinit',
        },
      );
    } catch {
      this.toastService.error('Échec du téléchargement Excel.');
    } finally {
      this.downloadingCredentialsExcel = false;
      this.cdr.detectChanges();
    }
  }

  lifecycleBadge(user: User): { phase: string; label: string } | null {
    const ls = user.lifecycleStatus;
    // « Inactif » est déjà affiché par le statut : pas de second badge identique.
    if (ls && ls.phase && ls.phase !== 'active' && !(ls.phase === 'inactive' && user.isActive === false)) {
      return { phase: ls.phase, label: ls.label };
    }
    if (user.hrProfile?.enFormation) {
      // v48 : le type de formation (contractuel / non contractuel) apparaît dans le badge.
      return { phase: 'onboarding_formation', label: badgeTypeFormation(user.hrProfile.typeFormation) };
    }
    return null;
  }
}

function parseTypeFilter(value: unknown): '' | 'SALARIE' | 'SOUS_TRAITANT' {
  return value === 'SALARIE' || value === 'SOUS_TRAITANT' ? value : '';
}
