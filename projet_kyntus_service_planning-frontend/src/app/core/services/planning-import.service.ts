import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import type { ImportLigne } from '../../features/planning/lib/planning-import.util';

/** v167 — Journée du fichier comparée à l'application. */
export interface PlanningImportCase {
  jour: string;
  fichier: string;
  avant: string | null;
  apres: string | null;
  /** « modifiee », « identique », « ignoree » ou « erreur ». */
  statut: 'modifiee' | 'identique' | 'ignoree' | 'erreur';
  motif: string | null;
}

export interface PlanningImportLigne {
  nom: string;
  userId: number | null;
  personne: string | null;
  equipe: string | null;
  erreur: string | null;
  jours: PlanningImportCase[];
}

export interface PlanningImportResultat {
  applique: boolean;
  personnes: number;
  modifiees: number;
  identiques: number;
  ignorees: number;
  erreurs: number;
  lignes: PlanningImportLigne[];
}

/** v167 — Import d'un planning fait hors de l'application : aperçu, puis remplacement des journées. */
@Injectable({ providedIn: 'root' })
export class PlanningImportService {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/planning/import-excel';

  envoyer(lignes: ImportLigne[], appliquer: boolean): Observable<PlanningImportResultat> {
    return this.http.post<PlanningImportResultat>(this.base, { lignes, appliquer });
  }
}
