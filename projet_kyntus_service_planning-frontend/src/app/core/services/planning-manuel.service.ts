import { Injectable, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, firstValueFrom } from 'rxjs';
import type {
  PlanningManuelCase,
  PlanningManuelEquipe,
  PlanningManuelMois,
  PlanningManuelSaisieResultat,
  PlanningManuelSemaineEnvoyee,
} from '../../features/planning-manuel/planning-manuel.util';

/** Route de la page « Planning Facturation » (planning saisi à la main). */
export const PLANNING_MANUEL_ROUTE = '/planning-facturation';

/** v131 — Planning saisi à la main (Facturation) : équipes visibles, grille du mois, saisie des cases. */
@Injectable({ providedIn: 'root' })
export class PlanningManuelApiService {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/planning/planning-manuel';

  equipes(): Observable<PlanningManuelEquipe[]> {
    return this.http.get<PlanningManuelEquipe[]>(`${this.base}/equipes`);
  }

  mois(equipe: number, annee: number, mois: number): Observable<PlanningManuelMois> {
    return this.http.get<PlanningManuelMois>(`${this.base}/mois`, { params: { equipe, annee, mois } });
  }

  saisir(equipeId: number, cases: PlanningManuelCase[]): Observable<PlanningManuelSaisieResultat> {
    return this.http.put<PlanningManuelSaisieResultat>(`${this.base}/cases`, { equipeId, cases });
  }

  /** v196 — Envoie à chaque agent son planning des semaines non terminées du mois (e-mail, notification). */
  envoyer(equipeId: number, annee: number, mois: number): Observable<PlanningManuelSemaineEnvoyee[]> {
    return this.http.post<PlanningManuelSemaineEnvoyee[]>(`${this.base}/envoyer`, { equipeId, annee, mois });
  }
}

/**
 * v131 — L'entrée « Planning Facturation » n'apparaît qu'aux personnes qui voient une équipe à planning manuel
 * (l'équipe, son encadrement, Admin / RH) : le serveur en décide.
 */
@Injectable({ providedIn: 'root' })
export class PlanningManuelAccessService {
  private readonly api = inject(PlanningManuelApiService);
  private chargement: Promise<boolean> | null = null;
  private chargeLe = 0;
  readonly acces = signal<boolean | null>(null);

  charger(): Promise<boolean> {
    if (!this.chargement || Date.now() - this.chargeLe > 60_000) {
      this.chargeLe = Date.now();
      this.chargement = firstValueFrom(this.api.equipes())
        .then((e) => e.length > 0)
        .catch(() => false)
        .then((a) => {
          this.acces.set(a);
          return a;
        });
    }
    return this.chargement;
  }
}
