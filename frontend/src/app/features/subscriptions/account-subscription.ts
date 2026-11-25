import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { CheckoutAction } from './checkout-action';
import { PLAN_NAMES, SUBSCRIPTION_STATUS, formatPlanAmount } from './subscription-display';
import { SubscriptionsApi } from './subscriptions-api';

@Component({
  selector: 'app-account-subscription',
  imports: [DatePipe, RouterLink, CheckoutAction],
  templateUrl: './account-subscription.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AccountSubscriptionPage {
  private readonly api = inject(SubscriptionsApi);
  protected readonly result = rxResource({ stream: () => this.api.mine() });
  protected readonly names = PLAN_NAMES;
  protected readonly states = SUBSCRIPTION_STATUS;
  protected readonly amount = formatPlanAmount;
}
