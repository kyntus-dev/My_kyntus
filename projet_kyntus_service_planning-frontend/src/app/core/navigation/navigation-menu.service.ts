import { Injectable, inject } from '@angular/core';

import { APP_GUIDE_ROUTE, MICROSERVICES, Microservice, MenuItem } from './microservices.config';
import { AppGuideService } from '../help/app-guide.service';
import { ecransDe } from './menu-apercu.util';
import { buildPrimeMenuItemsForRole } from './prime-menu.config';
import { buildParrainageMenuItemsForRole } from './parrainage-menu.config';
import {
  buildDocumentationMenuItemsForRole,
  mapJwtRoleToDocumentationRole,
} from './documentation-menu.config';
import { RoleService } from '../../features/prime/state/role.service';
import { PrimeUiPermissionsService } from '../../features/prime/services/prime-ui-permissions.service';
import { isPrimePathAllowedForRole } from '../../features/prime/lib/prime-nav-access';
import { buildPrimeDepartmentManagerNav } from '../../features/prime/lib/prime-manager-nav';
import { ParrainageRoleService } from '../../features/parrainage/state/parrainage-role.service';
import { roleNamesMatch } from '../org/org-role-assignment';
import { DepartmentContextService } from '../../features/prime/services/allowance-api.service';
import { AllowanceInboxBadgeService } from '../../features/prime/services/allowance-inbox-badge.service';
import type { Role } from '../../features/prime/models';
import { WorkspaceHatService } from './workspace-hat.service';
import { filterItemsByHat, type WorkspaceHat } from './workspace-hat.util';
import { PlatformAccessService } from '../platform-access/platform-access.service';
import { mapJwtRoleToParrainageRole } from '../session/kyntus-role-ui.config';
import { HEURE_SORTIE_ROUTE, HeureSortieAccessService } from '../services/heure-sortie-access.service';
import { PLANNING_MANUEL_ROUTE, PlanningManuelAccessService } from '../services/planning-manuel.service';

/** v60 — Rubriques « Accès par rôle » des entrées d'administration de Prime, Parrainage et Documentation. */
export function ecransAdminModule(item: MenuItem): readonly string[] {
  switch (item.primeAdminSection) {
    case 'workflows': return ['prime.workflow'];
    case undefined: break;
    default: return ['prime.workflow', 'prime.rbac', 'prime.catalog'];
  }
  switch (item.parrainageView) {
    case 'admin-workflow': return ['parrainage.workflow'];
    case 'admin-config': return ['parrainage.config'];
    default: break;
  }
  switch (item.documentationTab) {
    case 'admin-config':
      return ['documentation.admin-config', 'documentation.doc-types', 'documentation.permissions', 'documentation.storage', 'documentation.workflow'];
    case 'workflow': return ['documentation.workflow'];
    default: return [];
  }
}

@Injectable({ providedIn: 'root' })
export class NavigationMenuService {
  private readonly primeRole = inject(RoleService);
  private readonly primePermissions = inject(PrimeUiPermissionsService);
  private readonly parrainageRole = inject(ParrainageRoleService);
  private readonly deptContext = inject(DepartmentContextService);
  private readonly inboxBadge = inject(AllowanceInboxBadgeService);
  private readonly workspace = inject(WorkspaceHatService);
  private readonly access = inject(PlatformAccessService);
  private readonly appGuides = inject(AppGuideService);
  private readonly heureSortie = inject(HeureSortieAccessService);
  private readonly planningManuel = inject(PlanningManuelAccessService);

  /**
   * @param casquette v173 — casquette voulue (« self » : pages personnelles d'un rôle à double
   *        casquette, pour l'accueil) ; par défaut, celle choisie dans le menu. Les droits sont les mêmes.
   */
  buildVisibleGroups(jwtRole: string, casquette?: WorkspaceHat): Microservice[] {
    void this.access.ensureLoaded();
    const dualHat = this.workspace.canSwitch();
    const hat = casquette ?? this.workspace.hat();
    const catalogue = this.access.hasCatalog();
    return MICROSERVICES
      // Module retiré dans « Accès par rôle » : le groupe entier disparaît.
      .filter((g) => !(catalogue && g.ouvertureIam && !this.access.canView(g.ouvertureIam)))
      .map((g) => this.resolveGroup(g, jwtRole))
      .map((g) => ({
        ...g,
        children: filterItemsByHat(g.children, hat, dualHat),
      }))
      .filter((g) => g.children.some((c) => !c.isSectionHeader)
        && (this.jwtRoleAllowed(g.roles, jwtRole)
          || (catalogue && g.children.some((c) => ecransDe(c).length > 0))));
  }

  private resolveGroup(group: Microservice, jwtRole: string): Microservice {
    if (group.id === 'prime' && group.dynamicChildren) {
      return { ...group, children: this.filterPrimeChildren() };
    }
    if (group.id === 'parrainage' && group.dynamicChildren) {
      return { ...group, children: this.filterParrainageChildren(jwtRole) };
    }
    if (group.id === 'documentation' && group.dynamicChildren) {
      return { ...group, children: this.filterDocumentationChildren(jwtRole) };
    }
    if (group.id === 'aide') {
      const pending = this.appGuides.pendingCount();
      return {
        ...group,
        children: group.children
          .filter((c) => this.itemAllowed(c, jwtRole))
          .map((c) => (c.route === APP_GUIDE_ROUTE && pending > 0 ? { ...c, menuBadge: pending } : c)),
      };
    }
    if (group.id === 'pointage') {
      // « Heure de sortie » : visible seulement si l'Admin a donné l'accès (régime horaire).
      return {
        ...group,
        children: group.children.filter((c) =>
          this.itemAllowed(c, jwtRole) && (c.route !== HEURE_SORTIE_ROUTE || this.heureSortie.acces() === true)),
      };
    }
    return {
      ...group,
      // v131 — « Planning Facturation » : seulement si le serveur ouvre une équipe à planning manuel.
      children: group.children.filter((c) =>
        this.itemAllowed(c, jwtRole) && (c.route !== PLANNING_MANUEL_ROUTE || this.planningManuel.acces() === true)),
    };
  }

  private managerNav() {
    return buildPrimeDepartmentManagerNav(this.deptContext);
  }

  private filterPrimeChildren(): MenuItem[] {
    const role = this.primeRole.currentRole();
    const kind = this.deptContext.departmentKind();
    const managerNav = this.managerNav();
    const items = buildPrimeMenuItemsForRole(role, kind, managerNav).filter((item) =>
      this.isPrimeItemAllowed(item, role) && this.moduleItemAllowed(item),
    );
    const badgeCount = this.inboxBadge.count();
    return items.map((item) => {
      let next = item;
      if ((role === 'Admin' || role === 'Audit') && item.hat !== 'self') {
        next = { ...next, hat: 'both' };
      }
      if (item.primePath === '/allowances/inbox' && role === 'RH' && badgeCount > 0) {
        next = { ...next, menuBadge: badgeCount };
      }
      return next;
    });
  }

  private isPrimeItemAllowed(item: MenuItem, role: Role): boolean {
    if (item.isSectionHeader) return true;
    if (item.primeAdminSection || item.primeAuditSection || item.primeRpSection) return true;
    if (item.platformAdminSection || item.platformAuditSection) return true;
    const path = item.primePath;
    if (!path) return false;
    const managerNav = this.managerNav();
    if (!isPrimePathAllowedForRole(path, role, this.deptContext.departmentKind(), managerNav)) {
      return false;
    }
    return this.primePermissions.canViewPath(role, path, managerNav);
  }

  private filterParrainageChildren(jwtRole: string): MenuItem[] {
    // Toujours dériver du JWT shell (pas du signal figé au 1er inject).
    this.parrainageRole.syncFromSession();
    const dualHat = this.workspace.canSwitch();
    const hat = this.workspace.hat();
    const mapped = mapJwtRoleToParrainageRole(jwtRole);
    if (dualHat && hat === 'self') {
      const selfItems = buildParrainageMenuItemsForRole('PILOTE');
      if (mapped === 'ADMIN' || mapped === 'AUDIT') {
        return [...selfItems, ...buildParrainageMenuItemsForRole(mapped).map((i) => ({ ...i, hat: 'both' as const }))]
          .filter((i) => this.moduleItemAllowed(i));
      }
      return selfItems;
    }
    return buildParrainageMenuItemsForRole(mapped).filter((i) => this.moduleItemAllowed(i));
  }

  private filterDocumentationChildren(jwtRole: string): MenuItem[] {
    const dualHat = this.workspace.canSwitch();
    const hat = this.workspace.hat();
    const mapped = mapJwtRoleToDocumentationRole(jwtRole);
    if (dualHat && hat === 'self') {
      const selfItems = buildDocumentationMenuItemsForRole('Pilote');
      if (mapped === 'Admin' || mapped === 'Audit') {
        return [...selfItems, ...buildDocumentationMenuItemsForRole(mapped).map((i) => ({ ...i, hat: 'both' as const }))]
          .filter((i) => this.moduleItemAllowed(i));
      }
      return selfItems;
    }
    return buildDocumentationMenuItemsForRole(mapped).filter((i) => this.moduleItemAllowed(i));
  }

  /**
   * v60 — Administrateur restreint par le Super Admin : les entrées d'administration des modules Prime,
   * Parrainage et Documentation suivent les rubriques correspondantes d'« Accès par rôle ».
   * Sans restriction : aucune entrée n'est retirée (comportement historique).
   */
  private moduleItemAllowed(item: MenuItem): boolean {
    if (!this.access.adminRestreint() || item.isSectionHeader) return true;
    const ecrans = ecransAdminModule(item);
    return !ecrans.length || ecrans.some((e) => this.access.canView(e));
  }

  /**
   * « Accès par rôle » (et « Accès par compte ») décide dès que les droits sont chargés : une entrée
   * liée à un écran IAM (capability ou ouvertureIam) n'est affichée que si ce droit est accordé,
   * dans un sens comme dans l'autre. La liste de rôles ne sert qu'avant le chargement des droits
   * et pour les entrées sans écran IAM.
   */
  private itemAllowed(item: MenuItem, jwtRole: string): boolean {
    // v60 — Entrée réservée au Super Admin.
    if (item.superAdminOnly) return this.access.superAdmin();
    if (item.accesParCompte) return this.access.canViewAccesParCompte();
    if (this.access.hasCatalog()) {
      // Titres de section : gardés seulement s'ils précèdent une entrée affichée (filterItemsByHat).
      if (item.isSectionHeader) return true;
      const ecrans = this.access.adminRestreint() && item.iamStrict ? [item.iamStrict] : ecransDe(item);
      if (ecrans.length) {
        return ecrans.some((e) => (item.capabilityVerb === 'Act' ? this.access.canAct(e) : this.access.canView(e)));
      }
    }
    return this.jwtRoleAllowed(item.roles, jwtRole);
  }

  private jwtRoleAllowed(roles: string[] | undefined, jwtRole: string): boolean {
    if (!roles || roles.length === 0) return true;
    return roles.some((x) => roleNamesMatch(x, jwtRole));
  }
}
