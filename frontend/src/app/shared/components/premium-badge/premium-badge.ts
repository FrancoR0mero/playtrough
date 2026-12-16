import { ChangeDetectionStrategy, Component } from '@angular/core';

@Component({
  selector: 'app-premium-badge',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { role: 'img', 'aria-label': 'Suscripción Premium', title: 'Suscripción Premium' },
  template: '<span aria-hidden="true">✓</span> Premium',
  styles: `
    :host {
      display: inline-flex;
      flex: none;
      align-items: center;
      gap: 0.3rem;
      padding: 0.15rem 0.5rem;
      border: 1px solid #e9c47466;
      border-radius: 999px;
      background: #2c2519;
      color: #f3d796;
      font-size: 0.75rem;
      font-weight: 650;
      line-height: 1.3;
      vertical-align: middle;
    }
    span { font-size: 0.9rem; }
  `,
})
export class PremiumBadgeComponent {}
