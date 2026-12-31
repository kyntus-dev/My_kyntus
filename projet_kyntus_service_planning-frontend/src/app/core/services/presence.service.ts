import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import type { PaieValidationDto, PresenceAgentDto, PresenceGrilleDto, PresenceSaisieRequest } from '../models/presence.models';

/** v202 — Date d'intégration en production : automatique (case « En formation » décochée) et saisie à la main. */
export interface IntegrationProductionDto {
  enFormation: boolean;
  aEteEnFormation: boolean;
  dateAutomatique: string | null;
  dateSaisie: string | null;
  dateEntree: string | null;
}

/** Tableau des présences : lecture du périmètre et saisies des responsables. */
@Injectable({ providedIn: 'root' })
export class PresenceService {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/planning/presences';

  /** v140 : vue « tableau » = écran Tableau des présences (consultation étendue des chefs de projet et superviseurs). */
  grille(du: string, au: string, vue?: 'tableau'): Observable<PresenceGrilleDto> {
    let params = new HttpParams().set('du', du).set('au', au);
    if (vue) params = params.set('vue', vue);
    return this.http.get<PresenceGrilleDto>(this.base, { params });
  }

  /** Enregistre une journée (ou une période) et renvoie la ligne de l'agent recalculée. */
  saisir(body: PresenceSaisieRequest, du: string, au: string): Observable<PresenceAgentDto> {
    return this.http.put<PresenceAgentDto>(`${this.base}/jour`, body, { params: new HttpParams().set('du', du).set('au', au) });
  }

  /** v202 — Date d'intégration en production d'un agent (Admin / RH). */
  integration(guid: string): Observable<IntegrationProductionDto> {
    return this.http.get<IntegrationProductionDto>(`${this.base}/integration/${guid}`);
  }

  /** v202 — Saisit la date d'intégration en production ; null : retour à la date automatique. */
  definirIntegration(guid: string, date: string | null): Observable<IntegrationProductionDto> {
    return this.http.put<IntegrationProductionDto>(`${this.base}/integration/${guid}`, { date });
  }

  // v58 — Validation du tableau de paie : lecture ouverte, écriture réservée au RH (le serveur
  // refuse les autres rôles, quel que soit l'écran).

  validationPaie(du: string, au: string): Observable<PaieValidationDto> {
    return this.http.get<PaieValidationDto>(`${this.base}/paie/validation`, {
      params: new HttpParams().set('du', du).set('au', au),
    });
  }

  validerPaie(du: string, au: string, commentaire?: string): Observable<PaieValidationDto> {
    return this.http.post<PaieValidationDto>(`${this.base}/paie/validation`, { commentaire: commentaire ?? null }, {
      params: new HttpParams().set('du', du).set('au', au),
    });
  }

  rouvrirPaie(du: string, au: string): Observable<PaieValidationDto> {
    return this.http.delete<PaieValidationDto>(`${this.base}/paie/validation`, {
      params: new HttpParams().set('du', du).set('au', au),
    });
  }
}
