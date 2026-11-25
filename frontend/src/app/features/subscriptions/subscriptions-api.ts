import { HttpClient } from '@angular/common/http';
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
  benefits: { key: string; value: number; isAvailable: boolean }[];
  canStartCheckout?: boolean;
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

  cancel() {
    return this.http.post<{ status: 'pending' | 'confirmed' }>(
      `${environment.apiUrl}/subscriptions/me/cancel`,
      null,
    );
  }
}
