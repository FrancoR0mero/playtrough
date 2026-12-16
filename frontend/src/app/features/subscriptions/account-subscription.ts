import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  afterNextRender,
  effect,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { finalize, tap } from 'rxjs';
import { CheckoutAction } from './checkout-action';
import { PaymentHistory } from './payment-history';
import {
  PLAN_NAMES,
  SUBSCRIPTION_STATUS,
  formatPlanAmount,
  monthlyPlanPrice,
} from './subscription-display';
import { AccountSubscription, SubscriptionsApi } from './subscriptions-api';

@Component({
  selector: 'app-account-subscription',
  imports: [DatePipe, RouterLink, CheckoutAction, PaymentHistory],
  templateUrl: './account-subscription.html',
  host: { '(window:focus)': 'refresh()' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AccountSubscriptionPage {
  private readonly api = inject(SubscriptionsApi);
  private readonly destroy = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly heading = viewChild<ElementRef<HTMLElement>>('heading');
  private readonly summary = viewChild<ElementRef<HTMLElement>>('summary');
  private readonly keepButton = viewChild<ElementRef<HTMLButtonElement>>('keepButton');
  private readonly cancelButton = viewChild<ElementRef<HTMLButtonElement>>('cancelButton');
  private readonly cancellationNotice = viewChild<ElementRef<HTMLElement>>('cancellationNotice');
  private refreshOrigin?: HTMLButtonElement;
  protected readonly account = signal<AccountSubscription | null>(null);
  protected readonly cancellationOutcome = signal<'pending' | 'confirmed' | null>(null);
  protected readonly result = rxResource({
    stream: () =>
      this.api.mine().pipe(
        tap({
          next: (account) => {
            this.account.set(account);
            if (
              account.cancellationStatus ||
              account.status === 'canceled' ||
              account.status === 'expired'
            )
              this.cancellationOutcome.set(null);
            this.finishRefresh();
          },
          error: () => this.finishRefresh(),
        }),
      ),
  });
  protected readonly names = PLAN_NAMES;
  protected readonly states = SUBSCRIPTION_STATUS;
  protected readonly amount = formatPlanAmount;
  protected readonly monthlyPrice = monthlyPlanPrice;
  protected readonly confirmCancellation = signal(false);
  protected readonly canceling = signal(false);
  protected readonly cancellationError = signal(false);

  constructor() {
    afterNextRender(() => this.heading()?.nativeElement.focus());
    effect((onCleanup) => {
      if (this.account()?.status !== 'pending') return;
      const timer = window.setInterval(() => {
        this.refresh();
      }, 15_000);
      onCleanup(() => window.clearInterval(timer));
    });
  }

  protected refresh(trigger?: HTMLButtonElement): void {
    if (this.result.isLoading()) return;
    if (trigger?.ownerDocument.activeElement === trigger) this.refreshOrigin = trigger;
    this.result.reload();
  }

  protected askCancellation(): void {
    this.confirmCancellation.set(true);
    this.cancellationError.set(false);
    this.focus(this.keepButton);
  }

  protected keepRenewal(): void {
    this.confirmCancellation.set(false);
    this.focus(this.cancelButton);
  }

  protected cancel(trigger: HTMLButtonElement): void {
    if (
      this.canceling() ||
      !this.confirmCancellation() ||
      !this.account()?.canCancel ||
      this.cancellationOutcome()
    )
      return;
    const focused = trigger.ownerDocument.activeElement === trigger;
    this.canceling.set(true);
    this.cancellationError.set(false);
    this.api
      .cancel()
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.canceling.set(false)),
      )
      .subscribe({
        next: ({ status }) => {
          this.cancellationOutcome.set(status);
          this.confirmCancellation.set(false);
          if (focused) this.focus(this.cancellationNotice, trigger);
          this.result.reload();
        },
        error: () => {
          this.cancellationError.set(true);
          this.result.reload();
        },
      });
  }

  private finishRefresh(): void {
    const origin = this.refreshOrigin;
    this.refreshOrigin = undefined;
    if (origin) this.focus(() => this.summary() ?? this.heading(), origin);
  }

  private focus(target: () => ElementRef<HTMLElement> | undefined, origin?: HTMLElement): void {
    afterNextRender(
      () => {
        const active = origin?.ownerDocument.activeElement;
        if (!origin || active === origin || active === origin.ownerDocument.body)
          target()?.nativeElement.focus();
      },
      { injector: this.injector },
    );
  }
}
