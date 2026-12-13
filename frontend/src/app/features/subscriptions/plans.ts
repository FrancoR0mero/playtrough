import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { PremiumBadgeComponent } from '../../shared/components/premium-badge/premium-badge';
import { PREMIUM_THEMES } from '../../shared/components/premium-badge/premium-themes';
import { AuthService } from '../auth/services/auth';
import { CheckoutAction } from './checkout-action';
import { PLAN_NAMES, formatPlanAmount } from './subscription-display';
import { SubscriptionsApi } from './subscriptions-api';

@Component({
  selector: 'app-plans',
  imports: [RouterLink, CheckoutAction, PremiumBadgeComponent],
  templateUrl: './plans.html',
  styleUrls: ['../../shared/components/premium-badge/premium-themes.css', './plans.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlansPage {
  private readonly api = inject(SubscriptionsApi);
  protected readonly auth = inject(AuthService);
  protected readonly result = rxResource({ stream: () => this.api.plans() });
  protected readonly names = PLAN_NAMES;
  protected readonly amount = formatPlanAmount;
  protected readonly themes = PREMIUM_THEMES;
}
