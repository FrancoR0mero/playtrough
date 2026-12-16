import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { PREMIUM_THEMES } from '../../shared/components/premium-badge/premium-themes';
import { AuthService } from '../auth/services/auth';
import { CheckoutAction } from './checkout-action';
import { PLAN_NAMES, formatPlanAmount, monthlyPlanPrice } from './subscription-display';
import { SubscriptionPlan, SubscriptionsApi } from './subscriptions-api';

@Component({
  selector: 'app-plans',
  imports: [RouterLink, CheckoutAction],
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
  protected readonly monthlyPrice = monthlyPlanPrice;
  protected readonly themes = PREMIUM_THEMES;
  protected readonly plans = computed(() => (this.result.hasValue() ? this.result.value() : []));
  protected readonly premium = computed(() => this.plans().find((plan) => plan.code === 'premium'));
  protected readonly comparison = computed(() => {
    const rows = [
      {
        label: 'Recomendaciones por día',
        value: (plan: SubscriptionPlan) => {
          if (this.includes(plan, 'recommendationsUnlimited')) return 'Sin límite diario';
          const limit = plan.benefits.find(
            (benefit) => benefit.key === 'recommendationsPerDay' && benefit.isAvailable,
          );
          return limit ? String(limit.value) : null;
        },
      },
      {
        label: 'Comparar períodos de actividad',
        value: (plan: SubscriptionPlan) =>
          this.includes(plan, 'activityComparison') ? 'Incluido' : null,
      },
      {
        label: 'Temas para el perfil',
        value: (plan: SubscriptionPlan) =>
          this.includes(plan, 'premiumAppearance') ? 'Incluido' : null,
      },
    ];
    return rows
      .map(({ label, value }) => ({ label, values: this.plans().map(value) }))
      .filter((row) => row.values.some((value) => value !== null));
  });

  protected includes(plan: SubscriptionPlan, key: string): boolean {
    return plan.benefits.some((benefit) => benefit.key === key && benefit.isAvailable);
  }
}
