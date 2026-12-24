import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import * as XLSX from 'xlsx';
import { PlanningManuelApiService } from '../../core/services/planning-manuel.service';
import { KyntusToastService } from '../../shared/components/ui/kyntus-toast.service';
import { KyntusConfirmService } from '../../shared/components/kyntus-confirm/kyntus-confirm.service';
import { formatHttpErrorMessage } from '../../core/lib/http-error-message.util';
import {
  type ImportPlanning,
  type PlanningManuelEquipe,
  type PlanningManuelJour,
  type PlanningManuelMois,
  casesModifiees,
  colonnesMois,
  grouperLignes,
  lireImport,
  normaliserCase,
  resumeEnvoi,
  versModele,
} from './planning-manuel.util';

const MOIS = ['janvier', 'février', 'mars', 'avril', 'mai', 'juin', 'juillet', 'août', 'septembre', 'octobre', 'novembre', 'décembre'];

/**
 * v131 — Planning Facturation saisi à la main, sur le modèle Excel (un mois, une ligne par agent).
 * Le référent technique, le superviseur et le chef de projet (et Admin / RH) saisissent ; l'équipe voit tout
 * en lecture. Congés, arrêts et absences de Présence s'affichent sur la case (l'agent n'est pas attendu).
 */
@Component({
  selector: 'app-planning-manuel',
  standalone: true,
  imports: [FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
  <div class="ku-page pm">
    <header class="ku-hero">
      <div>
        <p class="ku-hero-eyebrow">Planification › saisi à la main</p>
        <h1 class="ku-hero-title">Planning {{ equipe()?.nom ?? 'Facturation' }}</h1>
        <p class="ku-hero-sub">{{ mois()?.journee ?? '' }} Congés, arrêts maladie et absences s'affichent en orange : l'agent n'est pas
          attendu ces jours-là. Le planning publié sert aux retards, aux heures et à la paie, comme les autres plannings.</p>
      </div>
      <div class="ku-hero-actions">
        @if (equipes().length > 1) {
          <select class="ku-input" [ngModel]="equipeId()" (ngModelChange)="choisirEquipe(+$event)" aria-label="Équipe">
            @for (e of equipes(); track e.id) { <option [value]="e.id">{{ e.nom }} ({{ e.agents }})</option> }
          </select>
        }
        <button type="button" class="ku-btn" (click)="decaler(-1)" [disabled]="chargement()" aria-label="Mois précédent">‹</button>
        <span class="pm-mois">{{ libelleMois() }}</span>
        <button type="button" class="ku-btn" (click)="decaler(1)" [disabled]="chargement()" aria-label="Mois suivant">›</button>
        <button type="button" class="ku-btn" (click)="exporter()" [disabled]="!mois()">Exporter (Excel)</button>
        @if (mois()?.peutModifier) {
          <label class="ku-btn" [class.pm-off]="envoi()">Importer le modèle Excel
            <input type="file" accept=".xlsx,.xls" hidden (change)="importer($event)" />
          </label>
          <button type="button" class="ku-btn ku-btn--primary" (click)="enregistrer()" [disabled]="!aEnvoyer().length || envoi()">
            {{ envoi() ? 'Enregistrement…' : 'Enregistrer (' + aEnvoyer().length + ')' }}
          </button>
          <!-- v196 : « Enregistrer » n'envoie rien ; ce bouton envoie le planning par e-mail à chaque agent. -->
          <button type="button" class="ku-btn" (click)="envoyerParEmail()" [disabled]="envoi() || chargement()"
                  title="Envoie à chaque agent son planning des semaines non terminées de ce mois">
            {{ envoiEmail() ? 'Envoi…' : 'Envoyer par e-mail' }}
          </button>
        }
      </div>
    </header>

    @if (erreur()) { <div class="ku-alert ku-alert--danger"><div><p>{{ erreur() }}</p></div></div> }
    @if (!chargement() && equipes().length === 0 && !erreur()) {
      <div class="ku-alert"><div><p>Aucun planning saisi à la main ne vous concerne.</p></div></div>
    }
    @if (rapport(); as r) {
      <div class="ku-alert" [class.ku-alert--warning]="r.erreurs.length > 0">
        <div>
          <p><b>{{ r.titre }}</b></p>
          @for (e of r.erreurs.slice(0, 12); track $index) { <p class="pm-err">{{ e }}</p> }
          @if (r.erreurs.length > 12) { <p class="pm-err">… et {{ r.erreurs.length - 12 }} autre(s).</p> }
        </div>
      </div>
    }

    @if (mois(); as m) {
      @if (m.peutModifier) {
        <p class="ku-muted pm-aide">Saisissez l'heure d'arrivée (9h30, 10h…), OFF ou Férié, puis « Enregistrer ». Le dimanche ne peut être que OFF.
          Une case grisée est déjà déclarée ou planifiée dans une autre équipe.</p>
      }
      <!-- data-ky-no-liste : pas de barre de recherche automatique sur cette grille (modèle Excel). -->
      <div class="pm-wrap" data-ky-no-liste>
        <table class="pm-table">
          <thead>
            <tr>
              <th class="pm-nom pm-coin"></th>
              @for (s of semaines(); track s.debut) { <th class="pm-sem" [attr.colspan]="s.jours">{{ s.libelle }}</th> }
            </tr>
            <tr>
              <th class="pm-nom">Collaborateur</th>
              @for (c of colonnes(); track c.jour) {
                <th class="pm-jour" [class.pm-debut]="c.debutSemaine" [class.pm-dim]="c.dimanche">{{ c.numero }}/{{ numeroMoisAffiche() }}<br /><span class="pm-ini">{{ c.initiale }}</span></th>
              }
            </tr>
          </thead>
          <tbody>
            <!-- v141 : blocs comme le modèle Excel (Bytel bleu marine, Orange orange, encadrement gris). -->
            @for (g of groupes(); track g.cle) {
              <tr class="pm-grp"><th class="pm-nom" [class]="'pm-nom pm-grp-nom pm-t-' + g.teinte">{{ g.libelle }} · {{ g.lignes.length }}</th>
                <td class="pm-grp-fond" [attr.colspan]="colonnes().length"></td></tr>
              @for (l of g.lignes; track l.userId) {
                <tr [class.pm-moi]="l.estMoi">
                  <th class="pm-nom" [class]="'pm-nom pm-t-' + g.teinte">{{ l.nom }}</th>
                  @for (j of l.jours; track j.jour; let i = $index) {
                    <td [class]="classe(l.userId, j)" [class.pm-debut]="colonnes()[i]?.debutSemaine"
                        [attr.title]="titre(j)">
                      @if (m.peutModifier && !j.verrouillee) {
                        <input class="pm-case" list="pm-valeurs" [ngModel]="valeur(l.userId, j)" (change)="saisir(l.userId, j, $any($event.target).value)"
                               [attr.aria-label]="l.nom + ' ' + j.jour" />
                      } @else {
                        {{ valeur(l.userId, j) }}
                      }
                    </td>
                  }
                </tr>
              }
            }
          </tbody>
        </table>
        <datalist id="pm-valeurs"><option value="9h30"></option><option value="OFF"></option><option value="Férié"></option></datalist>
      </div>
      <p class="ku-muted pm-legende"><span class="pm-l pm-travail"></span> travaillé · <span class="pm-l pm-off-l"></span> OFF ·
        <span class="pm-l pm-ferie"></span> férié · <span class="pm-l pm-absent"></span> congé / absence · <span class="pm-l pm-modif"></span> modifié, à enregistrer</p>
    }
  </div>`,
  styles: [`
    .pm-mois { min-width: 130px; text-align: center; font-weight: 600; align-self: center; }
    /* v137 — Grille au format du modèle Excel : cases lisibles, couleurs pleines, en-têtes figés. */
    .pm-wrap { overflow: auto; max-height: 74vh; border: 1px solid var(--border-color); border-radius: 10px; background: var(--bg-card); }
    .pm-table { border-collapse: separate; border-spacing: 0; font-size: 12.5px; }
    .pm-table th, .pm-table td { border-right: 1px solid var(--border-color); border-bottom: 1px solid var(--border-color);
      padding: 0; text-align: center; min-width: 58px; height: 32px; white-space: nowrap; }
    .pm-table thead th { position: sticky; top: 0; background: var(--bg-card); z-index: 2; font-weight: 600; }
    .pm-table thead tr:nth-child(2) th { top: 28px; height: 38px; line-height: 1.15; }
    .pm-table thead tr:first-child th { height: 28px; }
    .pm-nom { position: sticky; left: 0; background: var(--bg-card); z-index: 3; text-align: left !important;
      min-width: 220px; padding: 0 10px !important; font-weight: 600; }
    .pm-table thead .pm-nom { z-index: 4; }
    .pm-sem { font-weight: 700; color: var(--ky-blue, #2563eb); border-left: 2px solid var(--text-muted) !important; }
    .pm-debut { border-left: 2px solid var(--text-muted) !important; }
    .pm-jour { font-size: 11.5px; }
    .pm-ini { color: var(--text-muted); font-weight: 400; }
    .pm-dim { background: color-mix(in srgb, var(--text-muted) 12%, var(--bg-card)); }
    /* v141 : les styles globaux des champs (.ks-content input … !important) rétrécissaient les cases :
       règles renforcées, comme le planning IT. La case occupe toute la cellule, texte centré lisible. */
    .pm-table.pm-table td { padding: 0 !important; }
    .pm-table td input.pm-case.pm-case.pm-case.pm-case {
      box-sizing: border-box !important; display: block !important; width: 100% !important; min-width: 0 !important;
      height: 32px !important; margin: 0 !important; padding: 0 2px !important; border: 0 !important; border-radius: 0 !important;
      background: transparent !important; box-shadow: none !important; text-align: center !important;
      font: inherit !important; font-weight: 600 !important; color: inherit !important; line-height: 32px !important; cursor: text; }
    .pm-table td input.pm-case.pm-case.pm-case.pm-case:focus {
      outline: 2px solid #2563eb !important; outline-offset: -2px; background: var(--bg-card) !important; }
    .pm-table td input.pm-case::-webkit-calendar-picker-indicator { display: none !important; }
    /* v141 : couleurs du modèle Excel. */
    .pm-table thead th { background: #002060 !important; color: #fff !important; }
    .pm-table thead .pm-ini { color: #c7d2fe; }
    .pm-table thead .pm-sem { color: #fff !important; }
    .pm-t-bytel { background: #002060 !important; color: #fff !important; }
    .pm-t-orange { background: #ffc000 !important; color: #1f2937 !important; }
    .pm-t-encadrement { background: #8497b0 !important; color: #fff !important; }
    .pm-t-autre { background: #e2e8f0 !important; color: #1f2937 !important; }
    .pm-grp th.pm-grp-nom { font-size: 11.5px; text-transform: uppercase; letter-spacing: .04em; height: 24px; }
    .pm-grp-fond { background: color-mix(in srgb, var(--text-muted) 8%, var(--bg-card)); height: 24px; }
    .pm-travail { background: var(--bg-card); }
    .pm-off-l, .pm-off-c { background: #fff2cc; color: #7c5e10; }
    .pm-ferie { background: color-mix(in srgb, #7c3aed 16%, var(--bg-card)); }
    .pm-absent { background: color-mix(in srgb, #f59e0b 30%, var(--bg-card)); }
    .pm-modif { outline: 2px solid #2563eb; outline-offset: -2px; }
    .pm-verrou { opacity: .65; }
    .pm-moi .pm-nom { font-weight: 700; }
    .pm-l { display: inline-block; width: 14px; height: 10px; border: 1px solid var(--border-color); vertical-align: middle; }
    .pm-err { margin: 2px 0; font-size: 12px; }
    .pm-aide, .pm-legende { font-size: 12px; margin: 6px 0; }
    .pm-off { pointer-events: none; opacity: .6; }
  `],
})
export class PlanningManuelComponent implements OnInit {
  private readonly api = inject(PlanningManuelApiService);
  private readonly toast = inject(KyntusToastService);
  private readonly confirm = inject(KyntusConfirmService);

  readonly equipes = signal<PlanningManuelEquipe[]>([]);
  readonly equipeId = signal<number | null>(null);
  readonly annee = signal(new Date().getFullYear());
  readonly numeroMois = signal(new Date().getMonth() + 1);
  readonly mois = signal<PlanningManuelMois | null>(null);
  readonly saisies = signal<Map<string, string>>(new Map());
  readonly chargement = signal(true);
  readonly envoi = signal(false);
  readonly erreur = signal<string | null>(null);
  readonly rapport = signal<{ titre: string; erreurs: string[] } | null>(null);

  readonly equipe = computed(() => this.equipes().find((e) => e.id === this.equipeId()) ?? null);
  readonly colonnes = computed(() => colonnesMois(this.annee(), this.numeroMois()));
  readonly libelleMois = computed(() => `${MOIS[this.numeroMois() - 1]} ${this.annee()}`);
  readonly numeroMoisAffiche = computed(() => String(this.numeroMois()).padStart(2, '0'));
  /** En-tête des semaines (S-49, S-50…) sur toute leur largeur, comme le modèle Excel. */
  readonly semaines = computed(() => {
    const res: { debut: string; libelle: string; jours: number }[] = [];
    for (const c of this.colonnes()) {
      if (c.debutSemaine || !res.length) res.push({ debut: c.jour, libelle: c.semaine, jours: 0 });
      res[res.length - 1].jours++;
    }
    return res;
  });
  /** v141 : lignes regroupées comme le modèle Excel (Bytel, Orange, encadrement). */
  readonly groupes = computed(() => grouperLignes(this.mois()?.lignes ?? []));
  /** v196 — Envoi par e-mail en cours. */
  readonly envoiEmail = signal(false);
  readonly aEnvoyer = computed(() => (this.mois() ? casesModifiees(this.mois()!, this.saisies()) : []));

  async ngOnInit(): Promise<void> {
    try {
      const e = await firstValueFrom(this.api.equipes());
      this.equipes.set(e);
      if (e.length) {
        this.equipeId.set(e[0].id);
        await this.charger();
      }
    } catch (err) {
      this.erreur.set(formatHttpErrorMessage(err, 'Planning indisponible.'));
    } finally {
      this.chargement.set(false);
    }
  }

  async choisirEquipe(id: number): Promise<void> {
    if (!(await this.abandonnerModifs())) return;
    this.equipeId.set(id);
    await this.charger();
  }

  async decaler(n: number): Promise<void> {
    if (!(await this.abandonnerModifs())) return;
    const d = new Date(this.annee(), this.numeroMois() - 1 + n, 1);
    this.annee.set(d.getFullYear());
    this.numeroMois.set(d.getMonth() + 1);
    await this.charger();
  }

  private async charger(): Promise<void> {
    const id = this.equipeId();
    if (id === null) return;
    this.chargement.set(true);
    this.erreur.set(null);
    try {
      this.mois.set(await firstValueFrom(this.api.mois(id, this.annee(), this.numeroMois())));
      this.saisies.set(new Map());
    } catch (err) {
      this.mois.set(null);
      this.erreur.set(formatHttpErrorMessage(err, 'Planning indisponible.'));
    } finally {
      this.chargement.set(false);
    }
  }

  private async abandonnerModifs(): Promise<boolean> {
    if (!this.aEnvoyer().length) return true;
    return this.confirm.confirm({
      title: 'Modifications non enregistrées',
      message: `${this.aEnvoyer().length} case(s) modifiée(s) ne sont pas enregistrées. Les abandonner ?`,
      confirmLabel: 'Abandonner',
      variant: 'warning',
    });
  }

  valeur(userId: number, j: PlanningManuelJour): string {
    return this.saisies().get(`${userId}|${j.jour}`) ?? j.valeur;
  }

  saisir(userId: number, j: PlanningManuelJour, brut: string): void {
    const v = normaliserCase(brut);
    const m = new Map(this.saisies());
    if (v === null) {
      this.toast.error(`« ${brut} » : saisissez une heure (9h30), OFF ou Férié.`);
      m.delete(`${userId}|${j.jour}`);
    } else {
      m.set(`${userId}|${j.jour}`, v);
    }
    this.saisies.set(m);
  }

  classe(userId: number, j: PlanningManuelJour): string {
    const v = this.valeur(userId, j);
    const base = j.absence ? 'pm-absent' : v === 'OFF' ? 'pm-off-c' : v === 'Férié' ? 'pm-ferie' : 'pm-travail';
    const modif = this.saisies().has(`${userId}|${j.jour}`) && v !== j.valeur ? ' pm-modif' : '';
    return base + modif + (j.verrouillee ? ' pm-verrou' : '');
  }

  titre(j: PlanningManuelJour): string {
    return [j.absence, j.ferieNom ? `Férié : ${j.ferieNom}` : null, j.autre, j.verrouillee && !j.autre ? 'Journée déjà déclarée' : null]
      .filter(Boolean).join(' · ');
  }

  async enregistrer(): Promise<void> {
    const m = this.mois();
    const cases = this.aEnvoyer();
    if (!m || !cases.length || this.envoi()) return;
    this.envoi.set(true);
    try {
      const r = await firstValueFrom(this.api.saisir(m.equipeId, cases));
      this.rapport.set({ titre: `${r.appliquees} case(s) enregistrée(s)${r.erreurs.length ? `, ${r.erreurs.length} refusée(s)` : ''}.`, erreurs: r.erreurs });
      if (r.appliquees) this.toast.success('Planning enregistré et publié.');
      await this.charger();
    } catch (err) {
      this.toast.error(formatHttpErrorMessage(err, 'Enregistrement impossible.'));
    } finally {
      this.envoi.set(false);
    }
  }

  /** v196 — Envoie le planning par e-mail (semaines non terminées du mois affiché). Rien n'est modifié. */
  async envoyerParEmail(): Promise<void> {
    const m = this.mois();
    if (!m || this.envoi()) return;
    if (this.aEnvoyer().length) {
      this.toast.error(`Enregistrez d'abord les ${this.aEnvoyer().length} case(s) modifiée(s), puis envoyez.`);
      return;
    }
    const ok = await this.confirm.confirm({
      title: 'Envoyer le planning par e-mail',
      message: `Chaque agent de l'équipe ${m.equipe} recevra son planning des semaines de ${this.libelleMois()} qui ne sont pas terminées (horaires et pause). Envoyer ?`,
      confirmLabel: 'Envoyer',
    });
    if (!ok) return;
    this.envoi.set(true);
    this.envoiEmail.set(true);
    try {
      const semaines = await firstValueFrom(this.api.envoyer(m.equipeId, this.annee(), this.numeroMois()));
      this.rapport.set({ titre: `Planning envoyé par e-mail : ${resumeEnvoi(semaines)}.`, erreurs: [] });
      this.toast.success('Planning envoyé par e-mail.');
    } catch (err) {
      this.toast.error(formatHttpErrorMessage(err, 'Envoi impossible.'));
    } finally {
      this.envoi.set(false);
      this.envoiEmail.set(false);
    }
  }

  async importer(ev: Event): Promise<void> {
    const input = ev.target as HTMLInputElement;
    const f = input.files?.[0];
    input.value = '';
    const m = this.mois();
    if (!f || !m) return;
    let lu: ImportPlanning;
    try {
      const wb = XLSX.read(await f.arrayBuffer(), { type: 'array' });
      const aoa = XLSX.utils.sheet_to_json<unknown[]>(wb.Sheets[wb.SheetNames[0]], { header: 1, defval: '', raw: true });
      lu = lireImport(aoa, m.lignes, m.du, m.au);
    } catch (err) {
      this.toast.error(err instanceof Error ? err.message : 'Fichier illisible.');
      return;
    }
    const saisies = new Map(this.saisies());
    for (const c of lu.cases) saisies.set(`${c.userId}|${c.jour}`, c.valeur);
    this.saisies.set(saisies);
    const erreurs = [
      ...lu.inconnus.map((n) => `« ${n} » : pas dans l'équipe ${m.equipe}, ligne ignorée.`),
      ...lu.illisibles.map((t) => `Case illisible, ignorée : ${t}`),
    ];
    this.rapport.set({
      titre: `Fichier lu : ${this.aEnvoyer().length} case(s) différente(s) du planning actuel, à vérifier puis « Enregistrer ».`
        + (lu.horsMois ? ` ${lu.horsMois} case(s) hors de ${this.libelleMois()} ignorée(s) (changez de mois pour les importer).` : ''),
      erreurs,
    });
  }

  exporter(): void {
    const m = this.mois();
    if (!m) return;
    // v141 : export dans l'ordre de la grille (blocs du modèle).
    const ordre = { ...m, lignes: this.groupes().flatMap((g) => g.lignes) };
    const ws = XLSX.utils.aoa_to_sheet(versModele(ordre), { cellDates: true });
    const wb = XLSX.utils.book_new();
    XLSX.utils.book_append_sheet(wb, ws, 'Planning');
    XLSX.writeFile(wb, `Planning_${m.equipe}_${this.libelleMois().replace(' ', '_')}.xlsx`);
  }
}
