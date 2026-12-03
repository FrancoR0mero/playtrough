import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, effect, inject, signal } from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { CheckoutAction } from './checkout-action';
import { PaymentHistory } from './payment-history';
import { PLAN_NAMES, SUBSCRIPTION_STATUS, formatPlanAmount } from './subscription-display';
import { SubscriptionsApi } from './subscriptions-api';

@Component({
  selector: 'app-account-subscription',
  imports: [DatePipe, RouterLink, CheckoutAction, PaymentHistory],
  templateUrl: './account-subscription.html',
  host: { '(window:focus)': 'result.reload()' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AccountSubscriptionPage {
  private readonly api = inject(SubscriptionsApi);
  private readonly destroy = inject(DestroyRef);
  protected readonly result = rxResource({ stream: () => this.api.mine() });
  protected readonly names = PLAN_NAMES;
  protected readonly states = SUBSCRIPTION_STATUS;
  protected readonly amount = formatPlanAmount;
  protected readonly confirmCancellation = signal(false);
  protected readonly canceling = signal(false);
  protected readonly cancellationError = signal(false);

  constructor() {
    effect((onCleanup) => {
      if (!this.result.hasValue() || this.result.value().status !== 'pending') return;
      const timer = window.setInterval(() => {
        if (!this.result.isLoading()) this.result.reload();
      }, 15_000);
      onCleanup(() => window.clearInterval(timer));
    });
  }

  protected cancel(): void {
    if (this.canceling()) return;
    this.canceling.set(true);
    this.cancellationError.set(false);
    this.api
      .cancel()
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.canceling.set(false)),
      )
      .subscribe({
        next: () => {
          this.confirmCancellation.set(false);
          this.result.reload();
        },
        error: () => {
          this.cancellationError.set(true);
          this.result.reload();
        },
      });
  }
}
