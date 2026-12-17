import { CommonModule } from '@angular/common';
import { Component, Input } from '@angular/core';

@Component({
  selector: 'app-status-badge',
  standalone: true,
  imports: [CommonModule],
  template: `
    <span
      class="ky-badge whitespace-nowrap"
      [ngClass]="styles[status] || fallback"
    >
      {{ statusLabels[status] || status }}
    </span>
  `,
})
export class StatusBadgeComponent {
  @Input({ required: true }) status!: string;

  readonly statusLabels: Record<string, string> = {
    Generated: 'Document généré',
    Approved: 'Approuvé',
    Pending: 'En attente',
    Rejected: 'Rejeté',
    Cancelled: 'Annulé',
  };

  /** v170 — Mêmes couleurs de statut que le reste de l'application (badges ky-badge--*). */
  readonly styles: Record<string, string> = {
    Generated: 'ky-badge--success',
    Approved: 'ky-badge--info',
    Pending: 'ky-badge--warning',
    Rejected: 'ky-badge--danger',
    Cancelled: 'ky-badge--neutral',
  };

  readonly fallback = 'ky-badge--neutral';
}
