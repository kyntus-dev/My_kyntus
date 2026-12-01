import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { RouterLink } from '@angular/router';
import {
  cochable, etatRetrait, groupesParClic, idsCochables, libelleType,
  type GroupeClic, type RestaurationRetraits, type RetraitReconciliation,
} from './admin-org-sync.util';

interface ReconcileVerify {
  directoryActiveEmployees: number;
  directoryInactiveEmployees: number;
  orgPoles: number;
  orgCellules: number;
  orgServices: number;
  employeesWithUnmappedOrgRefs: number;
  planningActiveUsers?: number | null;
  primeEmployeeCount?: number | null;
  orphansInPlanningNotDirectory?: number | null;
  orphansInPrimeNotDirectory?: number | null;
  ok?: boolean;
  /** v73 — Services que l'annuaire n'a pas pu interroger : la vérification est alors incomplète. */
  unreachableServices?: string[] | null;
}

@Component({
  selector: 'app-admin-org-sync',
  standalone: true,
  imports: [RouterLink],
  template: `
    <div class="sync-card">
      <p class="sync-lead">
        Miroir organisation Planning ↔ Directory.
        <a routerLink="/organisation">Ouvrir la structure</a>
        ·
        <a routerLink="/departements-metier">Départements métier</a>
      </p>
      @if (loading()) {
        <p class="sync-muted">Vérification en cours…</p>
      } @else if (error()) {
        <p class="sync-err">{{ error() }}</p>
      } @else if (verify(); as v) {
        <!-- v73 — Un service injoignable ne vaut plus « alignée » : on le dit, au lieu de laisser
             croire que tout va bien alors que rien n'a pu être vérifié. -->
        <p
          class="sync-status"
          [class.ok]="v.ok !== false && !injoignables(v).length"
          [class.ko]="v.ok === false && !injoignables(v).length"
          [class.warn]="injoignables(v).length > 0">
          Réconciliation :
          {{
            injoignables(v).length
              ? 'non vérifiée — ' + injoignables(v).join(' et ') + ' injoignable(s)'
              : v.ok === false
                ? 'écarts détectés'
                : 'alignée'
          }}
        </p>
        @if (injoignables(v).length) {
          <p class="sync-muted">
            Les compteurs de ces services n'ont pas pu être lus : l'absence d'écart affichée
            ci-dessous ne prouve rien. Vérifiez que les conteneurs tournent, puis relancez.
          </p>
        }
        <ul class="sync-kpis">
          <li>Employés actifs Directory : {{ v.directoryActiveEmployees }}</li>
          <li>Employés inactifs Directory : {{ v.directoryInactiveEmployees }}</li>
          <li>Pôles / cellules / services : {{ v.orgPoles }} / {{ v.orgCellules }} / {{ v.orgServices }}</li>
          <li>Références org non mappées : {{ v.employeesWithUnmappedOrgRefs }}</li>
          @if (v.planningActiveUsers != null) {
            <li>Utilisateurs Planning actifs : {{ v.planningActiveUsers }}</li>
          }
          @if (v.primeEmployeeCount != null) {
            <li>Employés Prime : {{ v.primeEmployeeCount }}</li>
          }
          @if (v.orphansInPlanningNotDirectory != null) {
            <li>Orphelins Planning (absents Directory) : {{ v.orphansInPlanningNotDirectory }}</li>
          }
          @if (v.orphansInPrimeNotDirectory != null) {
            <li>Orphelins Prime (absents Directory) : {{ v.orphansInPrimeNotDirectory }}</li>
          }
        </ul>
      }
      <button type="button" class="sync-btn" [disabled]="running()" (click)="reconcile()">
        {{ running() ? 'Réconciliation…' : 'Lancer la réconciliation' }}
      </button>
      <p class="sync-muted sync-note">
        Le bouton aligne les fiches entre l'annuaire, le Planning et Prime. Depuis la v94, il ne retire plus
        aucun responsable : plusieurs RP, superviseurs, référents ou pilotes peuvent rester inscrits sur le même nœud.
      </p>
      @if (report()) {
        <p class="sync-muted">{{ report() }}</p>
      }
    </div>

    <!-- v94 — Ce que les clics précédents avaient retiré, et la réinscription à l'identique. -->
    <section class="sync-card sync-retraits" aria-labelledby="retraits-titre">
      <h3 id="retraits-titre">Responsables retirés par la réconciliation</h3>
      <p class="sync-muted">
        Jusqu'à la v93, chaque clic sur « Lancer la réconciliation » ne gardait qu'un responsable par pôle, cellule ou
        service et retirait les autres. Cochez les lignes à réinscrire : chaque responsabilité est rouverte telle
        qu'elle était, sans rien retirer à personne, et le Planning, Prime et les Congés sont mis à jour.
      </p>
      @if (retraitsChargement()) {
        <p class="sync-muted">Chargement…</p>
      } @else if (retraitsErreur()) {
        <p class="sync-err">{{ retraitsErreur() }}</p>
      } @else if (!groupes().length) {
        <p class="sync-muted">Aucun retrait enregistré.</p>
      } @else {
        @for (g of groupes(); track g.clic; let premier = $first) {
          <details class="sync-groupe" [open]="premier">
            <summary>
              <strong>Clic du {{ g.libelle }}</strong>
              <span class="sync-muted"> — {{ g.lignes.length }} retrait(s), {{ g.aReinscrire }} à réinscrire</span>
            </summary>
            @if (g.aReinscrire) {
              <div class="sync-actions-groupe">
                <button type="button" class="sync-lien" (click)="toutCocher(g, true)">Tout cocher</button>
                <button type="button" class="sync-lien" (click)="toutCocher(g, false)">Tout décocher</button>
              </div>
            }
            <div class="sync-table-wrap">
              <table class="sync-table">
                <thead>
                  <tr><th></th><th>Personne</th><th>Responsabilité</th><th>Nœud</th><th>Reste en place</th><th>État</th></tr>
                </thead>
                <tbody>
                  @for (l of g.lignes; track l.historiqueId) {
                    <tr [class.is-coche]="coche(l)">
                      <td>
                        @if (peutCocher(l)) {
                          <input type="checkbox" [checked]="coche(l)" (change)="basculer(l)"
                                 [attr.aria-label]="'Réinscrire ' + l.personne + ' sur ' + l.noeud" />
                        }
                      </td>
                      <td>{{ l.personne }}</td>
                      <td>{{ type(l.type) }}</td>
                      <td>{{ l.noeud }}</td>
                      <td class="sync-muted">{{ l.resteEnPlace || '—' }}</td>
                      <td><span class="sync-etat" [attr.data-ton]="etat(l.etat).ton">{{ etat(l.etat).libelle }}</span></td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          </details>
        }
        <div class="sync-pied">
          @if (!confirmation()) {
            <button type="button" class="sync-btn" [disabled]="!selection().size || restauration()" (click)="confirmation.set(true)">
              Réinscrire la sélection ({{ selection().size }})
            </button>
          } @else {
            <span>Réinscrire {{ selection().size }} responsabilité(s) ?</span>
            <button type="button" class="sync-btn" [disabled]="restauration()" (click)="restaurer()">
              {{ restauration() ? 'Réinscription…' : 'Confirmer' }}
            </button>
            <button type="button" class="sync-lien" [disabled]="restauration()" (click)="confirmation.set(false)">Annuler</button>
          }
        </div>
        @if (bilan()) {
          <p class="sync-bilan" role="status">{{ bilan() }}</p>
        }
      }
    </section>
  `,
  styles: [`
    .sync-card { border: 1px solid var(--border-color); background: var(--bg-card); border-radius: 0.875rem; padding: 18px; }
    .sync-lead, .sync-muted { color: var(--text-muted); font-size: 0.88rem; }
    .sync-lead a { color: var(--electric-blue); }
    .sync-err { color: #f43f5e; }
    .sync-status { font-size: 0.88rem; font-weight: 600; margin: 0 0 8px; }
    .sync-status.ok { color: #10b981; }
    .sync-status.ko { color: #f43f5e; }
    .sync-status.warn { color: #d97706; }
    .sync-kpis { color: var(--text-primary); font-size: 0.9rem; padding-left: 1.1rem; }
    .sync-btn {
      margin-top: 12px; border: 1px solid var(--blue-600); background: color-mix(in srgb, var(--blue-600) 15%, var(--bg-card));
      color: var(--electric-blue); border-radius: 0.5rem; padding: 8px 14px; cursor: pointer;
    }
    .sync-btn:disabled { opacity: 0.6; cursor: not-allowed; }
    .sync-note { margin: 10px 0 0; }
    .sync-retraits { margin-top: 16px; }
    .sync-retraits h3 { margin: 0 0 6px; font-size: 1rem; color: var(--text-primary); }
    .sync-groupe { border-top: 1px solid var(--border-color); padding: 10px 0; }
    .sync-groupe summary { cursor: pointer; color: var(--text-primary); font-size: 0.9rem; }
    .sync-actions-groupe { display: flex; gap: 12px; margin: 8px 0; }
    .sync-lien { background: none; border: 0; padding: 4px 0; color: var(--electric-blue); font-weight: 600; cursor: pointer; font-size: 0.85rem; }
    .sync-lien:disabled { opacity: 0.5; cursor: not-allowed; }
    .sync-table-wrap { overflow-x: auto; }
    .sync-table { width: 100%; border-collapse: collapse; font-size: 0.85rem; color: var(--text-primary); }
    .sync-table th { text-align: left; font-size: 0.75rem; color: var(--text-muted); font-weight: 600; padding: 6px 8px; border-bottom: 1px solid var(--border-color); }
    .sync-table td { padding: 6px 8px; border-bottom: 1px solid var(--border-color); vertical-align: middle; }
    .sync-table tr.is-coche td { background: color-mix(in srgb, var(--electric-blue) 7%, transparent); }
    .sync-etat { display: inline-block; padding: 2px 8px; border-radius: 999px; font-size: 0.75rem; font-weight: 600;
      background: var(--surface-2, rgba(148,163,184,.15)); color: var(--text-muted); white-space: nowrap; }
    .sync-etat[data-ton='warn'] { background: var(--warning-bg, #fffbeb); color: var(--warning-text, #92400e); }
    .sync-etat[data-ton='ok'] { background: var(--success-bg, #ecfdf5); color: var(--success-text, #065f46); }
    .sync-pied { display: flex; align-items: center; gap: 12px; flex-wrap: wrap; margin-top: 12px; font-size: 0.9rem; color: var(--text-primary); }
    .sync-pied .sync-btn { margin-top: 0; }
    .sync-bilan { margin: 10px 0 0; font-size: 0.9rem; color: var(--text-primary); }
  `],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminOrgSyncComponent implements OnInit {
  private readonly http = inject(HttpClient);
  readonly loading = signal(true);
  readonly running = signal(false);
  readonly error = signal('');
  readonly verify = signal<ReconcileVerify | null>(null);

  /**
   * v73 — Services que l'annuaire n'a pas pu interroger. Le serveur les nomme ; pour une réponse
   * antérieure à la v73, on les déduit des compteurs restés vides.
   */
  injoignables(v: ReconcileVerify): string[] {
    if (v.unreachableServices?.length) return [...v.unreachableServices];
    const manquants: string[] = [];
    if (v.planningActiveUsers == null && v.orphansInPlanningNotDirectory == null) manquants.push('Planning');
    if (v.primeEmployeeCount == null && v.orphansInPrimeNotDirectory == null) manquants.push('Prime');
    return manquants;
  }
  readonly report = signal('');

  // ─── v94 — Responsables retirés par la réconciliation ───
  readonly retraits = signal<RetraitReconciliation[]>([]);
  readonly retraitsChargement = signal(true);
  readonly retraitsErreur = signal('');
  readonly selection = signal<ReadonlySet<string>>(new Set());
  readonly confirmation = signal(false);
  readonly restauration = signal(false);
  readonly bilan = signal('');
  readonly groupes = computed<GroupeClic[]>(() => groupesParClic(this.retraits()));
  readonly type = libelleType;
  readonly etat = etatRetrait;
  readonly peutCocher = cochable;

  ngOnInit(): void {
    void this.load();
    void this.chargerRetraits(true);
  }

  /** Liste des retraits ; au premier affichage, les lignes du clic le plus récent sont cochées. */
  async chargerRetraits(preselection = false): Promise<void> {
    this.retraitsChargement.set(true);
    try {
      const liste = await firstValueFrom(this.http.get<RetraitReconciliation[]>('/api/directory/reconcile/retraits'));
      this.retraits.set(liste ?? []);
      const recent = this.groupes()[0];
      this.selection.set(new Set(preselection && recent ? idsCochables(recent) : []));
      this.retraitsErreur.set('');
    } catch {
      this.retraitsErreur.set('Liste des retraits indisponible.');
    } finally {
      this.retraitsChargement.set(false);
    }
  }

  coche(l: RetraitReconciliation): boolean {
    return this.selection().has(l.historiqueId);
  }

  basculer(l: RetraitReconciliation): void {
    const s = new Set(this.selection());
    if (s.has(l.historiqueId)) s.delete(l.historiqueId);
    else if (cochable(l)) s.add(l.historiqueId);
    this.selection.set(s);
    this.confirmation.set(false);
  }

  toutCocher(g: GroupeClic, oui: boolean): void {
    const s = new Set(this.selection());
    for (const id of idsCochables(g)) {
      if (oui) s.add(id);
      else s.delete(id);
    }
    this.selection.set(s);
    this.confirmation.set(false);
  }

  async restaurer(): Promise<void> {
    const ids = [...this.selection()];
    if (!ids.length) return;
    this.restauration.set(true);
    try {
      const r = await firstValueFrom(
        this.http.post<RestaurationRetraits>('/api/directory/reconcile/retraits/restaurer', { historiqueIds: ids }));
      this.bilan.set(
        `${r.reinscrits} responsabilité(s) réinscrite(s)`
        + (r.ignores ? `, ${r.ignores} ignorée(s) car la situation a changé depuis.` : '.')
        + ' Les périmètres sont à jour dans la minute.');
      this.confirmation.set(false);
      await this.chargerRetraits(false);
    } catch {
      this.bilan.set('La réinscription n’a pas pu être faite : rien n’a été modifié.');
    } finally {
      this.restauration.set(false);
    }
  }

  async load(): Promise<void> {
    this.loading.set(true);
    try {
      this.verify.set(await firstValueFrom(this.http.get<ReconcileVerify>('/api/directory/reconcile/verify')));
      this.error.set('');
    } catch {
      this.error.set('Vérification indisponible.');
    } finally {
      this.loading.set(false);
    }
  }

  async reconcile(): Promise<void> {
    this.running.set(true);
    try {
      const result = await firstValueFrom(this.http.post<Record<string, unknown>>('/api/directory/reconcile', {}));
      this.report.set(JSON.stringify(result));
      await this.load();
    } catch {
      this.error.set('Réconciliation impossible.');
    } finally {
      this.running.set(false);
    }
  }
}
