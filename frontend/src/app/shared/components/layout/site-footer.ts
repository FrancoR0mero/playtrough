import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { GameBrainAttributionComponent } from './gamebrain-attribution';

@Component({
  selector: 'app-site-footer',
  imports: [RouterLink, GameBrainAttributionComponent],
  template: `
    <footer class="site-footer">
      <div class="footer-brand">
        <a routerLink="/">Playtrough<span aria-hidden="true">.</span></a>
        <p>Cada juego, una historia. Cada partida, tu recorrido.</p>
      </div>
      <nav aria-label="Información y ayuda">
        <a routerLink="/preguntas-frecuentes">Preguntas frecuentes</a>
        <a routerLink="/terminos-y-condiciones">Términos y Condiciones</a>
        <a routerLink="/politica-de-privacidad">Política de Privacidad</a>
      </nav>
      <app-gamebrain-attribution />
    </footer>
  `,
  styles: `
    .site-footer {
      display: grid;
      grid-template-columns: minmax(14rem, 1fr) auto;
      align-items: start;
      gap: 0.8rem 1.5rem;
      padding: 1.15rem var(--shell-gutter);
      border-top: 1px solid var(--line);
      color: var(--muted);
      font-size: 0.8125rem;
    }
    .footer-brand > a {
      display: inline-flex;
      min-height: 44px;
      align-items: center;
      color: var(--text);
      font-size: 0.95rem;
      font-weight: 650;
    }
    .footer-brand span {
      color: var(--focus-ring);
    }
    nav {
      display: flex;
      flex-wrap: wrap;
      gap: 0 1rem;
    }
    nav a {
      display: inline-flex;
      min-height: 44px;
      align-items: center;
      text-decoration: underline;
      text-underline-offset: 0.2em;
    }
    nav a:hover {
      color: var(--text);
    }
    app-gamebrain-attribution {
      grid-column: 1 / -1;
      padding-top: 0.75rem;
      border-top: 1px solid var(--line);
    }
    @media (max-width: 767px) {
      .site-footer {
        grid-template-columns: minmax(0, 1fr);
        gap: 0.5rem;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SiteFooterComponent {}
