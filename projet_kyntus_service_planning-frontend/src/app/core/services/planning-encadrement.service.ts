import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import type {
  CandidatEncadrementDto,
  CaseEncadrementRequest,
  ConfigEncadrementDto,
  HoraireEncadrementDto,
  MembreEncadrementDto,
  PoleEncadrementDto,
  PolesEncadrementDto,
  ResponsablesEncadrementDto,
  SemaineEncadrementDto,
} from '../models/planning-encadrement.models';

/** v100 — Planning de l'encadrement : pôles, semaine, génération, publication, horaires et membres. */
@Injectable({ providedIn: 'root' })
export class PlanningEncadrementService {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/planning/encadrement';

  poles(): Observable<PolesEncadrementDto> {
    return this.http.get<PolesEncadrementDto>(`${this.base}/poles`);
  }

  semaine(pole: number, lundi: string): Observable<SemaineEncadrementDto> {
    return this.http.get<SemaineEncadrementDto>(`${this.base}/semaine`, { params: { pole, lundi } });
  }

  generer(poleId: number, lundi: string): Observable<SemaineEncadrementDto> {
    return this.http.post<SemaineEncadrementDto>(`${this.base}/generer`, { poleId, lundi });
  }

  publier(poleId: number, lundi: string, publier: boolean): Observable<SemaineEncadrementDto> {
    return this.http.post<SemaineEncadrementDto>(`${this.base}/${publier ? 'publier' : 'depublier'}`, { poleId, lundi });
  }

  modifierCase(body: CaseEncadrementRequest): Observable<void> {
    return this.http.put<void>(`${this.base}/case`, body);
  }

  config(pole: number): Observable<ConfigEncadrementDto> {
    return this.http.get<ConfigEncadrementDto>(`${this.base}/config`, { params: { pole } });
  }

  enregistrerHoraires(pole: number, horaires: HoraireEncadrementDto[]): Observable<ConfigEncadrementDto> {
    return this.http.put<ConfigEncadrementDto>(`${this.base}/horaires`, horaires, { params: { pole } });
  }

  candidats(pole: number): Observable<CandidatEncadrementDto[]> {
    return this.http.get<CandidatEncadrementDto[]>(`${this.base}/candidats`, { params: { pole } });
  }

  enregistrerMembres(pole: number, membres: MembreEncadrementDto[]): Observable<ConfigEncadrementDto> {
    return this.http.put<ConfigEncadrementDto>(`${this.base}/membres`, membres, { params: { pole } });
  }

  /** v116 — Responsables des plannings Formation / Qualité. */
  /** v147 — Équipes managériales (Admin). */
  creerEquipe(nom: string): Observable<PoleEncadrementDto> {
    return this.http.post<PoleEncadrementDto>(`${this.base}/equipes`, { nom });
  }

  renommerEquipe(numero: number, nom: string): Observable<void> {
    return this.http.put<void>(`${this.base}/equipes/${numero}`, { nom });
  }

  supprimerEquipe(numero: number): Observable<void> {
    return this.http.delete<void>(`${this.base}/equipes/${numero}`);
  }

  responsables(pole: number): Observable<ResponsablesEncadrementDto> {
    return this.http.get<ResponsablesEncadrementDto>(`${this.base}/responsables`, { params: { pole } });
  }

  enregistrerResponsables(pole: number, userIds: number[]): Observable<ResponsablesEncadrementDto> {
    return this.http.put<ResponsablesEncadrementDto>(`${this.base}/responsables`, { userIds }, { params: { pole } });
  }
}
