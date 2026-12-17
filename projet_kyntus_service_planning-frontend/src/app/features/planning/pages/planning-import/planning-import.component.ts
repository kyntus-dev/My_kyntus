import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { KY_TRAITEMENT } from '../../../../shared/components/ky-traitement/ky-traitement.components';
import type { KyCompteur, KyPuce } from '../../../../shared/components/ky-traitement/ky-traitement.util';
import { KyntusToastService } from '../../../../shared/components/ui/kyntus-toast.service';
import { KyntusConfirmService } from '../../../../shared/components/kyntus-confirm/kyntus-confirm.service';
import {
  PlanningImportService,
  type PlanningImportCase,
  type PlanningImportLigne,
  type PlanningImportResultat,
} from '../../../../core/services/planning-import.service';
import {
  ajouterJours,
  filtrerPeriode,
  isoJour,
  lireFeuilles,
  lundiDe,
  nombreCases,
  type CelluleBrute,
  type LectureImport,
} from '../../lib/planning-import.util';

type Filtre = 'tout' | 'modifiee' | 'erreur' | 'ignoree';

const JOURS = ['dim.', 'lun.', 'mar.', 'mer.', 'jeu.', 'ven.', 'sam.'];

/**
 * v167 — « Importer un planning Excel » : le planning réellement diffusé à l'équipe (fichier Excel fait hors de
 * l'application) remplace, pour les semaines passées, celui de l'application. Aperçu d'abord (rien n'est écrit),
 * puis remplacement des journées ; retards, présences et paie se recalculent contre ce planning.
 */
@Component({
  selector: 'app-planning-import',
  standalone: true,
  imports: [CommonModule, FormsModule, ...KY_TRAITEMENT],
  templateUrl: './planning-import.component.html',
  styleUrls: ['./planning-import.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlanningImportComponent {
  private readonly api = inject(PlanningImportService);
  private readonly toast = inject(KyntusToastService);
  private readonly confirm = inject(KyntusConfirmService);

  readonly aujourdhui = isoJour(new Date());
  /** Semaine utilisée pour une feuille sans ligne de dates (et repère de l'année) : par défaut la semaine dernière. */
  readonly semaine = signal(ajouterJours(lundiDe(isoJour(new Date())), -7));
  readonly fichier = signal<File | null>(null);
  readonly lecture = signal<LectureImport | null>(null);
  readonly du = signal('');
  readonly au = signal('');
  readonly resultat = signal<PlanningImportResultat | null>(null);
  readonly chargement = signal(false);
  readonly erreur = signal<string | null>(null);
  readonly filtre = signal<Filtre>('tout');

  readonly lignesEnvoyees = computed(() => {
    const l = this.lecture();
    return l ? filtrerPeriode(l.lignes, this.du(), this.au() && this.au() < this.aujourdhui ? this.au() : this.aujourdhui) : [];
  });
  readonly nbCases = computed(() => nombreCases(this.lignesEnvoyees()));

  readonly compteurs = computed<KyCompteur[]>(() => {
    const r = this.resultat();
    if (!r) return [];
    return [
      { label: 'Personnes reconnues', valeur: r.personnes, ton: 'info' },
      { label: r.applique ? 'Journées remplacées' : 'À remplacer', valeur: r.modifiees, ton: 'ok' },
      { label: 'Déjà identiques', valeur: r.identiques },
      { label: 'Erreurs', valeur: r.erreurs, ton: r.erreurs ? 'bad' : undefined },
    ];
  });

  readonly puces = computed<KyPuce[]>(() => {
    const r = this.resultat();
    const n = (s: PlanningImportCase['statut']) => (r?.lignes ?? []).filter((l) => l.jours.some((j) => j.statut === s)).length;
    return [
      { id: 'tout', label: 'Tout', n: r?.lignes.length ?? 0 },
      { id: 'modifiee', label: 'À remplacer', n: n('modifiee') },
      { id: 'erreur', label: 'Erreurs', n: n('erreur') },
      { id: 'ignoree', label: 'Ignorées', n: n('ignoree') },
    ];
  });

  readonly lignesAffichees = computed<PlanningImportLigne[]>(() => {
    const r = this.resultat();
    if (!r) return [];
    const f = this.filtre();
    return f === 'tout' ? r.lignes : r.lignes.filter((l) => l.jours.some((j) => j.statut === f));
  });

  async choisirFichier(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    input.value = '';
    if (!file) return;
    this.fichier.set(file);
    await this.lire();
  }

  /** Relit le fichier (changement de semaine de repère). */
  async lire(): Promise<void> {
    const file = this.fichier();
    if (!file) return;
    this.erreur.set(null);
    this.resultat.set(null);
    this.chargement.set(true);
    try {
      const feuilles = await lireClasseur(file);
      const lecture = lireFeuilles(feuilles, this.semaine());
      if (lecture.lignes.length === 0) {
        this.lecture.set(null);
        this.erreur.set('Aucune ligne « nom + horaires » trouvée dans ce fichier. Attendu : une ligne de dates, puis par personne une ligne d’arrivée (10h00, OFF, F…) et une ligne de pause.');
        return;
      }
      this.lecture.set(lecture);
      const jours = lecture.lignes.flatMap((l) => l.jours.map((j) => j.jour)).sort();
      this.du.set(jours[0]);
      this.au.set(jours[jours.length - 1] < this.aujourdhui ? jours[jours.length - 1] : this.aujourdhui);
      await this.apercu();
    } catch {
      this.lecture.set(null);
      this.erreur.set('Fichier illisible : enregistrez-le au format Excel (.xlsx) puis réessayez.');
    } finally {
      this.chargement.set(false);
    }
  }

  /** Aperçu : rien n'est écrit. */
  apercu(): Promise<void> {
    return this.envoyer(false);
  }

  async importer(): Promise<void> {
    const r = this.resultat();
    if (!r || r.modifiees === 0) return;
    const ok = await this.confirm.confirm({
      title: 'Remplacer le planning',
      message: `${r.modifiees} journée(s) de ${r.personnes} personne(s) vont être remplacées par celles du fichier. `
        + 'Retards, présences et paie seront recalculés contre ce planning. Les lignes en erreur ne sont pas touchées.',
      confirmLabel: 'Remplacer',
    });
    if (!ok) return;
    await this.envoyer(true);
  }

  private envoyer(appliquer: boolean): Promise<void> {
    const lignes = this.lignesEnvoyees();
    if (lignes.length === 0) {
      this.resultat.set(null);
      this.erreur.set('Aucune journée entre ces dates.');
      return Promise.resolve();
    }
    this.erreur.set(null);
    this.chargement.set(true);
    return new Promise((resolve) => {
      this.api.envoyer(lignes, appliquer).subscribe({
        next: (r) => {
          this.chargement.set(false);
          this.resultat.set(r);
          if (appliquer) {
            if (r.applique) this.toast.success(`${r.modifiees} journée(s) remplacée(s).`);
            else this.toast.error('Rien n’a été remplacé.');
          }
          resolve();
        },
        error: (e) => {
          this.chargement.set(false);
          this.erreur.set(e?.status === 403
            ? 'Vous ne pouvez pas importer de planning (droit « Générer le planning » retiré, ou aucune équipe dans votre périmètre).'
            : e?.error?.message ?? 'Import impossible pour le moment.');
          resolve();
        },
      });
    });
  }

  changerSemaine(valeur: string): void {
    if (!valeur) return;
    this.semaine.set(lundiDe(valeur));
    void this.lire();
  }

  jourCourt(iso: string): string {
    const [a, m, j] = iso.split('-').map(Number);
    return `${JOURS[new Date(a, m - 1, j).getDay()]} ${String(j).padStart(2, '0')}/${String(m).padStart(2, '0')}`;
  }

  ton(statut: PlanningImportCase['statut']): 'ok' | 'warn' | 'bad' | 'neutre' {
    return statut === 'modifiee' ? 'ok' : statut === 'erreur' ? 'bad' : statut === 'ignoree' ? 'warn' : 'neutre';
  }

  libelleStatut(statut: PlanningImportCase['statut']): string {
    return { modifiee: 'remplacée', identique: 'identique', ignoree: 'ignorée', erreur: 'erreur' }[statut];
  }
}

/**
 * Toutes les feuilles du classeur, ligne par ligne ; les cellules fusionnées secondaires sont vides (un « F » fusionné
 * sur les lignes arrivée et pause ne compte qu'une fois, un nom fusionné aussi).
 */
async function lireClasseur(file: File): Promise<CelluleBrute[][][]> {
  const mod = await import('exceljs');
  const ExcelJS = ((mod as unknown) as { default?: typeof import('exceljs') }).default ?? mod;
  const wb = new ExcelJS.Workbook();
  await wb.xlsx.load(await file.arrayBuffer());
  return wb.worksheets.map((sheet) => {
    const lignes: CelluleBrute[][] = [];
    sheet.eachRow({ includeEmpty: true }, (row, numero) => {
      const cellules: CelluleBrute[] = [];
      row.eachCell({ includeEmpty: true }, (cell, col) => {
        const secondaire = cell.isMerged && cell.master && cell.master.address !== cell.address;
        cellules[col - 1] = secondaire ? null : cell.value;
      });
      lignes[numero - 1] = cellules;
    });
    for (let i = 0; i < lignes.length; i++) lignes[i] = lignes[i] ?? [];
    return lignes;
  });
}
