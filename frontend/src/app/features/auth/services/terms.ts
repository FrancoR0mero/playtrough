import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { environment } from '../../../../environments/environment';

interface TermsSection {
  title: string;
  paragraphs: string[];
}

export interface TermsDocument {
  version: string | null;
  registrationVersion?: string;
  effectiveOn: string | null;
  responsible: string | null;
  contact: string | null;
  terms: TermsSection[];
  privacy: TermsSection[];
}

@Injectable({ providedIn: 'root' })
export class TermsService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/terms`;

  read() {
    return this.http.get<TermsDocument>(this.url);
  }

  accept(version: string) {
    return this.http.post<void>(`${this.url}/accept`, { version });
  }
}
