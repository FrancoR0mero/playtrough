import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { environment } from '../../../environments/environment';
import { ModerationPage } from './moderation-api';

export interface AccountSanction {
  id: string;
  kind: 'warning' | 'suspension';
  reason: string;
  startsAt: string;
  endsAt: string | null;
  reviewedAt: string | null;
  status: string;
}
export interface ManagedSanction {
  sanction: AccountSanction;
  userId: number;
  username: string | null;
  actorId: number;
  reviewedById: number | null;
  reviewReason: string | null;
}

export const SANCTION_TYPES = { warning: 'Advertencia', suspension: 'Suspensión' };
export const SANCTION_STATES: Record<string, string> = {
  issued: 'Emitida',
  active: 'Vigente',
  expired: 'Vencida',
  reviewed: 'Revisada',
};

@Injectable({ providedIn: 'root' })
export class SanctionsApi {
  private readonly http = inject(HttpClient);
  private readonly adminUrl = `${environment.apiUrl}/admin/moderation/sanctions`;

  mine(page: number) {
    return this.http.get<{
      suspension: { reason: string; endsAt: string } | null;
      history: ModerationPage<AccountSanction>;
    }>(`${environment.apiUrl}/users/me/sanctions`, { params: { page } });
  }

  list(page: number, username: string) {
    return this.http.get<ModerationPage<ManagedSanction>>(this.adminUrl, {
      params: { page, username },
    });
  }

  issue(username: string, kind: string, reason: string, hours: number | null) {
    return this.http.post(this.adminUrl, { username, kind, reason, hours });
  }

  review(id: string, reason: string) {
    return this.http.post(`${this.adminUrl}/${encodeURIComponent(id)}/review`, { reason });
  }
}
