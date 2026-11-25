import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { environment } from '../../../environments/environment';

export interface ModerationPage<T> {
  items: T[];
  page: number;
  pageSize: number;
  hasMore: boolean;
}

export interface ModerationCase {
  id: string;
  contentType: string;
  contentId: string;
  contentVersion: string;
  status: string;
  priority: string;
  source: string;
  createdAt: string;
  assignedModeratorId: number | null;
  concurrencyToken: string;
  reportCount: number;
}

export interface ModerationCaseDetail {
  case: ModerationCase;
  contentOwnerId: number;
  reports: ModerationPage<{ id: string; reason: string; reporterId: number; createdAt: string }>;
  evidence: {
    text: string | null;
    rating: number | null;
    username: string | null;
    avatarReference: string | null;
  } | null;
  evidenceExpired: boolean;
  canRestore: boolean;
  hasAutomaticHide?: boolean;
  analysis?: {
    status: string;
    policyVersion: number;
    model: string;
    recommendation: string | null;
    flagged: boolean | null;
    signals: { category: string; flagged: boolean; score: number }[];
  } | null;
}

export interface ModerationAuditItem {
  id: string;
  caseId: string;
  canOpenCase: boolean;
  actorId: number | null;
  actorUsername: string | null;
  action: string;
  reason: string;
  contentType: string;
  contentId: string;
  contentVersion: string;
  source: string;
  previousStatus: string;
  resultingStatus: string;
  previousVisibility: string;
  resultingVisibility: string;
  createdAt: string;
}

export type Decision = 'hide' | 'warn' | 'dismiss' | 'restore';

@Injectable({ providedIn: 'root' })
export class ModerationApi {
  private readonly http = inject(HttpClient);
  private readonly cases = `${environment.apiUrl}/moderation/cases`;

  list(query: Record<string, string | number>) {
    return this.http.get<ModerationPage<ModerationCase>>(this.cases, {
      params: this.params(query),
    });
  }

  detail(id: string, page: number) {
    return this.http.get<ModerationCaseDetail>(`${this.cases}/${encodeURIComponent(id)}`, {
      params: this.params({ page }),
    });
  }

  claim(id: string, concurrencyToken: string) {
    return this.http.post(`${this.cases}/${encodeURIComponent(id)}/claim`, { concurrencyToken });
  }

  resolve(id: string, concurrencyToken: string, action: Decision, reason: string) {
    return this.http.post(`${this.cases}/${encodeURIComponent(id)}/resolve`, {
      action,
      reason,
      concurrencyToken,
    });
  }

  audit(query: Record<string, string | number>) {
    return this.http.get<ModerationPage<ModerationAuditItem>>(
      `${environment.apiUrl}/admin/moderation/decisions`,
      { params: this.params(query) },
    );
  }

  private params(query: Record<string, string | number>) {
    return new HttpParams({
      fromObject: Object.fromEntries(Object.entries(query).filter(([, value]) => value !== '')),
    });
  }
}
