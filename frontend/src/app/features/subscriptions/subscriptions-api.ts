import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { environment } from '../../../environments/environment';

export type PlanCode = 'free' | 'premium';
export type SubscriptionStatus = 'none' | 'pending' | 'active' | 'pastDue' | 'canceled' | 'expired';

export interface SubscriptionPlan {
  code: PlanCode;
  version: number;
  price: number | null;
  currency: string;
  interval: 'month' | null;
  benefits: PlanBenefit[];
  canStartCheckout?: boolean;
}

export interface PlanBenefit {
  key: string;
  value: number;
  isAvailable: boolean;
}

export interface AccountSubscription {
  status: SubscriptionStatus;
  effectivePlan: PlanCode;
  plan: SubscriptionPlan | null;
  nextRenewalAt: string | null;
  accessEndsAt: string | null;
  canResumeCheckout?: boolean;
  canCancel?: boolean;
  cancellationStatus?: 'pending' | 'confirmed' | 'rejected' | null;
  benefits?: PlanBenefit[];
}

export type PaymentStatus = 'approved' | 'rejected' | 'refunded' | 'charged_back';

export interface PaymentHistoryItem {
  periodStart: string;
  status: PaymentStatus;
  amount: number;
  currency: string;
  provider: string;
  reference: string;
}

export interface PaymentHistoryPage {
  items: PaymentHistoryItem[];
  nextCursor: string | null;
}

export interface SubscriptionCheckout {
  status: 'pending' | 'ready';
  checkoutUrl: string | null;
}

@Injectable({ providedIn: 'root' })
export class SubscriptionsApi {
  private readonly http = inject(HttpClient);

  startCheckout(planVersion: number, idempotencyKey: string) {
    return this.http.post<SubscriptionCheckout>(`${environment.apiUrl}/subscriptions`, {
      planVersion,
      idempotencyKey,
    });
  }

  plans() {
    return this.http.get<SubscriptionPlan[]>(`${environment.apiUrl}/plans`);
  }

  mine() {
    return this.http.get<AccountSubscription>(`${environment.apiUrl}/subscriptions/me`);
  }

  payments(status: PaymentStatus | '', cursor: string | null) {
    let params = new HttpParams();
    if (status) params = params.set('status', status);
    if (cursor) params = params.set('cursor', cursor);
    return this.http.get<PaymentHistoryPage>(`${environment.apiUrl}/payments/me`, { params });
  }

  cancel() {
    return this.http.post<{ status: 'pending' | 'confirmed' }>(
      `${environment.apiUrl}/subscriptions/me/cancel`,
      null,
    );
  }
}
