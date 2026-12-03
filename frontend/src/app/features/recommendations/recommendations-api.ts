import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { environment } from '../../../environments/environment';

export interface RecommendedGame {
  gameId: number;
  name: string;
  coverUrl: string | null;
  reason: string;
  isHelpful: boolean | null;
}

export interface RecommendationGeneration {
  id: number;
  createdAt: string;
  expiresAt: string;
  limitedContext: boolean;
  isStale: boolean;
  items: RecommendedGame[];
}

export interface RecommendationState {
  available: boolean;
  generation: RecommendationGeneration | null;
}

export interface RecommendationQuota {
  plan: string;
  limit: number | null;
  used: number;
  remaining: number | null;
  resetsAt: string;
  available: boolean;
  inProgress: boolean;
  canGenerate: boolean;
}

export interface RecommendationOperation {
  operationId: string;
  refresh: boolean;
}

export interface RecommendationResponse {
  source: 'cache' | 'generated';
  generation: RecommendationGeneration;
}

@Injectable({ providedIn: 'root' })
export class RecommendationsApi {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/recommendations/me`;

  current() {
    return this.http.get<RecommendationState>(this.url);
  }

  quota() {
    return this.http.get<RecommendationQuota>(`${this.url}/quota`);
  }

  generate(operation: RecommendationOperation) {
    return this.http.post<RecommendationResponse>(`${this.url}/generations`, operation);
  }

  setFeedback(generationId: number, gameId: number, isHelpful: boolean | null) {
    return this.http.put<void>(`${this.url}/generations/${generationId}/items/${gameId}/feedback`, {
      isHelpful,
    });
  }
}
