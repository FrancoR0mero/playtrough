import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { tap } from 'rxjs';
import { PaymentHistoryItem, PaymentStatus, SubscriptionsApi } from './subscriptions-api';

interface HistoryRequest {
  status: PaymentStatus | '';
  cursor: string | null;
}

const amount = new Intl.NumberFormat('es-AR', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

@Component({
  selector: 'app-payment-history',
  imports: [DatePipe],
  templateUrl: './payment-history.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PaymentHistory {
  private readonly api = inject(SubscriptionsApi);
  private readonly request = signal<HistoryRequest | undefined>(undefined);
  protected readonly items = signal<PaymentHistoryItem[]>([]);
  protected readonly nextCursor = signal<string | null>(null);
  protected readonly formatAmount = (price: number) => amount.format(price);
  protected readonly states: Record<PaymentStatus, string> = {
    approved: 'Aprobado',
    rejected: 'Rechazado',
    refunded: 'Reembolsado',
    charged_back: 'Contracargo',
  };
  protected readonly stateOptions = Object.keys(this.states) as PaymentStatus[];
  protected readonly history = rxResource({
    params: () => this.request(),
    stream: ({ params }) =>
      this.api.payments(params.status, params.cursor).pipe(
        tap((page) => {
          this.items.update((items) => (params.cursor ? [...items, ...page.items] : page.items));
          this.nextCursor.set(page.nextCursor);
        }),
      ),
  });

  protected open(open: boolean): void {
    if (open && this.request() === undefined) this.filter('');
  }

  protected filter(status: string): void {
    this.items.set([]);
    this.nextCursor.set(null);
    this.request.set({ status: status as PaymentStatus | '', cursor: null });
  }

  protected loadMore(): void {
    const cursor = this.nextCursor();
    const request = this.request();
    if (cursor && request && !this.history.isLoading()) this.request.set({ ...request, cursor });
  }
}
