import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { forkJoin, of } from 'rxjs';
import { catchError } from 'rxjs/operators';
import {
  type EtatException,
  type UserAccessDto,
  type UserAccessScreenDto,
  type UserAccessSummaryDto,
  type VerbeAcces,
  UserAccessApiService,
} from '../../../core/platform-access/user-access-api.service';
import { KyntusSessionService } from '../../../core/session/kyntus-session.service';
import { PlatformAccessService } from '../../../core/platform-access/platform-access.service';
import { KyntusToastService } from '../../../shared/components/ui/kyntus-toast.service';
import { KyntusConfirmService } from '../../../shared/components/kyntus-confirm/kyntus-confirm.service';
import { UserService } from '../../users/services/user.service';
import type { User } from '../../users/users-module';
import {
  LIBELLES_VERBES,
  ORDRE_VERBES,
  action,
  etatsDepuis,
  grouperModules,
  synthese,
} from './user-access.util';
import {
  aAjout,
  basculerConfigurer,
  changementsCompte,
  choisirNiveau,
  choisirPortee,
  configurable,
  configurerOuvert,
  niveauCompte,
  niveauPossible,
  niveauRole,
  niveauxCompte,
  porteeRole,
  porteesDepuis,
} from './compte-niveau.util';
import { LIBELLE_NIVEAU, LIBELLE_PERIMETRE, type Niveau } from '../pages/role-access.util';
import { PLATFORM_SCOPES, type PlatformScope } from '../../../core/platform-access/platform-capability.catalog';

interface Compte {
  guid: string;
  nom: string;
  email: string;
  role: string;
  cellule: string;
  actif: boolean;
}

type Filtre = 'toutes' | 'accessibles' | 'exceptions';

/**
 * Droits d'accès par compte : le compte garde les droits de son rôle ; l'Admin ou RH lui en ajoute, avec les
 * mêmes réglages que « Accès par rôle » (niveau, « Configurer », périmètre), pour ce compte seulement.
 * Personne, hors Super Admin, ne règle ses propres droits ni ceux d'un administrateur.
 * Rien n'est appliqué avant « Enregistrer ».
 */
@Component({
  selector: 'app-admin-user-access',
  standalone: true,
  imports: [FormsModule],
  templateUrl: './admin-user-access.component.html',
  styleUrls: ['./admin-user-access.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminUserAccessComponent implements OnInit {
  private readonly api = inject(UserAccessApiService);
  private readonly users = inject(UserService);
  private readonly session = inject(KyntusSessionService);
  private readonly toast = inject(KyntusToastService);
  private readonly confirm = inject(KyntusConfirmService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  readonly libelles = LIBELLES_VERBES;
  readonly ordre = ORDRE_VERBES;
  readonly libelleNiveau = LIBELLE_NIVEAU;
  readonly libellePerimetre = LIBELLE_PERIMETRE as Record<string, string>;
  readonly perimetres = PLATFORM_SCOPES;
  /** v60 — Le Super Admin règle les comptes administrateurs dans « Droits des administrateurs ». */
  readonly superAdmin = inject(PlatformAccessService).superAdmin;
  /** v190 — Admin et RH règlent les droits d'un compte. */
  readonly peutModifier = this.superAdmin() || ['Admin', 'RH'].includes(this.session.getRole() ?? '');
  private readonly moi = (this.session.getSubjectId() ?? '').toLowerCase();

  readonly comptes = signal<Compte[]>([]);
  readonly resumes = signal<Map<string, UserAccessSummaryDto>>(new Map());
  readonly chargementComptes = signal(true);
  readonly rechercheCompte = signal('');
  readonly filtreRole = signal('');
  readonly seulementExceptions = signal(false);

  readonly selection = signal<Compte | null>(null);
  readonly acces = signal<UserAccessDto | null>(null);
  readonly initial = signal<Map<string, EtatException>>(new Map());
  readonly etats = signal<Map<string, EtatException>>(new Map());
  readonly porteeInitiale = signal<Map<string, PlatformScope>>(new Map());
  readonly portees = signal<Map<string, PlatformScope>>(new Map());
  readonly chargement = signal(false);
  readonly enregistrement = signal(false);
  readonly erreur = signal<string | null>(null);

  readonly rechercheRubrique = signal('');
  readonly filtre = signal<Filtre>('toutes');

  readonly roles = computed(() => [...new Set(this.comptes().map((c) => c.role))].sort((a, b) => a.localeCompare(b, 'fr')));
  readonly comptesFiltres = computed(() => {
    const q = this.rechercheCompte().trim().normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
    return this.comptes().filter((c) =>
      (!q || `${c.nom} ${c.email} ${c.cellule}`.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase().includes(q))
      && (!this.filtreRole() || c.role === this.filtreRole())
      && (!this.seulementExceptions() || this.resumes().has(c.guid)));
  });
  readonly modules = computed(() =>
    grouperModules(this.acces()?.screens ?? [], this.etats(), this.rechercheRubrique(), this.filtre()));
  readonly totaux = computed(() => synthese(this.acces()?.screens ?? [], this.etats()));
  readonly modifs = computed(() =>
    changementsCompte(this.acces()?.screens ?? [], this.initial(), this.etats(), this.porteeInitiale(), this.portees()));
  /** v190 — Son propre compte : lecture seule (hors Super Admin). */
  readonly sonCompte = computed(() => !this.superAdmin() && !!this.moi && this.selection()?.guid === this.moi);
  readonly lectureSeule = computed(() => !this.peutModifier || !!this.acces()?.admin || this.sonCompte());
  readonly nbExceptions = computed(() => [...this.etats().values()].filter((e) => e !== 'herite').length);

  ngOnInit(): void {
    forkJoin({
      users: this.users.getAllUsers(),
      resumes: this.api.exceptions().pipe(catchError(() => of([] as UserAccessSummaryDto[]))),
    }).subscribe({
      next: ({ users, resumes }) => {
        this.comptes.set(users
          .filter((u) => !!u.guid)
          .map((u) => this.versCompte(u))
          .sort((a, b) => Number(b.actif) - Number(a.actif) || a.nom.localeCompare(b.nom, 'fr')));
        this.resumes.set(new Map(resumes.map((r) => [r.subjectId.toLowerCase(), r])));
        this.chargementComptes.set(false);
        const demande = this.route.snapshot.queryParamMap.get('compte')?.toLowerCase();
        const c = demande ? this.comptes().find((x) => x.guid === demande) : null;
        if (c) void this.choisir(c);
      },
      error: () => {
        this.chargementComptes.set(false);
        this.erreur.set('Impossible de charger les comptes.');
      },
    });
  }

  async choisir(c: Compte): Promise<void> {
    if (this.modifs().length && this.selection()?.guid !== c.guid) {
      const ok = await this.confirm.confirm({
        title: 'Modifications non enregistrées',
        message: `Les droits de ${this.selection()?.nom} ont été modifiés sans être enregistrés. Les abandonner ?`,
        confirmLabel: 'Abandonner',
        variant: 'warning',
      });
      if (!ok) return;
    }
    this.selection.set(c);
    this.chargement.set(true);
    this.erreur.set(null);
    void this.router.navigate([], { queryParams: { compte: c.guid }, queryParamsHandling: 'merge', replaceUrl: true });
    this.api.get(c.guid, c.role).subscribe({
      next: (a) => this.appliquer(a),
      error: (err) => {
        this.chargement.set(false);
        this.acces.set(null);
        this.erreur.set(err?.status === 403 ? 'Réservé à l’Admin et à RH.' : 'Impossible de charger les droits de ce compte.');
      },
    });
  }

  verbe(e: UserAccessScreenDto, v: VerbeAcces) {
    return e.verbs.find((x) => x.verb === v) ?? null;
  }

  etat(e: UserAccessScreenDto, v: VerbeAcces): EtatException {
    return this.etats().get(action(e.id, v)) ?? 'herite';
  }

  aException(e: UserAccessScreenDto): boolean {
    return e.verbs.some((v) => this.etat(e, v.verb) !== 'herite');
  }

  aRetrait(e: UserAccessScreenDto): boolean {
    return e.verbs.some((v) => this.etat(e, v.verb) === 'retire');
  }

  // ── v190 : mêmes réglages que « Accès par rôle » ──────────────────────
  niveaux(e: UserAccessScreenDto): Niveau[] {
    return niveauxCompte(e);
  }

  niveau(e: UserAccessScreenDto): Niveau {
    return this.acces()?.admin ? this.niveaux(e).at(-1)! : niveauCompte(e, this.etats());
  }

  niveauDuRole(e: UserAccessScreenDto): Niveau {
    return niveauRole(e);
  }

  niveauOuvert(e: UserAccessScreenDto, n: Niveau): boolean {
    return niveauPossible(e, n);
  }

  titreNiveau(e: UserAccessScreenDto, n: Niveau): string {
    const r = niveauRole(e);
    if (n === r) return `${this.libelleNiveau[n]} — niveau du rôle ${this.acces()?.role}`;
    const ordre: readonly Niveau[] = ['Aucun', 'View', 'Act', 'Validate'];
    const sens = ordre.indexOf(n) < ordre.indexOf(r) ? 'retiré à' : 'ajouté à';
    return `${this.libelleNiveau[n]} — ${sens} ce compte (rôle : ${this.libelleNiveau[r]})`;
  }

  choisirNiveau(e: UserAccessScreenDto, n: Niveau): void {
    if (this.lectureSeule() || n === this.niveau(e) || !niveauPossible(e, n)) return;
    this.etats.set(choisirNiveau(e, this.etats(), n, this.portee(e)));
  }

  configurable(e: UserAccessScreenDto): boolean {
    return configurable(e);
  }

  configurer(e: UserAccessScreenDto): boolean {
    return !!this.acces()?.admin || configurerOuvert(e, this.etats());
  }

  /** « Configurer » donné par le rôle (on peut le retirer au compte). */
  configurerDuRole(e: UserAccessScreenDto): boolean {
    return !!this.verbe(e, 'Configure')?.role;
  }

  basculerConfigurer(e: UserAccessScreenDto): void {
    if (this.lectureSeule()) return;
    this.etats.set(basculerConfigurer(e, this.etats(), this.portee(e)));
  }

  aAjout(e: UserAccessScreenDto): boolean {
    return aAjout(e, this.etats());
  }

  portee(e: UserAccessScreenDto): PlatformScope {
    return this.portees().get(e.id) ?? 'Self';
  }

  porteeDuRole(e: UserAccessScreenDto): string {
    const p = porteeRole(e);
    return p ? (this.libellePerimetre[p] ?? p) : '';
  }

  /** v191 — Le périmètre s'applique à tous les droits ouverts de la rubrique pour ce compte. */
  choisirPortee(e: UserAccessScreenDto, p: PlatformScope): void {
    if (this.lectureSeule()) return;
    const m = new Map(this.portees());
    m.set(e.id, p);
    this.portees.set(m);
    this.etats.set(choisirPortee(e, this.etats(), p));
  }

  modifieRubrique(e: UserAccessScreenDto): boolean {
    return this.modifs().some((c) => c.action.startsWith(e.id + '.') && c.action.slice(e.id.length + 1).indexOf('.') < 0);
  }

  retablirRubrique(e: UserAccessScreenDto): void {
    const m = new Map(this.etats());
    for (const v of e.verbs) m.set(action(e.id, v.verb), 'herite');
    this.etats.set(m);
  }

  retablirTout(): void {
    const m = new Map(this.etats());
    for (const k of m.keys()) m.set(k, 'herite');
    this.etats.set(m);
  }

  annuler(): void {
    this.etats.set(new Map(this.initial()));
    this.portees.set(new Map(this.porteeInitiale()));
  }

  enregistrer(): void {
    const c = this.selection();
    const changes = this.modifs();
    if (!c || !changes.length || this.enregistrement()) return;
    this.enregistrement.set(true);
    this.api.update(c.guid, c.role, changes).subscribe({
      next: (a) => {
        this.enregistrement.set(false);
        this.appliquer(a);
        const r = new Map(this.resumes());
        const accordes = [...this.etats().values()].filter((x) => x === 'accorde').length;
        const retires = [...this.etats().values()].filter((x) => x === 'retire').length;
        if (accordes + retires) r.set(c.guid, { subjectId: c.guid, accordes, retires, modifieLe: new Date().toISOString() });
        else r.delete(c.guid);
        this.resumes.set(r);
        this.toast.success(`Droits de ${c.nom} enregistrés (${changes.length} modification(s)). Effet à la prochaine page ouverte par ce compte.`);
      },
      error: (err) => {
        this.enregistrement.set(false);
        this.toast.error(err?.error?.message ?? err?.error?.error ?? 'Enregistrement impossible.');
      },
    });
  }

  /** v60 — Ouvre les droits de cet administrateur (Super Admin). */
  ouvrirDroitsAdmin(subjectId: string): void {
    void this.router.navigate(['/admin'], { queryParams: { section: 'admins', admin: subjectId.toLowerCase(), compte: null } });
  }

  initiales(nom: string): string {
    return nom.split(/\s+/).filter(Boolean).slice(0, 2).map((p) => p[0]!.toUpperCase()).join('');
  }

  resume(c: Compte): UserAccessSummaryDto | undefined {
    return this.resumes().get(c.guid);
  }

  private appliquer(a: UserAccessDto): void {
    const etats = etatsDepuis(a.screens);
    const portees = porteesDepuis(a.screens);
    this.acces.set(a);
    this.initial.set(etats);
    this.etats.set(new Map(etats));
    this.porteeInitiale.set(portees);
    this.portees.set(new Map(portees));
    this.chargement.set(false);
  }

  private versCompte(u: User): Compte {
    return {
      guid: u.guid.toLowerCase(),
      nom: `${(u.lastName ?? '').toUpperCase()} ${u.firstName ?? ''}`.trim(),
      email: u.email ?? '',
      role: u.roleName ?? 'Employee',
      cellule: u.subServiceName ?? '',
      actif: u.isActive !== false,
    };
  }
}
