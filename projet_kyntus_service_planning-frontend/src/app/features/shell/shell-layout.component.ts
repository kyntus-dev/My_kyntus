import { Component, DestroyRef, OnDestroy, OnInit, ViewEncapsulation, inject, ElementRef, ViewChild, HostListener, computed, effect, signal, NgZone } from '@angular/core';
import { KyntusRoleWatchService } from '../../core/session/kyntus-role-watch.service';
import { libelleRole } from '../../core/org/role-libelle';

import { CommonModule } from '@angular/common';

import { RouterModule, Router, NavigationEnd } from '@angular/router';

import { DomSanitizer, SafeHtml } from '@angular/platform-browser';

import { filter } from 'rxjs/operators';
import { Bell, Briefcase, CircleHelp, KeyRound, LifeBuoy, Moon, Settings, Sun, UserRound } from 'lucide';

import { Microservice, MenuItem } from '../../core/navigation/microservices.config';
import { compteurModule, grouperParRubrique, type MenuRubrique } from '../../core/navigation/menu-rubriques';
import { AccueilHistoriqueService } from '../../core/dashboard/accueil-historique.service';
import { appliquerCompteurs, filBarreHaut, pageCourante } from '../../core/dashboard/accueil-historique.util';
import { NavigationMenuService } from '../../core/navigation/navigation-menu.service';
import { HeureSortieAccessService } from '../../core/services/heure-sortie-access.service';
import { PlanningManuelAccessService } from '../../core/services/planning-manuel.service';
import { WorkspaceHatService } from '../../core/navigation/workspace-hat.service';
import {
  landingForHat,
} from '../../core/navigation/workspace-hat.util';
import { DepartmentContextService } from '../../features/prime/services/allowance-api.service';
import { AllowanceInboxBadgeService } from '../../features/prime/services/allowance-inbox-badge.service';

import { NavigationActionsService } from '../../core/navigation/navigation-actions.service';

import { AuthService } from '../../core/services/auth.service';
import { UserService } from '../users/services/user.service';
import { personInitials } from '../../core/session/person-display-name.util';
import { KyntusThemeService } from '../../core/theme/kyntus-theme.service';
import { KyNotificationCartesComponent } from '../../shared/shell-controls/notification-cartes.component';
import { LucideIconComponent } from '../../shared/lucide-icon.component';
import { GlobalSearchComponent } from './components/global-search.component';
import { CommandPaletteComponent } from './components/command-palette.component';
import { KyntusPaletteService } from '../../core/navigation/kyntus-palette.service';
import { KyntusDensiteService } from '../../core/theme/kyntus-densite.service';
import { KyntusListesService } from '../../core/ui/kyntus-listes.service';
import { ShellNotificationBadgeComponent } from '../../shared/shell-controls/notification-badge.component';
import { ShellNotificationDropdownComponent } from '../../shared/shell-controls/notification-dropdown.component';
import { ShellSettingsPanelComponent } from '../../shared/shell-controls/settings-panel.component';
import { KyntusNotificationHubService } from '../../core/notifications/kyntus-notification-hub.service';
import { KyntusNotificationInitService } from '../../core/notifications/kyntus-notification-init.service';
import { redirectToAuthLogin } from '../../core/session/kyntus-auth-refresh.service';
import { KyntusShellUiService } from '../../core/notifications/kyntus-shell-ui.service';

import { PrimeNavRequestService } from '../prime/services/prime-nav-request.service';

import { PrimeSectionService } from '../prime/state/prime-section.service';

import { KyntusSessionService } from '../../core/session/kyntus-session.service';
import { mapJwtRoleToPrimeRole } from '../../core/session/kyntus-role-ui.config';
import type { Role as PrimeRole } from '../prime/models';

import { ParrainageNavService } from '../parrainage/state/parrainage-nav.service';

import { ParrainageRoleService } from '../parrainage/state/parrainage-role.service';

import { AuditSectionService } from '../parrainage/state/audit-section.service';

import { isProjectLeadRole } from '../prime/lib/projectLeadRole';
import { isOrganisationMenuEntryActive } from '../../core/navigation/organisation-nav';

import { DocumentationNavigationService } from '../documentation/services/documentation-navigation.service';

import { AuditInterfaceNavService } from '../documentation/services/audit-interface-nav.service';
import { PlatformAccessService } from '../../core/platform-access/platform-access.service';
import { AppGuideService } from '../../core/help/app-guide.service';
import { APP_GUIDE_ROUTE } from '../../core/navigation/microservices.config';
import { KyHaloDirective } from '../../shared/directives/ky-halo.directive';



@Component({

  selector: 'app-shell-layout',

  standalone: true,

  imports: [
    CommonModule,
    RouterModule,
    LucideIconComponent,
    GlobalSearchComponent,
    CommandPaletteComponent,
    ShellNotificationBadgeComponent,
    ShellNotificationDropdownComponent,
    ShellSettingsPanelComponent,
    KyNotificationCartesComponent,
    KyHaloDirective,
  ],

  templateUrl: './shell-layout.component.html',

  styleUrls: ['./shell-layout.component.css'],

  encapsulation: ViewEncapsulation.None,

})

export class ShellLayoutComponent implements OnInit, OnDestroy {

  private readonly router = inject(Router);
  private readonly zoneHorloge = inject(NgZone);

  private readonly auth = inject(AuthService);
  private readonly users = inject(UserService);

  private readonly sanitizer = inject(DomSanitizer);

  private readonly menuService = inject(NavigationMenuService);
  private readonly heureSortieAccess = inject(HeureSortieAccessService);
  /** v131 — Entrée « Planning Facturation » : visible si une équipe à planning manuel est ouverte. */
  private readonly planningManuelAccess = inject(PlanningManuelAccessService);

  private readonly deptContext = inject(DepartmentContextService);

  private readonly inboxBadge = inject(AllowanceInboxBadgeService);

  private readonly navActions = inject(NavigationActionsService);

  private readonly primeNav = inject(PrimeNavRequestService);

  private readonly primeSection = inject(PrimeSectionService);

  private readonly session = inject(KyntusSessionService);
  private readonly roleWatch = inject(KyntusRoleWatchService);
  private readonly destroyRef = inject(DestroyRef);

  private readonly parrainageNav = inject(ParrainageNavService);

  private readonly parrainageRole = inject(ParrainageRoleService);

  private readonly parrainageAudit = inject(AuditSectionService);

  private readonly docNav = inject(DocumentationNavigationService);

  private readonly docAuditNav = inject(AuditInterfaceNavService);

  readonly theme = inject(KyntusThemeService);
  /** v82 — palette de commandes (Ctrl K) et densité d'affichage (appliquée dès le chargement du shell). */
  readonly palette = inject(KyntusPaletteService);
  readonly densite = inject(KyntusDensiteService);
  /** v84 — barre de traitement (filtres par statut, recherche, compteur) sur les listes de toutes les pages. */
  private readonly listes = inject(KyntusListesService);
  readonly notifHub = inject(KyntusNotificationHubService);
  readonly notifInit = inject(KyntusNotificationInitService);
  readonly shellUi = inject(KyntusShellUiService);
  readonly workspace = inject(WorkspaceHatService);
  private readonly platformAccess = inject(PlatformAccessService);
  private readonly appGuides = inject(AppGuideService);

  readonly icons = {
    bell: Bell,
    help: CircleHelp,
    // v68 : icônes propres à « Assistance » et « Mon mot de passe ».
    assistance: LifeBuoy,
    motDePasse: KeyRound,
    settings: Settings,
    moon: Moon,
    sun: Sun,
    user: UserRound,
    briefcase: Briefcase,
  };

  currentUser: any = null;

  role = '';
  readonly libelleRole = libelleRole;
  /** v60 — Compte Super Admin (bandeau utilisateur). */
  readonly estSuperAdmin = this.platformAccess.superAdmin;

  sidebarOpen = false;
  sidebarCollapsed = false;
  logoError = false;

  get logoSrc(): string {
    return this.theme.theme() === 'dark'
      ? '/assets/brand/logo-mode-sombre.png?v=icon3'
      : '/assets/brand/logo-mode-claire.png?v=icon3';
  }

  moduleContentClass = signal('');



  readonly homeIcon =
    // v68 : même style que les icônes des modules.
    '<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M3 10.5 12 3l9 7.5"/><path d="M5 9.5V21h14V9.5"/><path d="M10 21v-6h4v6"/></svg>';



  readonly groups = signal<Microservice[]>([]);

  readonly openGroups = signal(new Set<string>());

  /** v68 — Modules rangés par rubriques (Pilotage, Collaborateurs, Temps et paie…). */
  // ── v87 : compteurs du menu (actions en attente de l'accueil) et fil « page · date · heure » ──
  private readonly accueilHistorique = inject(AccueilHistoriqueService);
  private readonly urlCourante = signal('/');
  private readonly maintenant = signal(new Date());
  private horloge: ReturnType<typeof setInterval> | null = null;
  readonly filBarre = computed(() => filBarreHaut(pageCourante(this.urlCourante(), this.groups()), this.maintenant()));
  readonly rubriques = computed(() => grouperParRubrique(appliquerCompteurs(this.groups(), this.accueilHistorique.compteursMenu())));
  /** v68 — Compteur d'un module (somme des compteurs de ses entrées). */
  readonly compteurModule = compteurModule;
  /** v68 — Rubriques repliées par la personne (mémorisées sur ce navigateur). */
  readonly rubriquesFermees = signal<ReadonlySet<string>>(lireRubriquesFermees());

  toggleRubrique(id: string): void {
    const next = new Set(this.rubriquesFermees());
    if (next.has(id)) next.delete(id); else next.add(id);
    this.rubriquesFermees.set(next);
    try {
      localStorage.setItem(CLE_RUBRIQUES_FERMEES, JSON.stringify([...next]));
    } catch {
      /* stockage indisponible : le choix vaut pour la session */
    }
  }

  /** v68 — Module de la page affichée : sa tuile d'icône est mise en avant. */
  groupeCourant(g: Microservice): boolean {
    return (g.children ?? []).some((c) => this.isItemActive(c));
  }

  /** Une rubrique repliée reste ouverte si elle contient la page affichée. */
  rubriqueOuverte(r: MenuRubrique): boolean {
    if (!this.rubriquesFermees().has(r.id)) return true;
    return r.groupes.some((g) => (g.children ?? []).some((c) => this.isItemActive(c)));
  }

  /** Recherche dans le menu (Ctrl K) : liste à plat des entrées dont le libellé correspond. */
  readonly menuRecherche = signal('');
  @ViewChild('menuSearch') private menuSearch?: ElementRef<HTMLInputElement>;
  readonly resultatsMenu = computed(() => {
    const norm = (s: string) => s.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase();
    const q = norm(this.menuRecherche().trim());
    if (!q) return [];
    const out: { item: MenuItem; groupe: string }[] = [];
    for (const g of this.groups()) {
      for (const item of g.children ?? []) {
        if (item.isSectionHeader) continue;
        if (norm(`${item.label} ${g.label}`).includes(q)) out.push({ item, groupe: g.label });
      }
    }
    return out.slice(0, 12);
  });

  @HostListener('document:keydown', ['$event'])
  raccourciMenu(e: KeyboardEvent): void {
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k' && !e.shiftKey && !e.altKey) {
      e.preventDefault();
      // v82 — Ctrl K ouvre la palette de commandes (pages du menu du compte + actions d'affichage).
      // La recherche du menu latéral reste disponible : Ctrl Maj K.
      this.palette.basculer();
    } else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k' && e.shiftKey && !e.altKey) {
      e.preventDefault();
      if (this.sidebarCollapsed) this.toggleCollapse();
      this.sidebarOpen = true;
      setTimeout(() => this.menuSearch?.nativeElement.focus(), 0);
    }
  }

  ouvrirResultat(item: MenuItem): void {
    this.menuRecherche.set('');
    void this.onItemClick(item);
  }

  /** Entrée dans la recherche : ouvre le premier résultat ; Échap : efface. */
  toucheRecherche(e: KeyboardEvent): void {
    if (e.key === 'Enter') {
      const premier = this.resultatsMenu()[0];
      if (premier) this.ouvrirResultat(premier.item);
    } else if (e.key === 'Escape') {
      this.menuRecherche.set('');
      (e.target as HTMLInputElement).blur();
    }
  }

  private subDocRole?: { unsubscribe(): void };

  @ViewChild('notifWrap') private notifWrap?: ElementRef<HTMLElement>;

  private iconCache = new Map<string, SafeHtml>();

  @HostListener('document:click', ['$event'])
  onDocumentClick(event: MouseEvent): void {
    if (!this.shellUi.dropdownOpen()) return;
    const wrap = this.notifWrap?.nativeElement;
    if (wrap && !wrap.contains(event.target as Node)) {
      this.shellUi.closeDropdown();
    }
  }

  constructor() {
    effect(() => {
      this.theme.theme();
      this.logoError = false;
    });
    effect(() => {
      if (!this.deptContext.loaded()) return;
      void this.deptContext.context();
      this.refreshGroups();
    });
    effect(() => {
      this.workspace.hat();
      if (!this.role) return;
      this.refreshGroups();
    });
    effect(() => {
      this.platformAccess.permissionKeys();
      if (!this.role) return;
      this.refreshGroups();
    });
    // Badge « Guide de l'application » : suit le nombre de guides non consultés.
    effect(() => {
      this.appGuides.pendingCount();
      if (!this.role) return;
      this.refreshGroups();
    });
  }



  ngOnInit(): void {
    this.listes.demarrer();

    const userStr = localStorage.getItem('user');

    if (userStr) {

      try {

        this.currentUser = JSON.parse(userStr);

      } catch {

        this.currentUser = null;

      }

    }

    this.role = (this.auth.getRole() || this.currentUser?.role || '').trim();
    this.workspace.bindRole(this.role);

    if (!this.session.isAuthenticated()) {
      redirectToAuthLogin();
      return;
    }

    this.session.syncStoredUserFromAccessToken();
    // Rôle changé par un Admin : session et menus mis à jour sans reconnexion.
    this.roleWatch.demarrer(this.destroyRef);
    this.parrainageRole.syncFromSession();

    this.users.getCurrentUser().subscribe({
      next: (profile) => {
        this.session.patchStoredUser({
          firstName: profile.firstName,
          lastName: profile.lastName,
          email: profile.email?.trim() || this.session.getEmail(),
        });
        this.currentUser = { ...this.currentUser, ...this.session.getStoredUser() };
      },
    });

    this.notifInit.connectIfAuthenticated();

    this.refreshGroups();

    this.appGuides.refresh().subscribe(() => this.offerAppGuideOnboarding());

    void this.deptContext.load().finally(() => this.refreshGroups());
    void this.platformAccess.ensureLoaded().finally(() => this.refreshGroups());
    void this.heureSortieAccess.charger().then(() => this.refreshGroups());
    void this.planningManuelAccess.charger().then(() => this.refreshGroups());

    this.updateModuleClass(this.router.url);
    this.urlCourante.set(this.router.url);
    // v87 — heure de la barre du haut, à la minute (hors détection Angular, sans effet sur les pages).
    this.zoneHorloge.runOutsideAngular(() => {
      this.horloge = setInterval(() => this.zoneHorloge.run(() => this.maintenant.set(new Date())), 30_000);
    });



    this.router.events

      .pipe(filter((e): e is NavigationEnd => e instanceof NavigationEnd))

      .subscribe((e) => {
        this.urlCourante.set(e.urlAfterRedirects || e.url);
        // v65 : droits et accès « Heure de sortie » relus à chaque changement de page, puis menu
        // reconstruit — une fonctionnalité retirée par le Super Admin disparaît aussitôt, sans
        // attendre la fin du cache ni une reconnexion.
        this.platformAccess.invalider();
        this.heureSortieAccess.invalider();
        void this.platformAccess.ensureLoaded()
          .catch(() => undefined)
          .then(() => this.heureSortieAccess.charger())
          .catch(() => undefined)
          .finally(() => this.refreshGroups());
        this.refreshGroups();
        this.updateModuleClass(e.urlAfterRedirects);
        this.openGroupForUrl(e.urlAfterRedirects);
      });

  }



  /**
   * Accueil guidé : à l'arrivée sur l'accueil, s'il reste des guides à consulter pour le rôle,
   * l'utilisateur est conduit une fois par session vers « Guide de l'application »
   * (bouton « Passer pour l'instant » disponible).
   */
  private offerAppGuideOnboarding(): void {
    const path = this.router.url.split('?')[0];
    if (path !== '/home' && path !== '/') return;
    if (!this.appGuides.shouldOfferOnboarding()) return;
    this.appGuides.skipOnboardingForSession();
    void this.router.navigateByUrl(APP_GUIDE_ROUTE);
  }

  private refreshGroups(): void {

    void this.inboxBadge.refreshForRole(this.role).finally(() => {

      this.groups.set(this.menuService.buildVisibleGroups(this.role));

      this.openGroupForUrl(this.router.url);

    });

  }



  private updateModuleClass(url: string): void {

    const path = url.split('?')[0];

    if (/^\/prime(\/|$)/.test(path)) {
      this.moduleContentClass.set('module-prime');
    } else if (/^\/parrainage(\/|$)/.test(path)) {

      this.moduleContentClass.set('module-parrainage');

    } else if (/^\/documentation(\/|$)/.test(path)) {

      this.moduleContentClass.set('module-documentation');

    } else {

      this.moduleContentClass.set('');

    }

  }



  private openGroupForUrl(url: string): void {
    const path = url.split('?')[0];
    const next = new Set<string>();
    const groups = this.groups();

    // /prime est partagé (ex. entrée « Périmètre superviseur ») : ouvrir le groupe
    // dont l’enfant correspond à la vue Prime active, pas le premier route=/prime.
    if (path.startsWith('/prime')) {
      const activePrime = this.primeNav.activePath();
      const byPrimePath = groups.find((g) =>
        g.children.some(
          (c) =>
            c.primePath !== undefined &&
            (c.primePath === activePrime || (c.primeActiveAliases?.includes(activePrime) ?? false)),
        ),
      );
      if (byPrimePath) {
        next.add(byPrimePath.id);
        this.openGroups.set(next);
        return;
      }
      if (groups.some((g) => g.id === 'prime')) {
        next.add('prime');
        this.openGroups.set(next);
        return;
      }
    }

    for (const g of groups) {
      const matchChild = g.children.some((c) => {
        if (c.primePath !== undefined || c.parrainageView !== undefined) return false;
        if (c.route && path.startsWith(c.route)) return true;
        return false;
      });

      if (
        matchChild ||
        (g.id === 'parrainage' && path.startsWith('/parrainage')) ||
        (g.id === 'documentation' && path.startsWith('/documentation')) ||
        (g.id === 'administration' && path.startsWith('/admin')) ||
        (g.id === 'audit-conformite' && path.startsWith('/audit'))
      ) {
        next.add(g.id);
        break; // une seule section ouverte → pas de surcharge visuelle
      }
    }
    this.openGroups.set(next);
  }

  toggleGroup(id: string): void {
    const next = new Set(this.openGroups());
    if (next.has(id)) {
      next.delete(id);
      this.openGroups.set(next);
      return;
    }
    // Accordion : ouvrir un groupe ferme automatiquement les autres
    next.clear();
    next.add(id);
    this.openGroups.set(next);
  }

  isOpen(id: string): boolean {
    return this.openGroups().has(id);
  }



  isItemActive(item: MenuItem): boolean {

    if (item.isSectionHeader) return false;

    const path = this.router.url.split('?')[0];
    const section = this.router.parseUrl(this.router.url).queryParams['section'] ?? '';

    if (item.platformAdminSection !== undefined && path.startsWith('/admin')) {
      return (section || 'overview') === item.platformAdminSection;
    }
    if (item.platformAuditSection !== undefined && path.startsWith('/audit')) {
      return (section || 'dashboard') === item.platformAuditSection;
    }

    if (item.parrainageView !== undefined && path.startsWith('/parrainage')) {

      if (item.parrainageAuditSection !== undefined) {

        return (

          this.parrainageNav.currentView() === 'admin-audit' &&

          this.parrainageAudit.section() === item.parrainageAuditSection

        );

      }

      return this.parrainageNav.currentView() === item.parrainageView;

    }

    if (
      (item.documentationTab !== undefined || item.documentationAuditSection !== undefined) &&
      path.startsWith('/documentation')
    ) {
      if (item.documentationAuditSection !== undefined) {
        const tab = this.docNav.activeTab$.value;
        return tab === 'audit-logs' && this.docAuditNav.section === item.documentationAuditSection;
      }
      if (item.documentationTab !== undefined) {
        return this.docNav.activeTab$.value === item.documentationTab;
      }
    }

    if (

      (item.primePath !== undefined ||

        item.primeAdminSection !== undefined ||

        item.primeRpSection !== undefined ||

        item.primeAuditSection !== undefined) &&

      path.startsWith('/prime')

    ) {

      const role: PrimeRole = mapJwtRoleToPrimeRole(this.session.getRole()) ?? 'Superviseur';

      if (item.primeAdminSection !== undefined) {

        return role === 'Admin' && this.primeSection.activeAdminSection() === item.primeAdminSection;

      }

      if (item.primeRpSection !== undefined) {

        return isProjectLeadRole(role) && this.primeSection.activeRpSection() === item.primeRpSection;

      }

      if (item.primeAuditSection !== undefined) {

        return role === 'Audit' && this.primeSection.activeAuditSection() === item.primeAuditSection;

      }

      if (item.primePath !== undefined) {
        const activePrime = this.primeNav.activePath();
        return activePrime === item.primePath || (item.primeActiveAliases?.includes(activePrime) ?? false);
      }

    }

    if (item.organisationTab !== undefined) {
      const tabParam = this.router.parseUrl(this.router.url).queryParams['tab'] ?? null;
      return isOrganisationMenuEntryActive(item.organisationTab, path, tabParam);
    }

    if (item.route === '/organisation') {
      return path === '/organisation';
    }

    if (item.route) {
      const [itemPath, itemQs] = item.route.split('?');
      if (itemPath === '/qualite/cq') {
        const view = this.router.parseUrl(this.router.url).queryParams['view'] ?? '';
        const itemView = itemQs ? new URLSearchParams(itemQs).get('view') || '' : '';
        if (itemView) {
          return path === '/qualite/cq' && view === itemView;
        }
        return path === '/qualite/cq' && (!view || view === 'evaluations' || view === 'list');
      }
      return path === itemPath || path.startsWith(itemPath + '/');
    }

    return false;

  }



  async onItemClick(item: MenuItem): Promise<void> {

    if (item.isSectionHeader) return;

    this.sidebarOpen = false;

    await this.navActions.applyMenuItem(item);

    this.refreshGroups();

    this.openGroupForUrl(this.router.url);

  }



  icon(svg: string): SafeHtml {

    let cached = this.iconCache.get(svg);

    if (!cached) {

      cached = this.sanitizer.bypassSecurityTrustHtml(svg);

      this.iconCache.set(svg, cached);

    }

    return cached;

  }



  get displayName(): string {
    return this.session.getDisplayName();
  }

  get userInitials(): string {
    return personInitials(this.currentUser ?? this.session.getStoredUser() ?? {});
  }



  toggleSidebar(): void {

    this.sidebarOpen = !this.sidebarOpen;

  }

  toggleCollapse(): void {
    this.sidebarCollapsed = !this.sidebarCollapsed;
  }

  toggleNotifDropdown(event: MouseEvent): void {
    event.stopPropagation();
    this.shellUi.toggleDropdown();
  }

  openNotifications(): void {
    this.sidebarOpen = false;
    this.shellUi.closeDropdown();
    void this.router.navigate(['/notifications']);
  }

  openAssistance(): void {
    this.sidebarOpen = false;
    this.shellUi.closeDropdown();
    void this.router.navigate(['/assistance']);
  }

  openSettings(): void {
    this.sidebarOpen = false;
    this.shellUi.closeDropdown();
    void this.router.navigate(['/settings']);
  }

  openSettingsPage(): void {
    this.sidebarOpen = false;
    this.shellUi.closeDropdown();
    void this.router.navigate(['/settings']);
  }

  /** v56 — Changer son propre mot de passe : ouvert à tous les rôles. */
  ouvrirMonMotDePasse(): void {
    this.sidebarOpen = false;
    this.shellUi.closeDropdown();
    void this.router.navigate(['/mon-mot-de-passe']);
  }

  goToPersonalSpace(): void {
    this.workspace.setHat('self');
    this.sidebarOpen = false;
    void this.router.navigateByUrl(landingForHat('self'));
  }

  goToTeamSpace(): void {
    this.workspace.setHat('team');
    this.sidebarOpen = false;
    void this.router.navigateByUrl(landingForHat('team'));
  }

  /** Bascule casquette uniquement sur action explicite (pilule topbar). */
  toggleHat(): void {
    if (!this.workspace.canSwitch()) return;
    if (this.workspace.hat() === 'team') this.goToPersonalSpace();
    else this.goToTeamSpace();
  }

  logout(): void {
    redirectToAuthLogin(undefined, { clearReturnUrl: true });
  }

  ngOnDestroy(): void {
    this.subDocRole?.unsubscribe();
    if (this.horloge) clearInterval(this.horloge);
  }

}

/** v68 — Rubriques du menu repliées (mémoire locale du navigateur). */
const CLE_RUBRIQUES_FERMEES = 'kyntus.menu.rubriques-fermees.v68';

function lireRubriquesFermees(): ReadonlySet<string> {
  try {
    const brut = JSON.parse(localStorage.getItem(CLE_RUBRIQUES_FERMEES) ?? '[]');
    return new Set(Array.isArray(brut) ? brut.filter((x): x is string => typeof x === 'string') : []);
  } catch {
    return new Set();
  }
}
