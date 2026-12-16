import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { environment } from '../../../environments/environment';

export interface ModerationPage<T> {
  items: T[];
  page: number;
  pageSize: number;
  hasMore: boolean;
}

export interface ModerationThreshold {
  category: string;
  reviewAt: number | null;
  hideAt: number | null;
}

export interface ModerationAnalysisJob {
  id: string;
  contentType: string;
  contentId: string;
  status: string;
  attempts: number;
  totalAttempts: number;
  requestedModel: string;
  model: string | null;
  policyVersion: number;
  recommendation: string | null;
  lastFailure: string | null;
  createdAt: string;
  nextAttemptAt: string;
  leaseUntil: string | null;
  finishedAt: string | null;
  requeueCount: number;
  lastRequeuedById: number | null;
  lastRequeuedAt: string | null;
}

export interface ModerationPolicyParameters {
  analysisEnabled: boolean;
  flaggedForReview: boolean;
  automaticHideEnabled: boolean;
  thresholds: ModerationThreshold[];
}

export interface ModerationPolicySettings {
  deploymentEnabled: boolean;
  current: ModerationPolicyParameters & {
    id: number;
    previousVersionId: number | null;
    createdById: number | null;
    createdAt: string | null;
  };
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
  hasPendingAppeal?: boolean;
}

export interface ModerationAppeal {
  status: 'pending' | 'accepted' | 'rejected';
  reason: string;
  createdAt: string;
  resolvedAt: string | null;
}

export interface AccountModerationItem {
  decisionId: string;
  contentType: string;
  source: string;
  createdAt: string;
  reason: string;
  canAppeal: boolean;
  restored: boolean;
  appeal: ModerationAppeal | null;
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
  appeal?: ModerationAppeal | null;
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
  private readonly policy = `${environment.apiUrl}/admin/moderation/policy`;
  private readonly analyses = `${environment.apiUrl}/admin/moderation/analyses`;

  listAnalyses(page: number, status: string) {
    return this.http.get<ModerationPage<ModerationAnalysisJob>>(this.analyses, {
      params: this.params({ page, status }),
    });
  }

  requeueAnalysis(id: string) {
    return this.http.post<void>(`${this.analyses}/${encodeURIComponent(id)}/requeue`, null);
  }

  policySettings() {
    return this.http.get<ModerationPolicySettings>(this.policy);
  }

  publishPolicy(expectedVersionId: number, parameters: ModerationPolicyParameters) {
    return this.http.put<ModerationPolicySettings>(this.policy, {
      expectedVersionId,
      ...parameters,
    });
  }
  private readonly cases = `${environment.apiUrl}/moderation/cases`;
  private readonly account = `${environment.apiUrl}/users/me/moderation`;

  mine(page: number) {
    return this.http.get<ModerationPage<AccountModerationItem>>(this.account, { params: { page } });
  }

  appeal(decisionId: string, reason: string) {
    return this.http.post<ModerationAppeal>(
      `${this.account}/${encodeURIComponent(decisionId)}/appeal`,
      { reason },
    );
  }

  reviewAppeal(id: string, concurrencyToken: string, accept: boolean, reason: string) {
    return this.http.post<void>(`${this.cases}/${encodeURIComponent(id)}/appeal/review`, {
      concurrencyToken,
      accept,
      reason,
    });
  }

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
