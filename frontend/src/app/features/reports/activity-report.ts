import { HttpClient, HttpParams, HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { BarController, BarElement, CategoryScale, Legend, LinearScale, Tooltip } from 'chart.js';
import type { ChartData, ChartOptions } from 'chart.js';
import { BaseChartDirective, provideCharts } from 'ng2-charts';
import { environment } from '../../../environments/environment';

interface ActivityMonth {
  month: string;
  libraryChanges: number;
  reviewsPublished: number;
}

interface ActivityReport {
  from: string;
  to: string;
  activeDays: number;
  endingStreak: number;
  longestStreak: number;
  months: ActivityMonth[];
}

const months = new Intl.DateTimeFormat('es-AR', {
  month: 'short',
  year: 'numeric',
  timeZone: 'UTC',
});
const dates = new Intl.DateTimeFormat('es-AR', { dateStyle: 'medium', timeZone: 'UTC' });

@Component({
  selector: 'app-activity-report',
  imports: [BaseChartDirective, ReactiveFormsModule, RouterLink],
  providers: [
    provideCharts({
      registerables: [BarController, BarElement, CategoryScale, Legend, LinearScale, Tooltip],
    }),
  ],
  templateUrl: './activity-report.html',
  styleUrl: './library-report.css',
  styles: `
    .activity-filters {
      grid-template-columns: repeat(2, minmax(0, 1fr));
    }
    .filters.activity-filters label:first-child {
      grid-column: auto;
    }
    .activity-filters .filter-actions {
      grid-column: 1 / -1;
    }
    .period {
      color: var(--muted);
      font-size: 0.875rem;
      margin-top: 0.4rem;
    }
    .activity-chart {
      height: 17rem;
    }
    .streaks {
      display: grid;
      grid-template-columns: repeat(3, minmax(0, 1fr));
      gap: 0.75rem;
      width: 100%;
    }
    .streaks dt {
      color: var(--muted);
      font-size: 0.875rem;
    }
    .streaks dd {
      font-size: 1.4rem;
      font-weight: 650;
      font-variant-numeric: tabular-nums;
    }
    .data-table td,
    .data-table thead th:not(:first-child) {
      text-align: right;
      font-variant-numeric: tabular-nums;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ActivityReportPage {
  private readonly http = inject(HttpClient);
  private readonly query = signal({ from: '', to: '' });
  protected readonly filters = new FormGroup({
    from: new FormControl('', { nonNullable: true }),
    to: new FormControl('', { nonNullable: true }),
  });
  protected readonly rangeError = signal(false);
  protected readonly report = rxResource({
    params: () => this.query(),
    stream: ({ params: { from, to } }) => {
      let params = new HttpParams();
      if (from) params = params.set('from', from);
      if (to) params = params.set('to', to);
      return this.http.get<ActivityReport>(`${environment.apiUrl}/reports/me/activity`, { params });
    },
  });
  protected readonly requestError = computed(() => {
    const error = this.report.error();
    return error instanceof HttpErrorResponse && error.status === 400
      ? 'Elegí un período de hasta 366 días, desde 1970 hasta hoy.'
      : 'No pudimos cargar tu actividad.';
  });
  protected readonly dayLabel = (day: string) => dates.format(new Date(`${day}T00:00:00Z`));
  protected readonly monthLabel = (day: string) => months.format(new Date(`${day}T00:00:00Z`));
  protected readonly chartData = computed<ChartData<'bar'>>(() => {
    const rows = this.report.hasValue() ? this.report.value().months : [];
    return {
      labels: rows.map((row) => this.monthLabel(row.month)),
      datasets: [
        {
          label: 'Cambios de biblioteca',
          data: rows.map((row) => row.libraryChanges),
          backgroundColor: '#a78bfa',
          borderRadius: 4,
        },
        {
          label: 'Reseñas publicadas',
          data: rows.map((row) => row.reviewsPublished),
          backgroundColor: '#6ed9b0',
          borderRadius: 4,
        },
      ],
    };
  });
  protected readonly chartOptions: ChartOptions<'bar'> = {
    responsive: true,
    maintainAspectRatio: false,
    animation: false,
    scales: {
      x: { ticks: { color: '#deddef' }, grid: { display: false } },
      y: {
        beginAtZero: true,
        ticks: { color: '#bcbdd0', precision: 0 },
        grid: { color: '#ffffff14' },
      },
    },
    plugins: { legend: { labels: { color: '#deddef', boxWidth: 12 } } },
  };

  protected apply(): void {
    const range = this.filters.getRawValue();
    this.rangeError.set(Boolean(range.from && range.to && range.from > range.to));
    if (!this.rangeError()) this.query.set(range);
  }

  protected clear(): void {
    this.filters.reset();
    this.apply();
  }
}
