import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  afterNextRender,
  inject,
  input,
  signal,
  viewChild,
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
  private readonly injector = inject(Injector);
  private readonly redirectLink = viewChild<ElementRef<HTMLAnchorElement>>('redirectLink');
  private intent?: { version: number; key: string };
  readonly planVersion = input.required<number>();
  readonly monthlyPrice = input<string | null>(null);
  readonly label = input('Contratar en modo de prueba');
  readonly resume = input(false);
  protected readonly busy = signal(false);
  protected readonly pending = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly checkoutUrl = signal<string | null>(null);

  protected start(trigger: HTMLButtonElement): void {
    if (this.busy()) return;
    const focused = trigger.ownerDocument.activeElement === trigger;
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
          this.pending.set(result.status === 'pending');
          if (result.status === 'ready' && result.checkoutUrl) {
            const url = this.validCheckoutUrl(result.checkoutUrl);
            if (!url) {
              this.error.set('Mercado Pago devolvió un enlace de checkout inválido.');
              return;
            }
            this.checkoutUrl.set(url);
            if (focused)
              afterNextRender(
                () => {
                  const { activeElement, body } = trigger.ownerDocument;
                  if (activeElement === trigger || activeElement === body)
                    this.redirectLink()?.nativeElement.focus();
                },
                { injector: this.injector },
              );
            this.redirectToCheckout(url);
          }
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

  private validCheckoutUrl(value: string): string | null {
    if (!URL.canParse(value)) return null;
    const url = new URL(value);
    const hosts = [
      'www.mercadopago.com.ar',
      'sandbox.mercadopago.com.ar',
      'sandbox.mercadopago.com',
    ];
    return url.protocol === 'https:' &&
      !url.port &&
      !url.username &&
      !url.password &&
      !url.hash &&
      hosts.includes(url.hostname) &&
      url.pathname === '/subscriptions/checkout' &&
      url.searchParams.getAll('preapproval_id').length === 1 &&
      !!url.searchParams.get('preapproval_id')
      ? url.href
      : null;
  }

  protected redirectToCheckout(url: string): void {
    window.location.assign(url);
  }
}
