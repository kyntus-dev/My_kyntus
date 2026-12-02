import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import type { GlpiAlertes, GlpiEtat, GlpiFiltres, GlpiListe, GlpiReglagesAlertes, GlpiTableau } from './glpi-dashboard.models';
import { parametres } from './glpi-dashboard.util';

/**
 * Dashboard GLPI — appels en lecture seule vers le service GLPI (via la passerelle). Aucun identifiant
 * de base n'est connu du navigateur : seul le serveur lit GLPI, et il vérifie le droit à chaque appel.
 */
@Injectable({ providedIn: 'root' })
export class GlpiDashboardService {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/glpi';

  tableau(f: GlpiFiltres): Observable<GlpiTableau> {
    return this.http.get<GlpiTableau>(`${this.base}/tableau`, { params: parametres(f) });
  }

  /** Relit GLPI tout de suite (au plus toutes les 10 s côté serveur), puis renvoie l'état. */
  actualiser(): Observable<GlpiEtat> {
    return this.http.get<GlpiEtat>(`${this.base}/actualiser`);
  }

  tickets(f: GlpiFiltres, segment: string): Observable<GlpiListe> {
    return this.http.get<GlpiListe>(`${this.base}/tickets`, { params: parametres(f, segment) });
  }

  /** v93d — alertes mail : réglages et derniers envois (rien n'est écrit dans GLPI). */
  alertes(): Observable<GlpiAlertes> {
    return this.http.get<GlpiAlertes>(`${this.base}/alertes`);
  }

  reglerAlertes(r: GlpiReglagesAlertes): Observable<GlpiAlertes> {
    return this.http.put<GlpiAlertes>(`${this.base}/alertes`, r);
  }

  testerAlertes(destinataires: string[]): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`${this.base}/alertes/test`, { destinataires });
  }
}
