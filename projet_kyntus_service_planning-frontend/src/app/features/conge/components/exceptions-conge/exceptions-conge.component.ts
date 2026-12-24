import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { CongeService, ExceptionCongeDto, ExceptionCongeRegle } from '../../../../core/services/conge.service';
import { UserService } from '../../../users/services/user.service';
import type { User } from '../../../users/users-module';
import { KyntusToastService } from '../../../../shared/components/ui/kyntus-toast.service';
import { libelleRegles, regleVide } from './exceptions-conge.util';

/**
 * v194 — Exceptions par collaborateur : hors périodes interdites, hors quota d'absents simultanés,
 * valide lui-même ses congés. Réglé par l'Admin ou la RH.
 */
@Component({
  selector: 'app-exceptions-conge',
  standalone: true,
  imports: [FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="ky-card exc">
      <h3>Exceptions par collaborateur</h3>
      <p class="hint">Pour un collaborateur précis : ignorer les périodes interdites, ignorer le quota d’absents simultanés,
        et/ou lui permettre de valider lui-même ses congés : sa demande est validée dès l’envoi. « Présence : sa ligne »
        = dans le tableau des présences, il ne voit que sa propre ligne (quel que soit son rôle).</p>

      <div class="exc-ajout">
        <input class="ky-input" list="exc-collabs" placeholder="Rechercher un collaborateur…" [ngModel]="recherche()"
               (ngModelChange)="recherche.set($event)" aria-label="Collaborateur" />
        <datalist id="exc-collabs">
          @for (u of propositions(); track u.guid) { <option [value]="libelle(u)"></option> }
        </datalist>
        <button type="button" class="ky-btn-secondary" [disabled]="!choisi() || occupe()" (click)="ajouter()">Ajouter</button>
      </div>

      @if (lignes().length === 0) {
        <p class="hint">Aucune exception.</p>
      } @else {
        <table class="exc-table">
          <thead><tr><th>Collaborateur</th><th>Hors périodes interdites</th><th>Hors quota</th><th>Valide ses congés</th><th>Présence : sa ligne</th><th>Motif</th><th></th></tr></thead>
          <tbody>
            @for (l of lignes(); track l.employeId) {
              <tr>
                <td><b>{{ l.nom || l.email }}</b>@if (l.nom && l.email) {<small>{{ l.email }}</small>}</td>
                <td><input type="checkbox" [checked]="l.sansPeriodesInterdites" (change)="basculer(l, 'sansPeriodesInterdites')" [disabled]="occupe()" aria-label="Hors périodes interdites" /></td>
                <td><input type="checkbox" [checked]="l.sansQuota" (change)="basculer(l, 'sansQuota')" [disabled]="occupe()" aria-label="Hors quota" /></td>
                <td><input type="checkbox" [checked]="l.valideSesConges" (change)="basculer(l, 'valideSesConges')" [disabled]="occupe()" aria-label="Valide ses congés" /></td>
                <td><input type="checkbox" [checked]="saLigne(l)" (change)="basculerPresence(l)" [disabled]="occupe() || !l.email" aria-label="Présence : sa ligne seulement" /></td>
                <td><input class="ky-input exc-motif" [ngModel]="l.motif ?? ''" (blur)="motif(l, $any($event.target).value)" [disabled]="occupe()" placeholder="Facultatif" aria-label="Motif" /></td>
                <td><button type="button" class="ky-btn-secondary" (click)="retirer(l)" [disabled]="occupe()">Retirer</button></td>
              </tr>
            }
          </tbody>
        </table>
      }
    </section>
  `,
  styles: [`
    .exc { margin-top: 2rem; padding: 1rem 1.25rem; }
    .exc h3 { font-size: 1rem; margin: 0 0 0.35rem; }
    .hint { color: var(--text-muted); font-size: 0.88rem; margin: 0 0 0.75rem; }
    .exc-ajout { display: flex; gap: 0.5rem; margin-bottom: 0.9rem; max-width: 560px; }
    .exc-ajout input { flex: 1; }
    .exc-table { width: 100%; border-collapse: collapse; font-size: 0.86rem; }
    .exc-table th { text-align: left; font-size: 0.72rem; text-transform: uppercase; color: var(--text-muted); padding: 0.4rem; }
    .exc-table td { padding: 0.45rem 0.4rem; border-top: 1px solid var(--border-color); vertical-align: middle; }
    .exc-table td small { display: block; color: var(--text-muted); }
    .exc-motif { min-width: 160px; }
  `],
})
export class ExceptionsCongeComponent implements OnInit {
  private readonly svc = inject(CongeService);
  private readonly users = inject(UserService);
  private readonly toast = inject(KyntusToastService);

  readonly lignes = signal<ExceptionCongeDto[]>([]);
  readonly comptes = signal<User[]>([]);
  readonly recherche = signal('');
  readonly occupe = signal(false);
  /** v197 — Adresses (minuscules) réglées « Présence : sa ligne seulement ». */
  readonly vuePersonnelle = signal<Set<string>>(new Set());

  readonly propositions = computed(() => {
    const q = this.recherche().trim().toLowerCase();
    const deja = new Set(this.lignes().map((l) => (l.email ?? '').toLowerCase()));
    return this.comptes()
      .filter((u) => !deja.has((u.email ?? '').toLowerCase()))
      .filter((u) => !q || this.libelle(u).toLowerCase().includes(q))
      .slice(0, 30);
  });
  readonly choisi = computed(() => this.comptes().find((u) => this.libelle(u) === this.recherche()) ?? null);

  ngOnInit(): void {
    this.charger();
    this.chargerPresence();
    this.users.getAllUsers().subscribe({ next: (u) => this.comptes.set(u ?? []), error: () => this.comptes.set([]) });
  }

  libelle(u: User): string {
    return `${u.lastName ?? ''} ${u.firstName ?? ''} — ${u.email ?? ''}`.trim();
  }

  async ajouter(): Promise<void> {
    const u = this.choisi();
    if (!u) return;
    // Ajout : les trois exceptions cochées ; on décoche ensuite ce qui ne s'applique pas.
    await this.enregistrer(u.guid, { sansPeriodesInterdites: true, sansQuota: true, valideSesConges: true, motif: null }, u.email,
      `Exception ajoutée pour ${u.firstName} ${u.lastName}.`);
    if (u.email) await this.definirPresence(u.email, true, null);
    this.recherche.set('');
  }

  basculer(l: ExceptionCongeDto, cle: 'sansPeriodesInterdites' | 'sansQuota' | 'valideSesConges'): void {
    const regle = { ...l, [cle]: !l[cle] };
    void this.enregistrer(l.employeId, regle, l.email ?? undefined,
      regleVide(regle) ? 'Exception retirée.' : `Exception mise à jour : ${libelleRegles(regle)}.`)
      .then(() => (regleVide(regle) && l.email && this.saLigne(l) ? this.definirPresence(l.email, false, null) : undefined));
  }

  saLigne(l: ExceptionCongeDto): boolean {
    return !!l.email && this.vuePersonnelle().has(l.email.trim().toLowerCase());
  }

  basculerPresence(l: ExceptionCongeDto): void {
    if (!l.email) return;
    const actif = !this.saLigne(l);
    void this.definirPresence(l.email, actif,
      actif ? 'Tableau de présence : il ne verra que sa ligne.' : 'Tableau de présence : vue habituelle de son rôle.');
  }

  private async definirPresence(email: string, actif: boolean, message: string | null): Promise<void> {
    this.occupe.set(true);
    try {
      await firstValueFrom(this.svc.putVuePersonnellePresence(email, actif));
      if (message) this.toast.success(message);
      this.chargerPresence();
    } catch (err: unknown) {
      const e = err as { error?: { message?: string } };
      this.toast.error(e?.error?.message || 'Réglage du tableau de présence non enregistré.');
    } finally {
      this.occupe.set(false);
    }
  }

  private chargerPresence(): void {
    this.svc.getVuePersonnellePresence().subscribe({
      next: (l) => this.vuePersonnelle.set(new Set((l ?? []).map((e) => e.trim().toLowerCase()))),
      error: () => this.vuePersonnelle.set(new Set()),
    });
  }

  motif(l: ExceptionCongeDto, valeur: string): void {
    if ((l.motif ?? '') === valeur.trim()) return;
    void this.enregistrer(l.employeId, { ...l, motif: valeur.trim() || null }, l.email ?? undefined, 'Motif enregistré.');
  }

  retirer(l: ExceptionCongeDto): void {
    void this.enregistrer(l.employeId, { sansPeriodesInterdites: false, sansQuota: false, valideSesConges: false, motif: null },
      l.email ?? undefined, 'Exception retirée.')
      .then(() => (l.email && this.saLigne(l) ? this.definirPresence(l.email, false, null) : undefined));
  }

  private async enregistrer(employeId: string, regle: ExceptionCongeRegle, email: string | undefined, message: string): Promise<void> {
    this.occupe.set(true);
    try {
      await firstValueFrom(this.svc.putExceptionConge(employeId, regle, email));
      this.toast.success(message);
      this.charger();
    } catch (err: unknown) {
      const e = err as { error?: { message?: string } };
      this.toast.error(e?.error?.message || 'Exception non enregistrée.');
    } finally {
      this.occupe.set(false);
    }
  }

  private charger(): void {
    this.svc.getExceptionsConge().subscribe({ next: (l) => this.lignes.set(l ?? []), error: () => this.lignes.set([]) });
  }
}
