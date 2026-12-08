// features/contract/contract-routing-module.ts
// ✅ VERSION MISE À JOUR — ajoute la route notifications

import { NgModule } from '@angular/core';
import { RouterModule, Routes } from '@angular/router';
import { AuthGuard } from '../../guard/guards/auth';

const routes: Routes = [
  // ── Liste des contrats ──
  {
    path: '',
    loadComponent: () =>
      import('./pages/contract-list/contract-list.component')
        .then(m => m.ContractListComponent)
  },
  // ── 🆕 Liste des notifications ──
  {
    path: 'notifications',
    redirectTo: '/notifications',
    pathMatch: 'full',
  },
  // ── Nouveau contrat ── (v117 : « Contrats › Modifier »)
  {
    path: 'new',
    canActivate: [AuthGuard],
    data: { ouvertureIam: 'rh.contrats', capabilityVerb: 'Act' },
    loadComponent: () =>
      import('./pages/contract-form/contract-form.component')
        .then(m => m.ContractFormComponent)
  },
  // ── Détail contrat ──
  {
    path: ':id',
    loadComponent: () =>
      import('./pages/contract-detail/contract-detail.component')
        .then(m => m.ContractDetailComponent)
  },
  // ── Modifier contrat ── (v117 : « Contrats › Modifier »)
  {
    path: ':id/edit',
    canActivate: [AuthGuard],
    data: { ouvertureIam: 'rh.contrats', capabilityVerb: 'Act' },
    loadComponent: () =>
      import('./pages/contract-form/contract-form.component')
        .then(m => m.ContractFormComponent)
  }
];

@NgModule({
  imports: [RouterModule.forChild(routes)],
  exports: [RouterModule]
})
export class ContractRoutingModule {}