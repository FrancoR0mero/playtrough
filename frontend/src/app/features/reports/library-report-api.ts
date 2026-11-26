import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { environment } from '../../../environments/environment';
import type { LibraryStatus } from '../library/models/library';

export interface LibraryReportFilters {
  status?: LibraryStatus;
  fromYear?: number;
  toYear?: number;
}

export interface LibraryReport {
  totalGames: number;
  byStatus: { status: LibraryStatus; count: number }[];
  byReleaseYear: { year: number; count: number }[];
  byRating: { rating: number; count: number }[];
  byGenre: { genre: string; count: number }[];
  withoutReleaseYear: number;
  withoutRating: number;
  withoutGenre: number;
}

@Injectable({ providedIn: 'root' })
export class LibraryReportApi {
  private readonly http = inject(HttpClient);

  get(filters: LibraryReportFilters) {
    let params = new HttpParams();
    if (filters.status) params = params.set('status', filters.status);
    if (filters.fromYear !== undefined) params = params.set('fromYear', filters.fromYear);
    if (filters.toYear !== undefined) params = params.set('toYear', filters.toYear);
    return this.http.get<LibraryReport>(`${environment.apiUrl}/reports/me/library`, { params });
  }
}
