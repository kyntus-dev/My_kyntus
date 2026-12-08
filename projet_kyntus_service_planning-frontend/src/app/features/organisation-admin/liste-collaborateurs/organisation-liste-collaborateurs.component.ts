import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import * as XLSX from 'xlsx';
import { OrgAdminApiService } from '../../../core/org/org-admin-api.service';
import { KyntusToastService } from '../../../shared/components/ui/kyntus-toast.service';
import { KyntusConfirmService } from '../../../shared/components/kyntus-confirm/kyntus-confirm.service';
import { PlatformAccessService } from '../../../core/platform-access/platform-access.service';
import {
  type FiltreAgents,
  type LigneCollaborateur,
  type ResultatReorganisation,
  filtrerAgents,
  libelleResponsables,
  lireLignes,
  nomsAConfirmer,
  synthese,
} from './liste-collaborateurs.util';

/**
 * v128 — Mise à jour de l'organisation depuis la liste des collaborateurs.
 * 1. Lecture du fichier (dans le navigateur) ; 2. aperçu calculé par l'annuaire, sans aucune écriture ;
 * 3. application après confirmation, puis nouvel aperçu pour vérifier que tout est en place.
 */
@Component({
  selector: 'app-organisation-liste-collaborateurs',
  standalone: true,
  imports: [FormsModule],
  templateUrl: './organisation-liste-collaborateurs.component.html',
  styleUrls: ['./organisation-liste-collaborateurs.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OrganisationListeCollaborateursComponent {
  readonly droits = inject(PlatformAccessService);
  private readonly api = inject(OrgAdminApiService);
  private readonly toast = inject(KyntusToastService);
  private readonly confirm = inject(KyntusConfirmService);

  readonly libelleResponsables = libelleResponsables;

  readonly fichier = signal<string | null>(null);
  readonly lignes = signal<LigneCollaborateur[]>([]);
  readonly resultat = signal<ResultatReorganisation | null>(null);
  readonly journal = signal<{ lignes: string[]; erreurs: string[] } | null>(null);
  readonly loading = signal(false);
  readonly enCours = signal(false);
  readonly erreur = signal<string | null>(null);
  readonly filtre = signal<FiltreAgents>('changes');
  readonly recherche = signal('');
  /** Noms non reconnus rattachés à un compte par l'utilisateur (nom du fichier → id du compte). */
  readonly correspondances = signal<Record<string, string>>({});

  readonly plan = computed(() => this.resultat()?.plan ?? null);
  readonly synthese = computed(() => (this.plan() ? synthese(this.plan()!) : null));
  readonly noeudsChanges = computed(() => {
    const p = this.plan();
    if (!p) return [];
    return [...p.poles, ...p.cellules]
      .filter((n) => n.action !== 'identique')
      .sort((a, b) => `${a.contrat}|${a.pole}|${a.cellule ?? ''}`.localeCompare(`${b.contrat}|${b.pole}|${b.cellule ?? ''}`));
  });
  readonly arbre = computed(() => {
    const p = this.plan();
    if (!p) return [];
    return p.poles.map((pole) => ({ pole, cellules: p.cellules.filter((c) => c.cle.startsWith(pole.cle + '|')) }));
  });
  readonly aConfirmer = computed(() => (this.plan() ? nomsAConfirmer(this.plan()!) : []));
  readonly nbConfirmes = computed(() => Object.keys(this.correspondances()).length);
  readonly agentsFiltres = computed(() => filtrerAgents(this.plan()?.agents ?? [], this.filtre(), this.recherche()));
  readonly aFaire = computed(() => {
    const s = this.synthese();
    return s ? s.noeudsCrees + s.noeudsRenommes + s.deplaces + s.roles + s.affectations : 0;
  });

  async choisirFichier(ev: Event): Promise<void> {
    const input = ev.target as HTMLInputElement;
    const f = input.files?.[0];
    input.value = '';
    if (!f) return;
    this.erreur.set(null);
    this.resultat.set(null);
    this.journal.set(null);
    try {
      const wb = XLSX.read(await f.arrayBuffer(), { type: 'array' });
      const feuille = wb.Sheets[wb.SheetNames[0]];
      const aoa = XLSX.utils.sheet_to_json<unknown[]>(feuille, { header: 1, defval: '', raw: false });
      const lignes = lireLignes(aoa);
      if (!lignes.length) throw new Error('Aucun collaborateur dans le fichier.');
      this.fichier.set(f.name);
      this.lignes.set(lignes);
      this.correspondances.set({});
      await this.apercu();
    } catch (e) {
      this.erreur.set(e instanceof Error ? e.message : 'Fichier illisible.');
    }
  }

  async apercu(): Promise<void> {
    if (!this.lignes().length) return;
    this.loading.set(true);
    this.erreur.set(null);
    try {
      this.resultat.set(await firstValueFrom(this.api.reorganiserCollaborateurs(this.lignes(), false, this.correspondances())));
    } catch (e) {
      this.erreur.set(this.message(e));
    } finally {
      this.loading.set(false);
    }
  }

  async appliquer(): Promise<void> {
    const s = this.synthese();
    if (!s || this.enCours()) return;
    const ok = await this.confirm.confirm({
      title: 'Appliquer la liste des collaborateurs',
      message:
        `${s.noeudsCrees} création(s), ${s.noeudsRenommes} renommage(s), ${s.deplaces} agent(s) déplacé(s), ${s.roles} rôle(s) ` +
        `changé(s), ${s.affectations} responsable(s) affecté(s) sur leur pôle / cellule, et les responsables de chaque fiche. ` +
        `${s.nonAppliques} ligne(s) non reconnue(s) ne seront pas appliquées. Rien n'est supprimé. ` +
        `Les changements sont repris par le Planning, les congés, les présences et les primes. Continuer ?`,
      confirmLabel: 'Appliquer',
      variant: 'warning',
    });
    if (!ok) return;
    this.enCours.set(true);
    this.erreur.set(null);
    try {
      const r = await firstValueFrom(this.api.reorganiserCollaborateurs(this.lignes(), true, this.correspondances()));
      this.journal.set({ lignes: r.journal, erreurs: r.erreurs });
      if (r.erreurs.length) this.toast.error(`Appliqué avec ${r.erreurs.length} erreur(s) : voir le journal.`);
      else this.toast.success('Organisation mise à jour.');
      // Nouvel aperçu : ce qui est en place apparaît « identique ».
      await this.apercu();
    } catch (e) {
      this.erreur.set(this.message(e));
    } finally {
      this.enCours.set(false);
    }
  }

  /** Rattache (ou détache, id vide) un nom du fichier à un compte, puis recalcule l'aperçu. */
  async confirmer(texte: string, id: string): Promise<void> {
    const c = { ...this.correspondances() };
    if (id) c[texte] = id;
    else delete c[texte];
    this.correspondances.set(c);
    await this.apercu();
  }

  /** Noms confirmés encore affichés (ils ont quitté la liste « à confirmer » une fois reconnus). */
  readonly confirmes = computed(() => Object.keys(this.correspondances()));

  private message(e: unknown): string {
    if (e instanceof HttpErrorResponse) {
      if (e.status === 403) return 'Accès refusé : réservé aux personnes qui gèrent l’organisation.';
      return (e.error as { error?: string } | null)?.error ?? `Erreur ${e.status}.`;
    }
    return 'Erreur inattendue.';
  }
}
