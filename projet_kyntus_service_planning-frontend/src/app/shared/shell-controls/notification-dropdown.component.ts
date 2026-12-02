import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import {
  KyntusNotificationHubService,
  type KyntusNotification,
} from '../../core/notifications/kyntus-notification-hub.service';
import { KyntusShellUiService } from '../../core/notifications/kyntus-shell-ui.service';
import { KyntusSessionService } from '../../core/session/kyntus-session.service';
import { KyNotificationLigneComponent } from './notification-ligne.component';

@Component({
  selector: 'app-shell-notification-dropdown',
  standalone: true,
  imports: [KyNotificationLigneComponent],
  template: `
    @if (shellUi.dropdownOpen()) {
      <div class="ks-notif-dropdown ky-slide-down" (click)="$event.stopPropagation()">
        <div class="ks-notif-dropdown-head">
          <span>Notifications</span>
          <button type="button" class="ks-notif-mark-all" (click)="hub.markAllAsRead()">
            Tout marquer lu
          </button>
        </div>
        <div class="ks-notif-dropdown-body">
          @if (hub.notifications().length === 0) {
            <p class="ks-notif-empty">Aucune notification</p>
          } @else {
            <ul>
              @for (n of recentes(); track n.id) {
                <li>
                  <ky-notification-ligne [n]="n" [monAuthId]="monAuthId" [compacte]="true" [maintenant]="maintenant()"
                    (ouvrir)="onOpen($event)" (marquer)="hub.markAsRead($event.id)" (supprimer)="hub.supprimer($event)" />
                </li>
              }
            </ul>
          }
        </div>
        <div class="ks-notif-dropdown-foot">
          <button type="button" (click)="openCenter()">Centre de notifications</button>
        </div>
      </div>
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ShellNotificationDropdownComponent {
  readonly hub = inject(KyntusNotificationHubService);
  readonly shellUi = inject(KyntusShellUiService);
  /** v109 : « Vous » quand on est soi-même l'auteur. */
  readonly monAuthId = inject(KyntusSessionService).getAuthUserId() || null;
  readonly maintenant = signal(Date.now());
  /** v62 : les 20 plus récentes dans le menu ; toutes dans le centre de notifications. */
  readonly recentes = computed(() => this.hub.notifications().slice(0, 20));

  constructor() {
    const horloge = setInterval(() => this.maintenant.set(Date.now()), 30_000);
    inject(DestroyRef).onDestroy(() => clearInterval(horloge));
  }

  async onOpen(n: KyntusNotification): Promise<void> {
    // v62 : le menu se ferme tout de suite, puis la page concernée s'ouvre.
    this.shellUi.closeDropdown();
    await this.hub.openNotification(n);
  }

  async openCenter(): Promise<void> {
    await this.hub.openNotificationsCenter();
    this.shellUi.closeDropdown();
  }
}
