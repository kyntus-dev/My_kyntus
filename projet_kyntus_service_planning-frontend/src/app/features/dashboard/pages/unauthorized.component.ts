import { ChangeDetectionStrategy, Component } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterLink } from '@angular/router';
import { redirectToAuthLogin } from '../../../core/session/kyntus-auth-refresh.service';

@Component({
  selector: 'app-unauthorized',
  standalone: true,
  imports: [CommonModule, RouterLink],
  template: `
    <div class="unauthorized ky-fade-up">
      <div class="unauthorized-carte">
        <p class="unauthorized-kicker">Accès refusé</p>
        <h1 class="unauthorized-code">403</h1>
        <p class="unauthorized-text">Vous n'avez pas accès à cette page.</p>
        <div class="unauthorized-actions">
          <a class="ky-btn-secondary" routerLink="/home">Accueil</a>
          <button type="button" class="ky-btn-primary" (click)="goLogin()">Retour au login</button>
        </div>
      </div>
    </div>
  `,
  styles: [`
    .unauthorized {
      display: flex;
      flex-direction: column;
      align-items: center;
      justify-content: center;
      min-height: 100vh;
      gap: 1rem;
      background: var(--bg-primary);
      text-align: center;
      padding: 1.5rem;
      font-family: var(--font-sans);
    }
    /* v180 — carte Kyntus Horizon, comme les en-têtes de page */
    .unauthorized-carte {
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: 0.75rem;
      width: min(100%, 440px);
      padding: 2rem 2.5rem;
      border: 1px solid var(--border-color);
      border-radius: 18px;
      background-color: var(--bg-card);
      background-image: radial-gradient(120% 160% at 100% 0%, rgb(242 112 79 / 0.08) 0%, transparent 55%);
      box-shadow: 0 1px 2px rgb(20 33 61 / 0.04), 0 8px 24px rgb(20 33 61 / 0.06);
    }
    .unauthorized-kicker {
      margin: 0;
      font-size: 0.75rem;
      font-weight: 600;
      letter-spacing: 0.06em;
      text-transform: uppercase;
      color: var(--danger-text, #b93a20);
    }
    .unauthorized-code {
      margin: 0;
      font-size: 4rem;
      font-weight: 800;
      letter-spacing: -0.02em;
      color: var(--text-primary);
    }
    .unauthorized-text {
      margin: 0;
      font-size: 0.9375rem;
      color: var(--text-muted);
    }
    .unauthorized-actions {
      margin-top: 0.5rem;
      display: flex;
      flex-wrap: wrap;
      gap: 0.75rem;
      justify-content: center;
    }
  `],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UnauthorizedComponent {
  goLogin(): void {
    redirectToAuthLogin();
  }
}
