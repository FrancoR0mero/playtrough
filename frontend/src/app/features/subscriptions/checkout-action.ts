import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  inject,
  input,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { SubscriptionsApi } from './subscriptions-api';

@Component({
  selector: 'app-checkout-action',
  imports: [RouterLink],
  templateUrl: './checkout-action.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CheckoutAction {
  private readonly api = inject(SubscriptionsApi);
  private readonly destroy = inject(DestroyRef);
  private intent?: { version: number; key: string };
  readonly planVersion = input.required<number>();
  readonly label = input('Contratar en modo de prueba');
  readonly resume = input(false);
  protected readonly busy = signal(false);
  protected readonly pending = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly checkoutUrl = signal<string | null>(null);

  protected start() {
    if (this.busy()) return;
    const version = this.planVersion();
    if (this.intent?.version !== version) this.intent = { version, key: crypto.randomUUID() };
    this.busy.set(true);
    this.error.set(null);
    this.pending.set(false);
    this.api
      .startCheckout(version, this.intent.key)
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: (result) => {
          this.checkoutUrl.set(result.checkoutUrl);
          this.pending.set(result.status === 'pending');
        },
        error: (failure: unknown) => {
          if (failure instanceof HttpErrorResponse && failure.status === 422)
            this.intent = undefined;
          const title = failure instanceof HttpErrorResponse ? failure.error?.title : null;
          this.error.set(
            typeof title === 'string' ? title : 'No pudimos abrir el checkout. Intentá de nuevo.',
          );
        },
      });
  }
}
