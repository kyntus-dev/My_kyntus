import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { PlanningEncadrementService } from '../../core/services/planning-encadrement.service';
import type {
  CandidatEncadrementDto,
  HoraireEncadrementDto,
  MembreEncadrementDto,
  ModeSamedi,
  PoleEncadrementDto,
  ResponsableEncadrementDto,
  SemaineEncadrementDto,
} from '../../core/models/planning-encadrement.models';
import { KyntusToastService } from '../../shared/components/ui/kyntus-toast.service';
import { AuthService } from '../../core/services/auth.service';
import { libelleSemaine, semaineIso } from '../../shared/utils/semaine-iso';
import { enteteJour, lundiDe } from '../planning-it/planning-it.util';
import {
  AUTO,
  MAX_HORAIRES,
  activiteProposee,
  activitesDesHoraires,
  alerteDe,
  cleActivite,
  couleursActivites,
  effectifs,
  erreurHeures,
  erreurHoraires,
  estFinDeService,
  estOuverture,
  groupePourNouveau,
  horairesParActivite,
  libelleHoraire,
  libelleRole,
  libelleSamedi,
  membresSansActivite,
  modeleBytel,
  MODES_SAMEDI,
  repartitionGroupes,
  nomFichierManagerial,
  requeteCase,
  requeteHeures,
  tableauManagerial,
  telechargerPlanningManagerial,
  texteCase,
  valeurCase,
  messagePublication,
} from './planning-encadrement.util';

/** v101 — Valeur de la liste d'une case qui ouvre la saisie des heures. */
const SAISIR_HEURES = '__heures';

/** v101 — Case dont on saisit les heures à la main. */
interface EditionHeures {
  userId: number;
  jour: string;
  horaireId: number | null;
  debut: string;
  fin: string;
}

type Onglet = 'planning' | 'horaires' | 'membres';

/** v102 — Planning commun (n° 0) ; v116 : Encadrement (0), Formation (-1) et Qualité (-2). */
const PLANNING_COMMUN = 0;

const messageErreur = (err: unknown, defaut: string): string =>
  (err as { error?: { message?: string } })?.error?.message ?? defaut;

/**
 * v100 — Planning managérial (planning de l'encadrement) d'un pôle : RP, superviseurs, référents
 * techniques, formateurs, qualiticiens. Horaires et minimums propres, un samedi sur deux (groupes G1 /
 * G2), corrections à la main, publication. v101 : pôles « Contrat › Pôle », une couleur par activité,
 * heures saisies à la main, export Excel. v103 : rotation au jour le jour comme les agents, couleurs renforcées.
 */
@Component({
  selector: 'app-planning-encadrement',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './planning-encadrement.component.html',
  styleUrls: ['./planning-encadrement.component.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlanningEncadrementComponent implements OnInit {
  private readonly svc = inject(PlanningEncadrementService);
  private readonly toast = inject(KyntusToastService);
  private readonly auth = inject(AuthService);
  /** v149 — L'Admin voit toutes les équipes et déplace une personne d'une équipe à l'autre. */
  readonly estAdmin = computed(() => (this.auth.getRole() || '').trim().toLowerCase() === 'admin');
  /** v149 — Aucune équipe visible : le RP ou le superviseur crée la sienne. */
  readonly aucuneEquipe = signal(false);

  readonly enteteJour = enteteJour;
  readonly libelleHoraire = libelleHoraire;
  readonly libelleRole = libelleRole;
  readonly valeurCase = valeurCase;
  readonly libelleSamedi = libelleSamedi;
  readonly MODES_SAMEDI = MODES_SAMEDI;
  readonly AUTO = AUTO;
  readonly SAISIR_HEURES = SAISIR_HEURES;
  readonly MAX_HORAIRES = MAX_HORAIRES;
  readonly estOuverture = estOuverture;
  readonly estFinDeService = estFinDeService;

  readonly poles = signal<PoleEncadrementDto[]>([]);
  readonly poleId = signal<number | null>(PLANNING_COMMUN);
  /** v116 — Le lecteur gère au moins un planning (sert avant le chargement de la semaine). */
  readonly peutModifier = signal(false);
  /** v116 — Droits du planning affiché : générer / publier, configurer (renvoyés avec la semaine). */
  readonly peutGenerer = computed(() => !!this.semaine()?.peutGenerer);
  readonly peutConfigurer = computed(() => !!this.semaine()?.peutConfigurer);
  /** v181 — Un RP qui pilote l'équipe par son périmètre ne la renomme ni ne la supprime. */
  readonly peutGererEquipe = computed(() => !!this.semaine()?.peutGererEquipe);
  /** v149 — « + Nouvelle équipe » : Admin, RP et superviseurs (renommer, supprimer, responsables : peutConfigurer). */
  readonly peutDesignerResponsables = signal(false);
  /** v116 — Toutes les lignes affichées : les effectifs par horaire et les minimums se lisent. */
  readonly complet = computed(() => this.semaine()?.complet !== false);
  readonly estServiceDedie = computed(() => (this.poleId() ?? 0) < 0);
  /** v147 — Équipe managériale : n° -10, -11… v149 : créée par un RP, un superviseur ou l'Admin, gérée par ses responsables. */
  readonly estEquipe = computed(() => (this.poleId() ?? 0) <= -10);
  readonly planningCourant = computed(() => this.poles().find((p) => p.id === this.poleId()) ?? null);
  readonly responsables = signal<ResponsableEncadrementDto[]>([]);
  readonly candidatsResponsables = signal<ResponsableEncadrementDto[]>([]);
  readonly responsablesModifies = signal(false);
  readonly onglet = signal<Onglet>('planning');
  readonly decalage = signal(0);
  readonly semaine = signal<SemaineEncadrementDto | null>(null);
  readonly chargement = signal(false);
  readonly erreur = signal<string | null>(null);
  readonly occupe = signal(false);
  readonly caseEnCours = signal<string | null>(null);
  /** v101 — Case dont les heures sont en cours de saisie. */
  readonly edition = signal<EditionHeures | null>(null);

  // Configuration (copies modifiables, enregistrées d'un bloc).
  readonly horaires = signal<HoraireEncadrementDto[]>([]);
  readonly membres = signal<MembreEncadrementDto[]>([]);
  readonly candidats = signal<CandidatEncadrementDto[]>([]);
  readonly filtreCandidats = signal('');
  readonly configModifiee = signal(false);

  readonly lundi = computed(() => lundiDe(this.decalage()));
  readonly libelleSemaine = computed(() => libelleSemaine(this.lundi()));
  readonly aujourdhui = new Date().toLocaleDateString('sv-SE');
  readonly horairesParId = computed(() => new Map((this.semaine()?.horaires ?? []).map((h) => [h.id ?? 0, h])));
  readonly effectifs = computed(() => (this.semaine() ? effectifs(this.semaine()!) : new Map<string, number>()));
  readonly feries = computed(() => new Map((this.semaine()?.feries ?? []).map((f) => [f.jour, f.nom])));
  readonly generee = computed(() => !!this.semaine()?.statut);
  readonly publiee = computed(() => this.semaine()?.statut === 'Publie');
  /** v116 — Cases modifiables : semaine générée et ligne que le lecteur peut corriger. */
  readonly modifiable = computed(() => this.generee());

  ligneModifiable(l: SemaineEncadrementDto['lignes'][number]): boolean {
    return this.modifiable() && !!l.modifiable;
  }
  readonly groupes = computed(() => repartitionGroupes(this.membres()));
  /** v101 — Pôle choisi, libellé « Contrat › Pôle ». */
  /** v102 — Planning commun : pas de pôle dans le titre de l'export. */
  readonly poleLibelle = computed(() => '');
  /** v101 — Une couleur par activité (cellule) : celles de la semaine et des membres. */
  readonly couleurs = computed(() => couleursActivites([
    ...(this.semaine()?.lignes ?? []).map((l) => l.activite),
    ...this.membres().map((m) => m.activitePlanning || m.activite),
  ]));
  /** v102 — Fond d'une case travaillée : la couleur de l'activité de la personne. */
  fondCase(l: SemaineEncadrementDto['lignes'][number], c: SemaineEncadrementDto['lignes'][number]['cases'][number]): string | null {
    return c.statut === 'Travail' ? this.couleur(l.activite) : null;
  }

  readonly activitesLegende = computed(() => {
    const presentes = new Set((this.semaine()?.lignes ?? []).map((l) => (l.activite ?? '').trim()));
    return [...this.couleurs()].filter(([nom]) => presentes.has(nom));
  });
  /** v204 — Horaires rangés par activité : semaine affichée (choix d'une case) et configuration (membres). */
  readonly groupesSemaine = computed(() => horairesParActivite(this.semaine()?.horaires ?? []));
  readonly groupesConfig = computed(() => horairesParActivite(this.horaires().filter((h) => h.id != null)));
  /** Activités des horaires (saisie en cours comprise : suggestions de la colonne Activité). */
  readonly activitesPlanning = computed(() => activitesDesHoraires(this.horaires()));
  /** Activités enregistrées, proposées aux membres. */
  readonly activitesMembres = computed(() => activitesDesHoraires(this.horaires().filter((h) => h.id != null)));
  readonly sansActivite = computed(() => membresSansActivite(this.membres(), this.horaires().filter((h) => h.id != null)));
  readonly nomsSansActivite = computed(() => this.sansActivite().map((m) => m.nom).join(', '));
  /** Activité d'un membre, écrite comme dans les horaires (liste de choix) ; null si elle n'existe plus. */
  activiteDe(m: MembreEncadrementDto): string | null {
    return this.activitesMembres().find((a) => cleActivite(a) === cleActivite(m.activitePlanning)) ?? null;
  }

  readonly candidatsFiltres = computed(() => {
    const f = this.filtreCandidats().trim().toLocaleLowerCase('fr');
    const deja = new Set(this.membres().map((m) => m.userId));
    return this.candidats()
      .filter((c) => !deja.has(c.userId))
      .filter((c) => !f || `${c.nom} ${c.role ?? ''} ${c.rattachement}`.toLocaleLowerCase('fr').includes(f));
  });

  ngOnInit(): void {
    void this.chargerPoles();
  }

  async chargerPoles(): Promise<void> {
    this.chargement.set(true);
    this.erreur.set(null);
    try {
      const r = await firstValueFrom(this.svc.poles());
      this.poles.set(r.poles);
      this.peutModifier.set(r.peutModifier);
      this.peutDesignerResponsables.set(!!r.peutDesignerResponsables);
      this.aucuneEquipe.set(!r.poles.length);
      if (!r.poles.length) {
        // v149 : un RP ou un superviseur sans équipe la crée ; les autres n'ont rien à voir.
        this.poleId.set(null);
        this.semaine.set(null);
        if (!r.peutDesignerResponsables) this.erreur.set('Aucun planning managérial ne relève de votre périmètre.');
        return;
      }
      this.poleId.set(r.poles.some((p) => p.id === PLANNING_COMMUN) ? PLANNING_COMMUN : r.poles[0].id);
      await this.toutCharger();
    } catch (err) {
      this.erreur.set(messageErreur(err, 'Impossible de charger le planning managérial.'));
    } finally {
      this.chargement.set(false);
    }
  }

  async changerSemaine(pas: number): Promise<void> {
    this.decalage.set(pas === 0 ? 0 : this.decalage() + pas);
    await this.chargerSemaine();
  }

  /** v116 — Planning Encadrement, Formation ou Qualité. */
  async choisirPlanning(id: number): Promise<void> {
    if (id === this.poleId()) return;
    this.poleId.set(id);
    this.onglet.set('planning');
    this.edition.set(null);
    this.semaine.set(null);
    await this.toutCharger();
  }

  async changerOnglet(o: Onglet): Promise<void> {
    this.onglet.set(o);
    if (o === 'membres' && this.peutConfigurer()) await this.chargerCandidats();
  }

  private async toutCharger(): Promise<void> {
    await Promise.all([this.chargerSemaine(), this.chargerConfig(), this.chargerResponsables()]);
    if (this.onglet() === 'membres' && this.peutConfigurer()) await this.chargerCandidats();
  }

  // ───────────── v116 : responsables Formation / Qualité ─────────────

  private async chargerResponsables(): Promise<void> {
    const pole = this.poleId();
    this.responsables.set([]);
    this.candidatsResponsables.set([]);
    this.responsablesModifies.set(false);
    if (pole == null || pole >= 0) return;
    try {
      const r = await firstValueFrom(this.svc.responsables(pole));
      this.responsables.set(r.responsables);
      this.candidatsResponsables.set(r.candidats);
    } catch {
      // Liste facultative : le planning reste utilisable.
    }
  }

  ajouterResponsable(r: ResponsableEncadrementDto): void {
    this.responsables.set([...this.responsables(), r]);
    this.candidatsResponsables.set(this.candidatsResponsables().filter((c) => c.userId !== r.userId));
    this.responsablesModifies.set(true);
  }

  retirerResponsable(r: ResponsableEncadrementDto): void {
    this.responsables.set(this.responsables().filter((x) => x.userId !== r.userId));
    this.candidatsResponsables.set([...this.candidatsResponsables(), r].sort((a, b) => a.nom.localeCompare(b.nom, 'fr')));
    this.responsablesModifies.set(true);
  }

  async enregistrerResponsables(): Promise<void> {
    const pole = this.poleId();
    if (pole == null || this.occupe()) return;
    this.occupe.set(true);
    try {
      const r = await firstValueFrom(this.svc.enregistrerResponsables(pole, this.responsables().map((x) => x.userId)));
      this.responsables.set(r.responsables);
      this.candidatsResponsables.set(r.candidats);
      this.responsablesModifies.set(false);
      this.toast.success('Responsables enregistrés.');
    } catch (err) {
      this.toast.error(messageErreur(err, 'Responsables non enregistrés.'));
    } finally {
      this.occupe.set(false);
    }
  }

  libellePlanning(p: PoleEncadrementDto): string {
    return p.nom;
  }

  // ───────────── v147 : équipes managériales — v149 : créées par les RP et superviseurs aussi ─────────────

  async creerEquipe(): Promise<void> {
    const nom = prompt('Nom de la nouvelle équipe (ex. « Équipe Orange ») :')?.trim();
    if (!nom || this.occupe()) return;
    this.occupe.set(true);
    try {
      const p = await firstValueFrom(this.svc.creerEquipe(nom));
      this.toast.success(`Équipe « ${p.nom} » créée : ajoutez ses membres (onglet Membres), puis ses horaires.`);
      this.aucuneEquipe.set(false);
      const r = await firstValueFrom(this.svc.poles());
      this.poles.set(r.poles);
      this.poleId.set(p.id);
      this.onglet.set('membres');
      this.semaine.set(null);
      await this.toutCharger();
    } catch (err) {
      this.toast.error(messageErreur(err, 'Équipe non créée.'));
    } finally {
      this.occupe.set(false);
    }
  }

  async renommerEquipe(): Promise<void> {
    const p = this.planningCourant();
    if (!p || !this.estEquipe() || this.occupe()) return;
    const nom = prompt('Nouveau nom de l’équipe :', p.nom)?.trim();
    if (!nom || nom === p.nom) return;
    this.occupe.set(true);
    try {
      await firstValueFrom(this.svc.renommerEquipe(p.id, nom));
      this.poles.set(this.poles().map((x) => (x.id === p.id ? { ...x, nom, libelle: `Planning ${nom}` } : x)));
      this.toast.success('Équipe renommée.');
    } catch (err) {
      this.toast.error(messageErreur(err, 'Équipe non renommée.'));
    } finally {
      this.occupe.set(false);
    }
  }

  async supprimerEquipe(): Promise<void> {
    const p = this.planningCourant();
    if (!p || !this.estEquipe() || this.occupe()) return;
    if (!confirm(`Supprimer l’équipe « ${p.nom} » ? Ses membres et responsables sont libérés (à replacer dans un autre planning) ; les semaines déjà générées restent en base.`)) return;
    this.occupe.set(true);
    try {
      await firstValueFrom(this.svc.supprimerEquipe(p.id));
      this.toast.success('Équipe supprimée.');
      this.poleId.set(PLANNING_COMMUN);
      await this.chargerPoles();
    } catch (err) {
      this.toast.error(messageErreur(err, 'Équipe non supprimée.'));
    } finally {
      this.occupe.set(false);
    }
  }

  async chargerSemaine(): Promise<void> {
    const pole = this.poleId();
    if (pole == null) return;
    this.chargement.set(true);
    try {
      this.semaine.set(await firstValueFrom(this.svc.semaine(pole, this.lundi())));
      this.erreur.set(null);
    } catch (err) {
      this.erreur.set(messageErreur(err, 'Impossible de charger la semaine.'));
    } finally {
      this.chargement.set(false);
    }
  }

  private async chargerConfig(): Promise<void> {
    const pole = this.poleId();
    if (pole == null) return;
    try {
      const c = await firstValueFrom(this.svc.config(pole));
      this.horaires.set(c.horaires.map((h) => ({ ...h })));
      this.membres.set(c.membres.map((m) => ({ ...m })));
      this.configModifiee.set(false);
    } catch (err) {
      this.toast.error(messageErreur(err, 'Configuration du pôle indisponible.'));
    }
  }

  private async chargerCandidats(): Promise<void> {
    const pole = this.poleId();
    if (pole == null) return;
    try {
      this.candidats.set(await firstValueFrom(this.svc.candidats(pole)));
    } catch (err) {
      this.toast.error(messageErreur(err, 'Liste des personnes indisponible.'));
    }
  }

  // ───────────── Semaine ─────────────

  async generer(): Promise<void> {
    const pole = this.poleId();
    if (pole == null || this.occupe()) return;
    if (this.generee() && !confirm('Régénérer la semaine ? Les cases corrigées à la main sont gardées, les autres sont recalculées.')) return;
    this.occupe.set(true);
    try {
      this.semaine.set(await firstValueFrom(this.svc.generer(pole, this.lundi())));
      const n = this.semaine()?.alertes.length ?? 0;
      this.toast.success(n ? `Semaine générée — ${n} minimum(s) non atteint(s), voir le tableau.` : 'Semaine générée : tous les minimums sont tenus.');
    } catch (err) {
      this.toast.error(messageErreur(err, 'Génération impossible.'));
    } finally {
      this.occupe.set(false);
    }
  }

  async publier(publier: boolean): Promise<void> {
    const pole = this.poleId();
    if (pole == null || this.occupe()) return;
    this.occupe.set(true);
    try {
      const s = await firstValueFrom(this.svc.publier(pole, this.lundi(), publier));
      this.semaine.set(s);
      this.toast.success(publier ? messagePublication(s.emailsEnvoyes, s.lignes.length) : 'Semaine repassée en brouillon.');
    } catch (err) {
      this.toast.error(messageErreur(err, 'Action impossible.'));
    } finally {
      this.occupe.set(false);
    }
  }

  async modifierCase(userId: number, jour: string, valeur: string): Promise<void> {
    const pole = this.poleId();
    if (pole == null) return;
    if (valeur === SAISIR_HEURES) { this.ouvrirHeures(userId, jour); return; }
    const cle = `${userId}|${jour}`;
    this.caseEnCours.set(cle);
    try {
      await firstValueFrom(this.svc.modifierCase(requeteCase(pole, this.lundi(), userId, jour, valeur)));
      await this.chargerSemaine();
    } catch (err) {
      this.toast.error(messageErreur(err, 'Case non enregistrée.'));
      await this.chargerSemaine();
    } finally {
      this.caseEnCours.set(null);
    }
  }

  // ───────────── v101 : heures saisies à la main ─────────────

  ouvrirHeures(userId: number, jour: string): void {
    const c = this.semaine()?.lignes.find((l) => l.userId === userId)?.cases.find((x) => x.jour === jour);
    const h = c?.horaireId != null ? this.horairesParId().get(c.horaireId) : undefined;
    this.edition.set({
      userId, jour,
      horaireId: c?.statut === 'Travail' ? c.horaireId ?? null : null,
      debut: c?.debut ?? h?.debut ?? '09:00',
      fin: c?.fin ?? h?.fin ?? '17:00',
    });
  }

  majEdition(patch: Partial<EditionHeures>): void {
    const e = this.edition();
    if (e) this.edition.set({ ...e, ...patch, horaireId: patch.horaireId === undefined ? e.horaireId : (patch.horaireId == null ? null : Number(patch.horaireId)) });
  }

  enEdition(userId: number, jour: string): boolean {
    const e = this.edition();
    return !!e && e.userId === userId && e.jour === jour;
  }

  async validerHeures(): Promise<void> {
    const e = this.edition();
    const pole = this.poleId();
    if (!e || pole == null) return;
    const probleme = erreurHeures(e.debut, e.fin);
    if (probleme) { this.toast.error(probleme); return; }
    this.caseEnCours.set(`${e.userId}|${e.jour}`);
    try {
      await firstValueFrom(this.svc.modifierCase(requeteHeures(pole, this.lundi(), e.userId, e.jour, e.horaireId, e.debut, e.fin)));
      this.edition.set(null);
      await this.chargerSemaine();
    } catch (err) {
      this.toast.error(messageErreur(err, 'Heures non enregistrées.'));
    } finally {
      this.caseEnCours.set(null);
    }
  }

  annulerHeures(): void {
    this.edition.set(null);
    // La liste de la case revient à sa valeur enregistrée.
    const s = this.semaine();
    if (s) this.semaine.set({ ...s });
  }

  // ───────────── v101 : couleurs, export ─────────────

  couleur(activite: string | null | undefined): string | null {
    return this.couleurs().get((activite ?? '').trim()) ?? null;
  }

  async exporter(): Promise<void> {
    const s = this.semaine();
    if (!s) return;
    try {
      await telechargerPlanningManagerial(
        tableauManagerial(s, this.poleLibelle(), this.libelleSemaine()),
        nomFichierManagerial(this.poleLibelle(), this.libelleSemaine(), semaineIso(s.lundi).annee));
    } catch {
      this.toast.error('Export Excel impossible.');
    }
  }

  texte(c: SemaineEncadrementDto['lignes'][number]['cases'][number]): string {
    return texteCase(c, this.horairesParId());
  }

  effectif(jour: string, horaireId: number | null): number {
    return this.effectifs().get(`${jour}|${horaireId}`) ?? 0;
  }

  minimum(jour: string, h: HoraireEncadrementDto): number {
    return new Date(`${jour}T12:00:00`).getDay() === 6 ? h.minSamedi : h.minSemaine;
  }

  enAlerte(jour: string, horaireId: number | null): boolean {
    const s = this.semaine();
    return !!s && !!alerteDe(s, jour, horaireId);
  }

  // ───────────── Horaires ─────────────

  ajouterHoraire(): void {
    const liste = this.horaires();
    const dernier = liste[liste.length - 1];
    this.horaires.set([...liste, {
      id: null, libelle: '', minSemaine: 1, minSamedi: dernier?.activite ? dernier.minSamedi : 1, ordre: liste.length, pause: null,
      // v204 : dans une activité, l'horaire suivant reprend l'activité et les heures du précédent.
      ...(dernier?.activite
        ? { activite: dernier.activite, debut: dernier.debut, fin: dernier.fin }
        : { activite: null, debut: dernier?.fin ?? '08:00', fin: '17:00' }),
    }]);
    this.configModifiee.set(true);
  }

  /** v204 — Remplit le tableau avec le modèle Kyntus Bytel (rien n'est enregistré avant « Enregistrer les horaires »). */
  remplirModele(): void {
    if (this.horaires().length) return;
    this.horaires.set(modeleBytel());
    this.configModifiee.set(true);
    this.toast.success('Modèle chargé : vérifiez les heures de fin et les pauses, puis enregistrez.');
  }

  modifierHoraire(i: number, champ: keyof HoraireEncadrementDto, valeur: string | number): void {
    const liste = this.horaires().map((h) => ({ ...h }));
    (liste[i] as unknown as Record<string, unknown>)[champ] =
      champ === 'minSemaine' || champ === 'minSamedi' ? Number(valeur) : champ === 'pause' && !valeur ? null : valeur;
    this.horaires.set(liste);
    this.configModifiee.set(true);
  }

  deplacerHoraire(i: number, pas: number): void {
    const liste = [...this.horaires()];
    const j = i + pas;
    if (j < 0 || j >= liste.length) return;
    [liste[i], liste[j]] = [liste[j], liste[i]];
    this.horaires.set(liste.map((h, k) => ({ ...h, ordre: k })));
    this.configModifiee.set(true);
  }

  retirerHoraire(i: number): void {
    this.horaires.set(this.horaires().filter((_, k) => k !== i).map((h, k) => ({ ...h, ordre: k })));
    this.configModifiee.set(true);
  }

  async enregistrerHoraires(): Promise<void> {
    const pole = this.poleId();
    if (pole == null || this.occupe()) return;
    const probleme = erreurHoraires(this.horaires());
    if (probleme) { this.toast.error(probleme); return; }
    this.occupe.set(true);
    try {
      const c = await firstValueFrom(this.svc.enregistrerHoraires(pole, this.horaires().map((h, k) => ({ ...h, libelle: h.libelle.trim(), activite: h.activite?.trim() || null, ordre: k }))));
      this.horaires.set(c.horaires.map((h) => ({ ...h })));
      this.configModifiee.set(false);
      this.toast.success('Horaires enregistrés. Régénérez les semaines en brouillon pour les appliquer.');
      await this.chargerSemaine();
    } catch (err) {
      this.toast.error(messageErreur(err, 'Horaires non enregistrés.'));
    } finally {
      this.occupe.set(false);
    }
  }

  // ───────────── Membres ─────────────

  ajouterMembre(c: CandidatEncadrementDto): void {
    this.membres.set([...this.membres(), { userId: c.userId, nom: c.nom, role: c.role, groupeSamedi: groupePourNouveau(this.membres()) }]);
    this.configModifiee.set(true);
  }

  /** v116 — Horaire fixe (superviseurs) : null = rotation normale. */
  changerHoraireFixe(userId: number, horaireId: number | null): void {
    const v = horaireId == null || (horaireId as unknown) === '' ? null : Number(horaireId);
    this.membres.set(this.membres().map((m) => (m.userId === userId ? { ...m, horaireFixeId: v } : m)));
    this.configModifiee.set(true);
  }

  /** v204 — Activité du membre ; un horaire fixe d'une autre activité est retiré (il primerait), avec son alternance. */
  changerActivite(userId: number, activite: string | null): void {
    const fixe = this.membres().find((m) => m.userId === userId)?.horaireFixeId;
    const horaire = this.horaires().find((h) => h.id === fixe);
    const retire = fixe != null && cleActivite(horaire?.activite) !== cleActivite(activite);
    this.membres.set(this.membres().map((m) => {
      if (m.userId === userId) return { ...m, activitePlanning: activite || null, ...(retire ? { horaireFixeId: null, alterneAvecUserId: null } : {}) };
      return retire && m.alterneAvecUserId === userId ? { ...m, alterneAvecUserId: null } : m;
    }));
    this.configModifiee.set(true);
  }

  /** v204 — Propose une activité aux membres qui n'en ont pas (rôle, cellule) ; à vérifier puis enregistrer. */
  proposerActivites(): void {
    const activites = this.activitesMembres();
    const sans = new Set(this.sansActivite().map((m) => m.userId));
    let n = 0;
    this.membres.set(this.membres().map((m) => {
      const a = sans.has(m.userId) ? activiteProposee(m, activites) : null;
      if (!a) return m;
      n++;
      return { ...m, activitePlanning: a };
    }));
    if (n) this.configModifiee.set(true);
    this.toast.success(n ? `${n} activité(s) proposée(s) : vérifiez, puis enregistrez les membres.` : 'Aucune activité reconnue : choisissez-les dans la liste.');
  }

  /** v147 — Samedi : groupe G1 / G2, tous, à tour de rôle, jamais. */
  changerModeSamedi(userId: number, mode: ModeSamedi): void {
    this.membres.set(this.membres().map((m) => (m.userId === userId ? { ...m, modeSamedi: mode } : m)));
    this.configModifiee.set(true);
  }

  /** v147 — Alternance des horaires fixes (une semaine sur deux) : le lien est posé des deux côtés. */
  changerAlterne(userId: number, partenaire: number | null): void {
    const p = partenaire == null || (partenaire as unknown) === '' ? null : Number(partenaire);
    const anciens = new Set([userId, ...(p != null ? [p] : [])]);
    this.membres.set(this.membres().map((m) => {
      if (m.userId === userId) return { ...m, alterneAvecUserId: p };
      if (p != null && m.userId === p) return { ...m, alterneAvecUserId: userId };
      // Les anciens partenaires de l'un ou de l'autre sont libérés.
      if (m.alterneAvecUserId != null && anciens.has(m.alterneAvecUserId)) return { ...m, alterneAvecUserId: null };
      return m;
    }));
    this.configModifiee.set(true);
  }

  /** v147 — Partenaires possibles d'alternance : les autres membres qui ont un horaire fixe. */
  partenairesAlternance(userId: number): MembreEncadrementDto[] {
    return this.membres().filter((m) => m.userId !== userId && m.horaireFixeId != null);
  }

  changerGroupe(userId: number, groupe: number): void {
    this.membres.set(this.membres().map((m) => (m.userId === userId ? { ...m, groupeSamedi: Number(groupe) } : m)));
    this.configModifiee.set(true);
  }

  retirerMembre(userId: number): void {
    this.membres.set(this.membres().filter((m) => m.userId !== userId));
    this.configModifiee.set(true);
  }

  async enregistrerMembres(): Promise<void> {
    const pole = this.poleId();
    if (pole == null || this.occupe()) return;
    this.occupe.set(true);
    try {
      const c = await firstValueFrom(this.svc.enregistrerMembres(pole, this.membres()));
      this.membres.set(c.membres.map((m) => ({ ...m })));
      this.configModifiee.set(false);
      this.toast.success('Membres enregistrés.');
      await Promise.all([this.chargerSemaine(), this.chargerCandidats()]);
    } catch (err) {
      this.toast.error(messageErreur(err, 'Membres non enregistrés.'));
    } finally {
      this.occupe.set(false);
    }
  }

  async annulerConfig(): Promise<void> {
    await this.chargerConfig();
  }
}

