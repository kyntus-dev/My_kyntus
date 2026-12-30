import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { map } from 'rxjs/operators';
import {
  DemandeCongeDto, DecompteCongeDto, SoldeCongeDto, DemanderCongeCommand,
  ValiderCongeRequest, RefuserCongeRequest, StatutDemande,
  PeriodesInterditesDto, PeriodesInterditesScopesDto, QuotaCongeServiceDto, CongeDisponibiliteDto,
  EquipeCongesDto, CongeDisponibiliteMoisDto, CelluleCongesDto, CongeWorkflowDto,
  ModifierCongeRequest, ModifierCongeResult, ChangerStatutCongeRequest, ChangerStatutCongeResult } from '../models/conge.models';

@Injectable({ providedIn: 'root' })
export class CongeService {
  private readonly base = '/api/conges';

  constructor(private http: HttpClient) {}

  getDemandesByEmploye(employeId: string, statut?: StatutDemande): Observable<DemandeCongeDto[]> {
    const params = statut !== undefined ? `?statut=${statut}` : '';
    return this.http.get<DemandeCongeDto[]>(`${this.base}/employe/${employeId}${params}`);
  }

  /** v99 — Jours qui seront décomptés pour un congé annuel sur cette période (rien n'est enregistré). */
  getDecompte(employeId: string, du: string, au: string): Observable<DecompteCongeDto> {
    const q = `?du=${encodeURIComponent(du.slice(0, 10))}&au=${encodeURIComponent(au.slice(0, 10))}`;
    return this.http.get<DecompteCongeDto>(`${this.base}/employe/${employeId}/decompte${q}`);
  }

  getSolde(employeId: string, annee?: number): Observable<SoldeCongeDto> {
    const params = annee !== undefined ? `?annee=${annee}` : '';
    return this.http.get<SoldeCongeDto>(`${this.base}/employe/${employeId}/solde${params}`);
  }

  getHistorique(employeId: string, annee: number): Observable<DemandeCongeDto[]> {
    return this.http.get<DemandeCongeDto[]>(
      `${this.base}/employe/${employeId}/historique?annee=${annee}`
    );
  }

  /** Congés de l'équipe du responsable connecté (périmètre de l'organisation RH). */
  /** v215 — `validation` : seulement les personnes dont on valide les congés (contrat, ou pôles et cellules). */
  getCongesEquipe(annee: number, validation = false): Observable<EquipeCongesDto> {
    return this.http.get<EquipeCongesDto>(`${this.base}/equipe?annee=${annee}${validation ? '&validation=true' : ''}`);
  }

  getHistoriqueRh(annee: number): Observable<DemandeCongeDto[]> {
    return this.http.get<DemandeCongeDto[]>(`${this.base}/historique?annee=${annee}`);
  }

  getPendingRhCount(): Observable<number> {
    return this.http.get<{ count: number }>(`${this.base}/rh/pending-count`).pipe(
      map((r) => r.count ?? 0),
    );
  }

  getDisponibilite(employeId: string, debut: string, fin: string): Observable<CongeDisponibiliteDto> {
    return this.http.get<CongeDisponibiliteDto>(
      `${this.base}/disponibilite?employeId=${employeId}&debut=${encodeURIComponent(debut)}&fin=${encodeURIComponent(fin)}`
    );
  }

  /** Occupation du mois : absents par jour et jours saturés (calendrier grisé). */
  getDisponibiliteMois(employeId: string, annee: number, mois: number): Observable<CongeDisponibiliteMoisDto> {
    return this.http.get<CongeDisponibiliteMoisDto>(
      `${this.base}/disponibilite/mois?employeId=${employeId}&annee=${annee}&mois=${mois}`
    );
  }

  /** Absences des collègues de sa propre cellule (nom, dates, statut). */
  getCongesMaCellule(annee: number): Observable<CelluleCongesDto> {
    return this.http.get<CelluleCongesDto>(`${this.base}/ma-cellule?annee=${annee}`);
  }

  getWorkflow(): Observable<CongeWorkflowDto> {
    return this.http.get<CongeWorkflowDto>(`${this.base}/config/workflow`);
  }

  /** Bascule du circuit (Admin). */
  updateWorkflow(etapeRhRequise: boolean): Observable<CongeWorkflowDto> {
    return this.http.put<CongeWorkflowDto>(`${this.base}/config/workflow`, { etapeRhRequise });
  }

  getPeriodesInterdites(query?: {
    scopeKind?: string;
    scopeId?: string;
    employeId?: string;
    departmentId?: string;
    poleId?: string;
    celluleId?: string;
    serviceId?: string;
  }): Observable<PeriodesInterditesDto> {
    const params: Record<string, string> = {};
    if (query?.scopeKind) params['scopeKind'] = query.scopeKind;
    if (query?.scopeId) params['scopeId'] = query.scopeId;
    if (query?.employeId) params['employeId'] = query.employeId;
    if (query?.departmentId) params['departmentId'] = query.departmentId;
    if (query?.poleId) params['poleId'] = query.poleId;
    if (query?.celluleId) params['celluleId'] = query.celluleId;
    if (query?.serviceId) params['serviceId'] = query.serviceId;
    return this.http.get<PeriodesInterditesDto>(`${this.base}/config/periodes-interdites`, { params });
  }

  getPeriodesInterditesScopes(): Observable<PeriodesInterditesScopesDto> {
    return this.http.get<PeriodesInterditesScopesDto>(`${this.base}/config/periodes-interdites/scopes`);
  }

  updatePeriodesInterdites(
    mois: number[],
    updatedBy?: string,
    scopeKind?: string,
    scopeId?: string,
  ): Observable<PeriodesInterditesDto> {
    return this.http.put<PeriodesInterditesDto>(`${this.base}/config/periodes-interdites`, {
      mois,
      updatedBy: updatedBy ?? null,
      scopeKind: scopeKind ?? null,
      scopeId: scopeId ?? null,
    });
  }

  deletePeriodesInterditesScope(scopeKind: string, scopeId: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/config/periodes-interdites`, {
      params: { scopeKind, scopeId },
    });
  }

  /** v197 — Comptes (e-mails) qui ne voient que leur ligne dans le tableau des présences (service Planning). */
  getVuePersonnellePresence(): Observable<string[]> {
    return this.http.get<string[]>('/api/planning/presences/vue-personnelle');
  }

  /** v197 — Active ou retire « Tableau de présence : sa ligne seulement » pour un compte. */
  putVuePersonnellePresence(email: string, actif: boolean): Observable<void> {
    return this.http.put<void>('/api/planning/presences/vue-personnelle', { email, actif });
  }

  /** v194 — Collaborateurs en exception aux règles de congés. */
  getExceptionsConge(): Observable<ExceptionCongeDto[]> {
    return this.http.get<ExceptionCongeDto[]>(`${this.base}/config/exceptions`);
  }

  /** v194 — Règle l'exception d'un collaborateur (aucune case cochée : supprimée). */
  putExceptionConge(employeId: string, regle: ExceptionCongeRegle, email?: string): Observable<void> {
    return this.http.put<void>(`${this.base}/config/exceptions/${employeId}`, { ...regle, email: email ?? null });
  }

  getQuotasService(superviseurId: string): Observable<QuotaCongeServiceDto[]> {
    return this.http.get<QuotaCongeServiceDto[]>(
      `${this.base}/config/quotas-service?superviseurId=${superviseurId}`
    );
  }

  upsertQuotaService(
    serviceId: string,
    maxAbsentsSimultanes: number,
    superviseurId: string,
    scopeKind?: string | null
  ): Observable<QuotaCongeServiceDto> {
    return this.http.put<QuotaCongeServiceDto>(`${this.base}/config/quotas-service`, {
      serviceId,
      maxAbsentsSimultanes,
      superviseurId,
      scopeKind: scopeKind ?? null
    });
  }

  /** v197 : valideeDirectement = demande validée dès l'envoi (exception « valide lui-même ses congés »). */
  demanderConge(cmd: DemanderCongeCommand): Observable<{ id: string; valideeDirectement?: boolean }> {
    return this.http.post<{ id: string; valideeDirectement?: boolean }>(this.base, cmd);
  }

  /** v198 — Le compte connecté valide-t-il lui-même ses congés (exception) ? */
  getMonException(): Observable<{ valideSesConges: boolean }> {
    return this.http.get<{ valideSesConges: boolean }>(`${this.base}/mon-exception`);
  }

  annulerConge(demandeId: string, employeId: string): Observable<void> {
    return this.http.put<void>(`${this.base}/${demandeId}/annuler?employeId=${employeId}`, {});
  }

  getDemandesByManager(managerId: string): Observable<DemandeCongeDto[]> {
    return this.http.get<DemandeCongeDto[]>(`${this.base}/manager/${managerId}`);
  }

  /** Compat : oriente selon statut côté API. */
  validerConge(demandeId: string, req: ValiderCongeRequest): Observable<void> {
    return this.http.put<void>(`${this.base}/${demandeId}/valider`, req);
  }

  validerCongeSuperviseur(demandeId: string, req: ValiderCongeRequest): Observable<void> {
    return this.http.put<void>(`${this.base}/${demandeId}/valider-superviseur`, req);
  }

  validerCongeRh(demandeId: string, req: ValiderCongeRequest): Observable<void> {
    return this.http.put<void>(`${this.base}/${demandeId}/valider-rh`, req);
  }

  /** v64.2 — Modifier les dates d'une demande (en attente ou validée) : Admin / RH, droit « Modifier les demandes de congé ». */
  modifierConge(demandeId: string, req: ModifierCongeRequest): Observable<ModifierCongeResult> {
    return this.http.put<ModifierCongeResult>(`${this.base}/${demandeId}/modifier`, req);
  }

  /** v111 — congé validé ou suspendu → Validé, Suspendu, À confirmer plus tard ou Annulé. */
  changerStatutConge(demandeId: string, req: ChangerStatutCongeRequest): Observable<ChangerStatutCongeResult> {
    return this.http.put<ChangerStatutCongeResult>(`${this.base}/${demandeId}/statut`, req);
  }

  refuserConge(demandeId: string, req: RefuserCongeRequest): Observable<void> {
    return this.http.put<void>(`${this.base}/${demandeId}/refuser`, req);
  }
}

/** v194 — Exception aux règles de congés d'un collaborateur. */
export interface ExceptionCongeRegle {
  sansPeriodesInterdites: boolean;
  sansQuota: boolean;
  valideSesConges: boolean;
  motif?: string | null;
}

export interface ExceptionCongeDto extends ExceptionCongeRegle {
  employeId: string;
  nom?: string | null;
  email?: string | null;
  updatedAt: string;
}
