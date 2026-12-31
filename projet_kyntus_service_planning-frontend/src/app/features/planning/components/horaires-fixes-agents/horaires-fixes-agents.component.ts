import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Clock, Plus, Save, Trash2 } from 'lucide';
import { LucideIconComponent } from '../../../../shared/lucide-icon.component';
import { HorairesFixesCellule, PlanningService } from '../../services/planning.service';
import {
  AUTRE_HORAIRE,
  LigneHoraireFixe,
  cleCreneau,
  creneauxDuJour,
  heuresDuChoix,
  nouvelleLigne,
  problemeSaisie,
  versEnvoi,
  versLigne,
} from './horaires-fixes.util';

/**
 * v219 — Horaires fixes : des agents de la cellule gardent toujours le même horaire, jusqu'à ce qu'on le modifie.
 * Les autres continuent leur rotation. Appliqué à la prochaine génération.
 */
@Component({
  selector: 'app-horaires-fixes-agents',
  imports: [FormsModule, LucideIconComponent],
  templateUrl: './horaires-fixes-agents.component.html',
  styleUrl: './horaires-fixes-agents.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class HorairesFixesAgentsComponent {
  private readonly planning = inject(PlanningService);

  readonly subServiceId = input.required<number>();
  readonly peutEnregistrer = input(false);
  /** Modèle enregistré : quand il change, les horaires proposés sont relus. */
  readonly modele = input<unknown>(null);

  readonly icons = { horloge: Clock, plus: Plus, save: Save, trash: Trash2 };
  readonly autre = AUTRE_HORAIRE;
  readonly cle = cleCreneau;

  readonly donnees = signal<HorairesFixesCellule | null>(null);
  readonly lignes = signal<LigneHoraireFixe[]>([]);
  readonly modifie = signal(false);
  readonly occupe = signal(false);
  readonly erreur = signal('');
  readonly succes = signal('');

  readonly creneauxSemaine = computed(() => creneauxDuJour(this.donnees()?.creneaux ?? [], false));
  readonly creneauxSamedi = computed(() => creneauxDuJour(this.donnees()?.creneaux ?? [], true));
  readonly resteDesAgents = computed(() => this.lignes().length < (this.donnees()?.agents.length ?? 0));

  constructor() {
    effect(() => {
      const id = this.subServiceId();
      this.modele();
      untracked(() => this.charger(id));
    });
  }

  private charger(id: number): void {
    const memeCellule = this.donnees()?.subServiceId === id;
    if (!memeCellule) {
      this.donnees.set(null);
      this.lignes.set([]);
      this.modifie.set(false);
      this.erreur.set('');
      this.succes.set('');
    }
    if (id <= 0) return;
    this.planning.getHorairesFixes(id).subscribe({
      next: (d) => {
        if (this.subServiceId() !== id) return;
        this.donnees.set(d);
        // Une saisie en cours n'est jamais perdue.
        if (!this.modifie()) this.lignes.set(d.horaires.map((h) => versLigne(h, d.creneaux)));
      },
      error: () => {
        if (this.subServiceId() === id) this.erreur.set('Impossible de charger les horaires fixes.');
      },
    });
  }

  /** Agents encore libres, plus celui de la ligne. */
  agentsPour(ligne: LigneHoraireFixe): { userId: number; nom: string }[] {
    const pris = new Set(this.lignes().filter((l) => l !== ligne).map((l) => Number(l.userId)));
    return (this.donnees()?.agents ?? []).filter((a) => !pris.has(a.userId));
  }

  private nom = (id: number): string => this.donnees()?.agents.find((a) => a.userId === id)?.nom ?? `Agent ${id}`;

  modifier(index: number, valeurs: Partial<LigneHoraireFixe>): void {
    this.lignes.update((ls) => ls.map((l, i) => (i === index ? { ...l, ...valeurs } : l)));
    this.touche();
  }

  choisirSemaine(index: number, valeur: string): void {
    const l = this.lignes()[index];
    this.modifier(index, { semaine: valeur, ...heuresDuChoix(valeur, l.debut, l.fin) });
  }

  choisirSamedi(index: number, valeur: string): void {
    const l = this.lignes()[index];
    const h = heuresDuChoix(valeur, l.samediDebut, l.samediFin);
    this.modifier(index, { samedi: valeur, samediDebut: h.debut, samediFin: h.fin });
  }

  ajouter(): void {
    this.lignes.update((ls) => [...ls, nouvelleLigne(ls[ls.length - 1], this.donnees()?.creneaux ?? [])]);
    this.touche();
  }

  retirer(index: number): void {
    this.lignes.update((ls) => ls.filter((_, i) => i !== index));
    this.touche();
  }

  private touche(): void {
    this.modifie.set(true);
    this.erreur.set('');
    this.succes.set('');
  }

  enregistrer(): void {
    const probleme = problemeSaisie(this.lignes(), this.nom);
    if (probleme) {
      this.erreur.set(probleme);
      return;
    }
    const id = this.subServiceId();
    this.occupe.set(true);
    this.erreur.set('');
    this.planning.saveHorairesFixes(id, versEnvoi(this.lignes())).subscribe({
      next: (d) => {
        this.occupe.set(false);
        if (this.subServiceId() !== id) return;
        this.modifie.set(false);
        this.donnees.set(d);
        this.lignes.set(d.horaires.map((h) => versLigne(h, d.creneaux)));
        this.succes.set('Horaires fixes enregistrés. Ils s’appliquent dès la prochaine génération.');
      },
      error: (e: { error?: { message?: string } }) => {
        this.occupe.set(false);
        this.erreur.set(e?.error?.message || 'Enregistrement impossible.');
      },
    });
  }
}
