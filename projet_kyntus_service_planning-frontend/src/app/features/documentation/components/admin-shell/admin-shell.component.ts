import { Component, Input } from '@angular/core';

import { KyntusPageHeaderComponent } from '../../../../shared/components/ui/kyntus-page-header.component';

@Component({
  standalone: true,
  selector: 'app-admin-shell',
  imports: [KyntusPageHeaderComponent],
  templateUrl: './admin-shell.component.html',
})
export class AdminShellComponent {
  @Input({ required: true }) title = '';
  @Input({ required: true }) description = '';
  /** Conservé pour compatibilité des pages : l'en-tête commun n'affiche plus d'icône (v178). */
  @Input() iconName = 'settings';
}
