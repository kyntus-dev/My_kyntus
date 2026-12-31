import { Component, OnInit, OnDestroy, ChangeDetectorRef, ElementRef, ViewChild, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { KyntusPageHeaderComponent } from '../../../../shared/components/ui/kyntus-page-header.component';
import { KyntusToastService } from '../../../../shared/components/ui/kyntus-toast.service';
import { KyntusFormDraftService } from '../../../../core/drafts/kyntus-form-draft.service';
import { KyntusObjectDraftBinder } from '../../../../core/drafts/kyntus-object-draft.binder';
import { CongeService } from '../../../../core/services/conge.service';
import { UserService } from '../../../users/services/user.service';
import { AuthService }  from '../../../../core/services/auth.service';
import { KyntusSessionService } from '../../../../core/session/kyntus-session.service';
import {
  DecompteCongeDto, DemandeCongeDto, SoldeCongeDto, DemanderCongeCommand,
  TypeConge, TypeCongeExceptionnel, StatutDemande,
  TypeCongeLabels, StatutDemandeLabels, TypeCongeExceptionnelLabels,
  MOIS_LABELS, normalizeStatutDemande
} from '../../../../core/models/conge.models';
import { KyntusConfirmService } from '../../../../shared/components/kyntus-confirm/kyntus-confirm.service';
import { resumeDecompte } from '../../lib/conge-modification.util';
import { finDeLaDemande } from '../../lib/conge-demande.util';
import { formatHttpErrorMessage } from '../../../../core/lib/http-error-message.util';

/** Case du calendrier de demande, avec l'occupation de la cellule ce jour-là. */
type CalendarCell = {
  date: string | null;
  day: number | null;
  blocked: boolean;
  selected: boolean;
  inRange: boolean;
  absents: number;
  dejaDemande: boolean;
  /** Pourquoi le jour n'est pas sélectionnable (couleur et légende distinctes). */
  raison: 'avant' | 'interdit' | 'sature' | 'passe' | null;
  weekend: boolean;
  today: boolean;
  /** 0 = libre, 1 = occupé sous le quota, 2 = quota atteint. */
  niveau: 0 | 1 | 2;
};

@Component({
  selector: 'app-conge-employe',
  standalone: true,
  imports: [CommonModule, FormsModule, KyntusPageHeaderComponent],
  templateUrl: './conge-employe.component.html',
  styleUrls: ['./conge-employe.component.css']
})
export class CongeEmployeComponent implements OnInit, OnDestroy {

  /** v171 — Formulaire posé dans la page (maquette MkConges) : « Nouvelle demande » y amène. */
  @ViewChild('formulaire') private formulaire?: ElementRef<HTMLElement>;

  private readonly toastSvc = inject(KyntusToastService);
  private readonly confirmService = inject(KyntusConfirmService);
  private readonly formDrafts = inject(KyntusFormDraftService);
  private readonly session = inject(KyntusSessionService);
  private draftBinder?: KyntusObjectDraftBinder<{
    showModal: boolean;
    form: DemanderCongeCommand;
  }>;

  demandes:  DemandeCongeDto[] = [];
  solde:     SoldeCongeDto | null = null;
  /** yyyy-MM-dd : premier jour où un congé annuel peut commencer. */
  dateEligibiliteYmd: string | null = null;
  loading    = false;
  showModal  = false;
  employeId  = '';
  moisInterdits: number[] = [9, 10];
  disponibiliteMotif: string | null = null;
  /** Jours yyyy-MM-dd saturés (quota) ou interdits pour le mois affiché. */
  blockedDays = new Set<string>();
  /** Occupation par jour du mois affiché (absents, saturation, demande déjà posée). */
  joursInfo = new Map<string, { absents: number; sature: boolean; dejaDemande: boolean }>();
  /** Quota d'absents simultanés de la cellule (null = aucun quota défini). */
  quotaCellule: number | null = null;
  celluleNom: string | null = null;
  effectifCellule = 0;
  calendarMonth = new Date();
  selectingEnd = false;

  TypeConge             = TypeConge;
  TypeCongeExceptionnel = TypeCongeExceptionnel;
  StatutDemande         = StatutDemande;
  typeCongeLabels       = TypeCongeLabels;
  statutLabels          = StatutDemandeLabels;
  exceptionnelLabels    = TypeCongeExceptionnelLabels;
  moisLabels            = MOIS_LABELS;

  get moisInterditsLabel(): string {
    return this.moisInterdits.map((m) => this.moisLabels[m] ?? String(m)).join(', ');
  }

  get dateEligibiliteLabel(): string | null {
    if (!this.dateEligibiliteYmd) return null;
    const [y, m, d] = this.dateEligibiliteYmd.split('-');
    return `${d}/${m}/${y}`;
  }

  get showEligibiliteHint(): boolean {
    if (!this.dateEligibiliteYmd) return false;
    return this.todayYmd() < this.dateEligibiliteYmd;
  }

  private todayYmd(): string {
    const n = new Date();
    return `${n.getFullYear()}-${String(n.getMonth() + 1).padStart(2, '0')}-${String(n.getDate()).padStart(2, '0')}`;
  }

  get minDateDebut(): string {
    const today = this.todayYmd();
    if (this.form.typeConge !== TypeConge.Annuel || !this.dateEligibiliteYmd) return today;
    return this.dateEligibiliteYmd > today ? this.dateEligibiliteYmd : today;
  }

  typesConge = [
    { value: TypeConge.Annuel,       label: TypeCongeLabels[TypeConge.Annuel] },
    { value: TypeConge.Exceptionnel, label: TypeCongeLabels[TypeConge.Exceptionnel] },
  ];

  typesExceptionnels = Object.entries(TypeCongeExceptionnelLabels).map(([k, v]) => ({
    value: +k as TypeCongeExceptionnel, label: v
  }));

  form: DemanderCongeCommand = {
    employeId: '', typeConge: TypeConge.Annuel,
    dateDebut: '', dateFin: '', motif: null, typeExceptionnel: null
  };
  filtreStatut: StatutDemande | '' = '';

  constructor(
    private svc:     CongeService,
    private userSvc: UserService,
    private authSvc: AuthService,
    private cdr:     ChangeDetectorRef
  ) {}

  ngOnInit(): void {
    this.svc.getMonException().subscribe({ next: (r) => (this.valideSesConges = !!r?.valideSesConges), error: () => (this.valideSesConges = false) });
    this.draftBinder = new KyntusObjectDraftBinder(
      this.formDrafts,
      'conge-employe-request',
      () => ({ showModal: this.showModal, form: { ...this.form } }),
      (s) => {
        if (s.form) this.form = { ...this.form, ...s.form };
        if (s.showModal && (s.form?.dateDebut || s.form?.motif)) {
          this.showModal = true;
        }
      },
    );
    this.draftBinder.start();

    this.userSvc.getCurrentUser().subscribe({
      next: (user) => {
        // Congé indexe le dossier sur le JWT sub / Directory id.
        // Ne pas privilégier user.guid : /users/me a déjà renvoyé le Guid d'un autre employé (AuthUserId=0).
        const jwtSub = this.session.getSubjectId()?.trim() || '';
        const leaveId = jwtSub || user.guid?.trim() || '';
        if (!leaveId) {
          this.showToast('Identifiant employé introuvable.', 'error');
          return;
        }
        this.employeId = leaveId;
        this.form.employeId = leaveId;
        this.loadSolde();
        this.loadDemandes();
        this.loadMoisInterdits();
        this.preparerCalendrier();
      },
      error: () => this.showToast('Impossible de récupérer le profil.', 'error')
    });
  }

  loadMoisInterdits(): void {
    this.svc.getPeriodesInterdites(this.employeId ? { employeId: this.employeId } : undefined).subscribe({
      next: (dto) => {
        this.moisInterdits = dto.mois?.length ? dto.mois : [9, 10];
        this.cdr.detectChanges();
      },
      error: () => { /* défaut déjà 9–10 */ }
    });
  }

  /** v99 — Décompte du serveur pour la période choisie (congé annuel), affiché avant l'envoi. */
  decompte: DecompteCongeDto | null = null;
  private decompteDemande = 0;

  get decompteLibelle(): string | null {
    return this.decompte ? resumeDecompte(this.decompte) : null;
  }

  rafraichirDecompte(): void {
    const n = ++this.decompteDemande;
    this.decompte = null;
    if (!this.employeId || !this.form.dateDebut || this.form.typeConge !== TypeConge.Annuel) return;
    const fin = this.form.dateFin || this.form.dateDebut;
    this.svc.getDecompte(this.employeId, this.form.dateDebut, fin).subscribe({
      next: (d) => {
        if (n !== this.decompteDemande) return;
        this.decompte = d;
        this.cdr.detectChanges();
      },
      error: () => { /* le serveur décomptera à l'enregistrement */ },
    });
  }

  checkDisponibilite(): void {
    this.disponibiliteMotif = null;
    this.touchDraft();
    this.rafraichirDecompte();
    if (!this.employeId || !this.form.dateDebut) return;
    const fin = this.finChoisie();
    const debutIso = this.form.dateDebut + 'T00:00:00Z';
    const finIso = fin + 'T00:00:00Z';
    this.svc.getDisponibilite(this.employeId, debutIso, finIso).subscribe({
      next: (r) => {
        this.moisInterdits = r.moisInterdits?.length ? r.moisInterdits : this.moisInterdits;
        this.disponibiliteMotif = r.ok ? null : (r.motif || 'Période indisponible.');
        for (const d of r.joursSatures ?? []) this.blockedDays.add(d);
        this.cdr.detectChanges();
      },
      error: () => {}
    });
  }

  ngOnDestroy(): void {
    this.draftBinder?.destroy();
  }

  touchDraft(): void {
    this.draftBinder?.touch();
  }

  async resetDraftForm(): Promise<void> {
    const ok = await this.confirmService.confirm({
      title: 'Effacer la saisie',
      message: 'Effacer la saisie et le brouillon de cette demande ?',
      confirmLabel: 'Effacer',
    });
    if (!ok) return;
    this.draftBinder?.discard();
    this.form = {
      employeId: this.employeId,
      typeConge: TypeConge.Annuel,
      dateDebut: '',
      dateFin: '',
      motif: null,
      typeExceptionnel: null,
    };
    this.disponibiliteMotif = null;
    this.selectingEnd = false;
    this.restartDraftBinder();
    this.loadMonthBlockedDays();
    this.cdr.detectChanges();
  }

  private restartDraftBinder(): void {
    this.draftBinder?.destroy();
    this.draftBinder = new KyntusObjectDraftBinder(
      this.formDrafts,
      'conge-employe-request',
      () => ({ showModal: this.showModal, form: { ...this.form } }),
      (s) => {
        if (s.form) this.form = { ...this.form, ...s.form };
        if (s.showModal && (s.form?.dateDebut || s.form?.motif)) {
          this.showModal = true;
        }
      },
    );
    this.draftBinder.start();
  }

  loadSolde(): void {
    this.svc.getSolde(this.employeId).subscribe({
      next: (s) => {
        this.solde = s;
        this.dateEligibiliteYmd = s.dateEligibilite ? s.dateEligibilite.slice(0, 10) : null;
        this.cdr.detectChanges();
      },
      error: (err) => {
        this.showToast(formatHttpErrorMessage(err, 'Impossible de charger le solde.'), 'error');
      }
    });
  }

  loadDemandes(): void {
    this.loading = true;
    this.cdr.detectChanges();
    const statut = this.filtreStatut !== '' ? this.filtreStatut : undefined;
    this.svc.getDemandesByEmploye(this.employeId, statut).subscribe({
      next: (data) => {
        this.demandes = data.map(d => ({ ...d, statut: normalizeStatutDemande(d.statut) }));
        this.loading = false;
        this.cdr.detectChanges();
      },
      error: (err) => {
        this.loading = false; this.cdr.detectChanges(); this.showToast('Erreur chargement.', 'error');
      }
    });
  }

  /**
   * v171 — Calendrier affiché dès l'ouverture de la page : mois de la saisie en cours (brouillon
   * restauré), sinon le mois courant ou le premier mois où le congé annuel est possible.
   */
  private preparerCalendrier(): void {
    if (this.form.dateDebut) {
      const [y, m] = this.form.dateDebut.split('-').map(Number);
      this.calendarMonth = new Date(y, m - 1, 1);
    } else {
      this.calendarMonth = new Date();
      const premier = this.moisEligibilite;
      if (premier) this.calendarMonth = premier;
    }
    this.loadMonthBlockedDays();
  }

  /** v171 — Type de congé choisi par les pastilles (même effet que l'ancienne liste). */
  choisirType(type: TypeConge): void {
    if (this.form.typeConge === type) return;
    this.form.typeConge = type;
    this.onTypeCongeChange();
  }

  /** Arc de l'anneau du solde (restant / initial). */
  anneauSolde(): string {
    const c = 2 * Math.PI * 40;
    const v = (Math.min(100, Math.max(0, this.getSoldePercent())) / 100) * c;
    return `${v.toFixed(1)} ${(c - v).toFixed(1)}`;
  }

  openNouvelleDemande(): void {
    this.form = {
      employeId: this.employeId, typeConge: TypeConge.Annuel,
      dateDebut: '', dateFin: '', motif: null, typeExceptionnel: null
    };
    this.disponibiliteMotif = null;
    this.selectingEnd = false;
    this.calendarMonth = new Date();
    // Ouvre directement sur le premier mois où le congé annuel est possible.
    const premier = this.moisEligibilite;
    if (premier) this.calendarMonth = premier;
    this.showModal = true;
    this.loadMonthBlockedDays();
    this.touchDraft();
    this.allerAuFormulaire();
  }

  private allerAuFormulaire(): void {
    const el = this.formulaire?.nativeElement;
    if (!el) return;
    const calme = typeof window !== 'undefined' && window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
    el.scrollIntoView({ behavior: calme ? 'auto' : 'smooth', block: 'start' });
    el.querySelector<HTMLElement>('button, input, select, textarea')?.focus({ preventScroll: true });
  }

  shiftCalendarMonth(delta: number): void {
    this.calendarMonth = new Date(
      this.calendarMonth.getFullYear(),
      this.calendarMonth.getMonth() + delta,
      1,
    );
    this.loadMonthBlockedDays();
  }

  get calendarTitle(): string {
    const m = this.calendarMonth.getMonth() + 1;
    const y = this.calendarMonth.getFullYear();
    return `${this.moisLabels[m] ?? m} ${y}`;
  }

  get calendarCells(): CalendarCell[] {
    const y = this.calendarMonth.getFullYear();
    const m = this.calendarMonth.getMonth();
    const first = new Date(y, m, 1);
    const daysInMonth = new Date(y, m + 1, 0).getDate();
    const startPad = (first.getDay() + 6) % 7;
    const cells: CalendarCell[] = [];
    for (let i = 0; i < startPad; i++) {
      cells.push({
        date: null, day: null, blocked: false, selected: false,
        inRange: false, absents: 0, dejaDemande: false,
        raison: null, weekend: false, today: false, niveau: 0,
      });
    }
    for (let day = 1; day <= daysInMonth; day++) {
      const date = `${y}-${String(m + 1).padStart(2, '0')}-${String(day).padStart(2, '0')}`;
      const info = this.joursInfo.get(date);
      const absents = info?.absents ?? 0;
      const dow = new Date(y, m, day).getDay();
      cells.push({
        date,
        day,
        blocked: this.isDayBlocked(date),
        selected: date === this.form.dateDebut || date === this.form.dateFin,
        inRange: this.isDateInSelectedRange(date),
        absents,
        dejaDemande: info?.dejaDemande ?? false,
        raison: this.raisonBlocage(date),
        weekend: dow === 0 || dow === 6,
        today: date === this.todayYmd(),
        niveau: info?.sature ? 2 : absents > 0 ? 1 : 0,
      });
    }
    return cells;
  }


  /** Motif d'indisponibilité d'un jour (null : sélectionnable). */
  raisonBlocage(date: string): CalendarCell['raison'] {
    if (this.moisInterdits.includes(Number(date.slice(5, 7)))) return 'interdit';
    if (this.form.typeConge === TypeConge.Annuel && this.dateEligibiliteYmd && date < this.dateEligibiliteYmd) return 'avant';
    if (this.joursInfo.get(date)?.sature || this.blockedDays.has(date)) return 'sature';
    return null;
  }

  /** Premier mois où le congé annuel est possible, s'il est après le mois affiché. */
  get moisEligibilite(): Date | null {
    if (this.form.typeConge !== TypeConge.Annuel || !this.dateEligibiliteYmd) return null;
    const [y, m] = this.dateEligibiliteYmd.split('-').map(Number);
    const cible = new Date(y, m - 1, 1);
    const affiche = new Date(this.calendarMonth.getFullYear(), this.calendarMonth.getMonth(), 1);
    return cible > affiche ? cible : null;
  }

  allerAuMoisEligible(): void {
    const cible = this.moisEligibilite;
    if (!cible) return;
    this.calendarMonth = cible;
    this.loadMonthBlockedDays();
  }

  /** « Du lun. 03 mai au ven. 07 mai 2027 · 5 jour(s) calendaires ». */
  get resumeSelection(): string | null {
    if (!this.form.dateDebut) return null;
    const fin = this.finChoisie();
    const f = (iso: string) => new Date(`${iso}T00:00:00`).toLocaleDateString('fr-FR', { weekday: 'short', day: '2-digit', month: 'long' });
    const jours = Math.round((new Date(`${fin}T00:00:00`).getTime() - new Date(`${this.form.dateDebut}T00:00:00`).getTime()) / 86400000) + 1;
    return fin === this.form.dateDebut ? `Le ${f(fin)}` : `Du ${f(this.form.dateDebut)} au ${f(fin)} · ${jours} jour(s) calendaires`;
  }

  isDayBlocked(date: string): boolean {
    if (this.blockedDays.has(date)) return true;
    const month = Number(date.slice(5, 7));
    if (this.moisInterdits.includes(month)) return true;
    if (
      this.form.typeConge === TypeConge.Annuel &&
      this.dateEligibiliteYmd &&
      date < this.dateEligibiliteYmd
    ) {
      return true;
    }
    return false;
  }

  isDateInSelectedRange(date: string): boolean {
    if (!this.form.dateDebut) return false;
    const fin = this.form.dateFin || this.form.dateDebut;
    return date >= this.form.dateDebut && date <= fin;
  }

  onCalendarDayClick(cell: { date: string | null; blocked: boolean }): void {
    if (!cell.date || cell.blocked) return;

    if (!this.isDateFinManuelle()) {
      this.form.dateDebut = cell.date;
      this.form.dateFin = '';
      this.selectingEnd = false;
      this.checkDisponibilite();
      return;
    }

    if (!this.form.dateDebut || !this.selectingEnd) {
      this.form.dateDebut = cell.date;
      this.form.dateFin = '';
      this.selectingEnd = true;
      this.checkDisponibilite();
      return;
    }

    if (cell.date < this.form.dateDebut) {
      this.form.dateFin = this.form.dateDebut;
      this.form.dateDebut = cell.date;
    } else {
      this.form.dateFin = cell.date;
    }
    this.selectingEnd = false;
    this.checkDisponibilite();
  }

  /**
   * Occupation du mois affiché : absents par jour, jours saturés par le quota de la
   * cellule et mois interdits. Les jours saturés sont grisés et non sélectionnables.
   */
  private loadMonthBlockedDays(): void {
    if (!this.employeId) return;
    const y = this.calendarMonth.getFullYear();
    const m = this.calendarMonth.getMonth();
    const lastDay = new Date(y, m + 1, 0).getDate();
    const moisInterditDays = (): Set<string> => {
      const next = new Set<string>();
      if (this.moisInterdits.includes(m + 1)) {
        for (let day = 1; day <= lastDay; day++) {
          next.add(`${y}-${String(m + 1).padStart(2, '0')}-${String(day).padStart(2, '0')}`);
        }
      }
      return next;
    };

    this.svc.getDisponibiliteMois(this.employeId, y, m + 1).subscribe({
      next: (r) => {
        this.moisInterdits = r.moisInterdits?.length ? r.moisInterdits : this.moisInterdits;
        this.quotaCellule = r.quota;
        this.celluleNom = r.nodeNom;
        this.effectifCellule = r.effectif;
        const next = moisInterditDays();
        const info = new Map<string, { absents: number; sature: boolean; dejaDemande: boolean }>();
        for (const j of r.jours ?? []) {
          info.set(j.jour, { absents: j.absents, sature: j.sature, dejaDemande: j.dejaDemande });
          if (j.sature || j.moisInterdit) next.add(j.jour);
        }
        this.joursInfo = info;
        this.blockedDays = next;
        this.cdr.detectChanges();
      },
      error: () => {
        this.joursInfo = new Map();
        this.blockedDays = moisInterditDays();
        this.cdr.detectChanges();
      },
    });
  }

  /** Infobulle d'un jour du calendrier : occupation ou motif du blocage. */
  dayTitle(date: string | null): string {
    if (!date) return '';
    const month = Number(date.slice(5, 7));
    if (this.moisInterdits.includes(month)) return 'Mois interdit aux congés';
    if (
      this.form.typeConge === TypeConge.Annuel
      && this.dateEligibiliteYmd
      && date < this.dateEligibiliteYmd
    ) {
      return `Congé annuel possible à partir du ${this.dateEligibiliteLabel}`;
    }
    const info = this.joursInfo.get(date);
    if (!info) return '';
    const cellule = this.celluleNom ? ` — ${this.celluleNom}` : '';
    if (info.dejaDemande) return `Vous avez déjà une demande ce jour${cellule}`;
    if (this.quotaCellule === null) return `${info.absents} absent(s)${cellule}`;
    const etat = info.sature ? 'complet' : 'disponible';
    return `${info.absents}/${this.quotaCellule} absent(s) — ${etat}${cellule}`;
  }

  onTypeCongeChange(): void {
    if (this.form.typeConge !== TypeConge.Exceptionnel) this.form.typeExceptionnel = null;
    this.form.dateFin = '';
    this.rafraichirDecompte();
    this.selectingEnd = false;
    this.touchDraft();
    this.cdr.detectChanges();
  }

  isExceptionnel(): boolean    { return this.form.typeConge === TypeConge.Exceptionnel; }
  isDateFinManuelle(): boolean { return this.form.typeConge === TypeConge.Annuel; }

  submit(): void {
    if (!this.form.dateDebut) {
      this.showToast('La date de début est obligatoire.', 'error'); return;
    }
    if (
      this.form.typeConge === TypeConge.Annuel &&
      this.dateEligibiliteYmd &&
      this.form.dateDebut < this.dateEligibiliteYmd
    ) {
      this.showToast(
        `Le congé annuel peut commencer à partir du ${this.dateEligibiliteLabel}. Vous pouvez déposer la demande maintenant pour une période ultérieure.`,
        'error',
      );
      return;
    }
    if (this.isDateFinManuelle()) {
      // v198 — Un seul jour : sans date de fin, la demande porte sur le jour choisi.
      if (!this.form.dateFin) {
        this.form.dateFin = this.form.dateDebut;
        this.selectingEnd = false;
      }
      if (new Date(this.form.dateFin) < new Date(this.form.dateDebut)) {
        this.showToast('La date de fin doit être après la date de début.', 'error'); return;
      }
    }
    if (this.isExceptionnel() && !this.form.typeExceptionnel) {
      this.showToast('Veuillez sélectionner un événement exceptionnel.', 'error'); return;
    }

    // Congé exceptionnel : fin calculée selon l'événement ; toujours envoyée (le serveur l'exige).
    const fin = this.finChoisie();
    const debutIso = this.form.dateDebut + 'T00:00:00Z';
    const finIso = fin + 'T00:00:00Z';

    this.svc.getDisponibilite(this.employeId, debutIso, finIso).subscribe({
      next: (r) => {
        if (!r.ok) {
          this.disponibiliteMotif = r.motif;
          this.showToast(r.motif || 'Période indisponible.', 'error');
          return;
        }
        this.sendDemande(debutIso, finIso);
      },
      error: () => {
        this.disponibiliteMotif = 'Impossible de vérifier la disponibilité. Réessayez.';
        this.showToast('Impossible de vérifier la disponibilité de la période.', 'error');
      }
    });
  }

  /** Fin de la demande : saisie (annuel) ou calculée selon l'événement (exceptionnel). */
  private finChoisie(): string {
    return finDeLaDemande(this.form.typeConge, this.form.typeExceptionnel, this.form.dateDebut, this.form.dateFin);
  }

  private sendDemande(debutIso: string, finIso: string): void {
    const cmd: DemanderCongeCommand = {
      employeId:        this.employeId,
      typeConge:        this.form.typeConge,
      dateDebut:        debutIso,
      dateFin:          finIso,
      motif:            this.form.motif || null,
      typeExceptionnel: this.form.typeExceptionnel ?? null
    };

    this.svc.demanderConge(cmd).subscribe({
      next: (r) => {
        this.showModal = false;
        this.disponibiliteMotif = null;
        this.draftBinder?.clear();
        // v171 — Le formulaire reste dans la page : il revient vide, le calendrier montre la demande.
        this.form = {
          employeId: this.employeId, typeConge: TypeConge.Annuel,
          dateDebut: '', dateFin: '', motif: null, typeExceptionnel: null
        };
        this.decompte = null;
        this.selectingEnd = false;
        this.loadMonthBlockedDays();
        this.loadDemandes();
        this.loadSolde();
        this.showToast(r?.valideeDirectement ? 'Congé validé.' : 'Demande envoyée !', 'success');
      },
      error: (err) => {
        this.showToast(formatHttpErrorMessage(err, 'Impossible d’enregistrer la demande.'), 'error');
      }
    });
  }

  /** v198 — Exception « valide lui-même ses congés » : il annule aussi ses congés validés non terminés. */
  valideSesConges = false;

  canAnnuler(d: DemandeCongeDto): boolean {
    const s = normalizeStatutDemande(d.statut);
    if (s === StatutDemande.EnAttente || s === StatutDemande.EnAttenteRh) return true;
    return this.valideSesConges && (s === StatutDemande.Validee || s === StatutDemande.Suspendue)
      && String(d.dateFin).slice(0, 10) >= dateDuJourIso();
  }

  async annuler(d: DemandeCongeDto): Promise<void> {
    const ok = await this.confirmService.confirm({
      title: 'Annuler la demande',
      message: 'Annuler cette demande ?',
      confirmLabel: 'Annuler la demande',
      variant: 'danger',
    });
    if (!ok) return;
    this.svc.annulerConge(d.id, this.employeId).subscribe({
      next: () => { this.loadDemandes(); this.loadSolde(); this.loadMonthBlockedDays(); this.showToast('Demande annulée.', 'success'); },
      error: (err) => this.showToast(formatHttpErrorMessage(err, 'Impossible d\'annuler.'), 'error')
    });
  }

  getStatutClass(statut: StatutDemande): string {
    const s = normalizeStatutDemande(statut);
    // v171 — Couleurs de statut communes : en attente ambre, validée lagon, refusée corail, annulée gris.
    const map: Partial<Record<StatutDemande, string>> = {
      [StatutDemande.EnAttente]:   'ky-badge--warning',
      [StatutDemande.EnAttenteRh]: 'ky-badge--warning',
      [StatutDemande.Validee]:     'ky-badge--success',
      [StatutDemande.Refusee]:     'ky-badge--danger',
      [StatutDemande.Annulee]:     'ky-badge--neutral',
      [StatutDemande.Suspendue]:   'ky-badge--warning'
    };
    return map[s] || 'ky-badge--neutral';
  }

  getSoldePercent(): number {
    if (!this.solde || this.solde.soldeInitial === 0) return 0;
    return Math.round((this.solde.soldeRestant / this.solde.soldeInitial) * 100);
  }

  showToast(message: string, type: 'success' | 'error'): void {
    if (type === 'error') this.toastSvc.error(message);
    else this.toastSvc.success(message);
  }
}

/** v198 — Date du jour (AAAA-MM-JJ, heure locale). */
function dateDuJourIso(): string {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}
