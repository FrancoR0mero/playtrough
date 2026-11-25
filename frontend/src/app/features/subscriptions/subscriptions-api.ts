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
}

export interface AccountSubscription {
  status: SubscriptionStatus;
  effectivePlan: PlanCode;
  plan: SubscriptionPlan | null;
  nextRenewalAt: string | null;
  accessEndsAt: string | null;
}

@Injectable({ providedIn: 'root' })
export class SubscriptionsApi {
  private readonly http = inject(HttpClient);

  plans() {
    return this.http.get<SubscriptionPlan[]>(`${environment.apiUrl}/plans`);
  }

  mine() {
    return this.http.get<AccountSubscription>(`${environment.apiUrl}/subscriptions/me`);
  }
}
