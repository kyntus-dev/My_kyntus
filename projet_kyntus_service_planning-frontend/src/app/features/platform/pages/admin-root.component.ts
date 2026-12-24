import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { KyntusPageHeaderComponent } from '../../../shared/components/ui/kyntus-page-header.component';
import { PlatformSectionService } from '../platform-section.service';
import { PlatformAccessService } from '../../../core/platform-access/platform-access.service';
import { AdminAccessMatrixComponent } from './admin-access-matrix.component';
import { AdminOverviewComponent } from './admin-overview.component';
import { AdminModulesGalleryComponent } from './admin-modules-gallery.component';
import { AdminOrgSyncComponent } from './admin-org-sync.component';
import { AdminAnomaliesComponent } from './admin-anomalies.component';
import { AdminRolesComponent } from '../roles/admin-roles.component';
import { AdminUserAccessComponent } from '../user-access/admin-user-access.component';
import { AdminRightsComponent } from '../admin-rights/admin-rights.component';

@Component({
  selector: 'app-admin-root',
  standalone: true,
  imports: [
    RouterLink,
    KyntusPageHeaderComponent,
    AdminAccessMatrixComponent,
    AdminOverviewComponent,
    AdminModulesGalleryComponent,
    AdminOrgSyncComponent,
    AdminAnomaliesComponent,
    AdminRolesComponent,
    AdminUserAccessComponent,
    AdminRightsComponent,
  ],
  template: `
    <section class="plat-page">
      <app-kyntus-page-header
        [fil]="ariane()"
        title="Administration"
        subtitle="Une seule console : accès par rôle, organisation, et liens vers les configurations métier."
      />
      <nav class="plat-tabs" aria-label="Sections administration">
        @for (tab of visibleTabs(); track tab.id) {
          <button
            type="button"
            class="plat-tab"
            [class.active]="section() === tab.id"
            (click)="platform.goAdmin(tab.id)"
          >
            {{ tab.label }}
          </button>
        }
      </nav>

      @switch (section()) {
        @case ('overview') { <app-admin-overview /> }
        @case ('access') { <app-admin-access-matrix /> }
        @case ('comptes') { <app-admin-user-access /> }
        @case ('admins') { <app-admin-rights /> }
        @case ('roles') { <app-admin-roles /> }
        @case ('sync') { <app-admin-org-sync /> }
        @case ('modules') { <app-admin-modules-gallery /> }
        @case ('anomalies') { <app-admin-anomalies /> }
        @default { <app-admin-overview /> }
      }

      @if (voir('admin.users') || voir('admin.organisation')) {
        <p class="plat-hint">
          @if (voir('admin.users')) { Utilisateurs : <a routerLink="/users">liste des employés</a> }
          @if (voir('admin.users') && voir('admin.organisation')) { · }
          @if (voir('admin.organisation')) { Organisation : <a routerLink="/organisation">structure de production</a> }
        </p>
      }
    </section>
  `,
  styles: [`
    .plat-page { display: flex; flex-direction: column; gap: 1.25rem; padding: 8px 4px 32px; }
    .plat-tabs { display: flex; flex-wrap: wrap; gap: 8px; }
    .plat-tab {
      border: 1px solid var(--border-color);
      background: var(--bg-card);
      color: var(--text-muted);
      border-radius: 0.6rem;
      padding: 8px 14px;
      font-size: 0.85rem;
      cursor: pointer;
    }
    /* v179 — onglet actif plein, comme les sélecteurs segmentés Horizon */
    .plat-tab.active {
      border-color: transparent;
      background: var(--kh-marine, #0d2e5b);
      color: #fff;
      font-weight: 600;
    }
    .plat-hint { color: var(--text-muted); font-size: 0.85rem; }
    .plat-hint a { color: var(--electric-blue); }
  `],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminRootComponent {
  readonly platform = inject(PlatformSectionService);
  private readonly access = inject(PlatformAccessService);
  readonly tabs = [
    { id: 'overview' as const, label: 'Vue d’ensemble', capability: 'admin.overview' },
    // v190 — « Accès par rôle » et « Rôles » : Super Admin ; les autres Admin et RH ont « Accès par compte ».
    { id: 'access' as const, label: 'Accès par rôle', capability: 'admin.access', superAdmin: true },
    { id: 'comptes' as const, label: 'Accès par compte', capability: 'admin.comptes', comptes: true },
    // v60 — Super Admin uniquement.
    { id: 'admins' as const, label: 'Droits des administrateurs', capability: 'admin.access', superAdmin: true },
    { id: 'roles' as const, label: 'Rôles', capability: 'admin.roles', superAdmin: true },
    { id: 'sync' as const, label: 'Synchro organisation', capability: 'admin.sync' },
    { id: 'modules' as const, label: 'Configuration des modules', capability: 'admin.modules' },
    { id: 'anomalies' as const, label: 'Inbox anomalies', capability: 'admin.anomalies' },
  ];

  voir(capability: string): boolean {
    return this.access.canView(capability);
  }

  visibleTabs() {
    return this.tabs.filter((t) =>
      ('superAdmin' in t && t.superAdmin) ? this.access.superAdmin()
        : ('comptes' in t && t.comptes) ? this.access.canViewAccesParCompte()
        : this.access.canView(t.capability));
  }

  /** v179 — Fil d'Ariane de l'en-tête : « Administration › onglet affiché ». */
  ariane(): string {
    const onglet = this.tabs.find((t) => t.id === this.section());
    return onglet ? 'Administration › ' + onglet.label : 'Administration';
  }

  /** Section affichée : celle demandée si elle est ouverte au rôle, sinon le premier onglet autorisé. */
  section() {
    const visibles = this.visibleTabs();
    const demandee = this.platform.adminSection();
    return visibles.some((t) => t.id === demandee) ? demandee : visibles[0]?.id ?? demandee;
  }
}
