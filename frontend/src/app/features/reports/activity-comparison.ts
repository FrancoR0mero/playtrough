import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  signal,
} from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { BarController, BarElement, CategoryScale, Legend, LinearScale, Tooltip } from 'chart.js';
import type { ChartData, ChartOptions } from 'chart.js';
import { hatchedBar } from './report-chart-fill';
import { BaseChartDirective, provideCharts } from 'ng2-charts';
import { environment } from '../../../environments/environment';
import { reportDateLabel } from './period-report';

interface ComparisonPeriod {
  from: string;
  to: string;
  activeDays: number;
  libraryChanges: number;
  reviewsPublished: number;
  endingStreak: number;
  longestStreak: number;
}

interface ActivityComparisonReport {
  current: ComparisonPeriod;
  previous: ComparisonPeriod;
  accessEndsAt: string;
  checkedAt: string;
}

const metrics = [
  { key: 'activeDays', label: 'Días activos' },
  { key: 'libraryChanges', label: 'Cambios de biblioteca' },
  { key: 'reviewsPublished', label: 'Reseñas publicadas' },
  { key: 'endingStreak', label: 'Racha al cierre (días)' },
  { key: 'longestStreak', label: 'Racha más larga (días)' },
] as const;
const variation = new Intl.NumberFormat('es-AR', { signDisplay: 'exceptZero' });

import { ReportTableScroll } from './report-table-scroll';

@Component({
  selector: 'app-activity-comparison',
  imports: [ReportTableScroll, BaseChartDirective, RouterLink],
  providers: [
    provideCharts({
      registerables: [BarController, BarElement, CategoryScale, Legend, LinearScale, Tooltip],
    }),
  ],
  templateUrl: './activity-comparison.html',
  styleUrls: ['./library-report.css', './period-report.css'],
  styles: `
    .comparison-actions {
      display: flex;
      flex-wrap: wrap;
      gap: 0.55rem;
      margin-block-start: 0.8rem;
    }
    .comparison-chart {
      height: 13.5rem;
    }
    .comparison-periods {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(min(100%, 12rem), 1fr));
      gap: 0.6rem 1rem;
      margin-block: 0.75rem;
    }
    .comparison-periods dt {
      color: var(--muted);
      font-size: 0.875rem;
    }
    .comparison-periods dd {
      font-weight: 600;
    }
    .comparison-table :is(td, th) {
      overflow-wrap: normal;
    }
    .comparison-table tbody td {
      white-space: nowrap;
    }
    @media (max-width: 460px) {
      .comparison-table :is(th, td) {
        font-size: 0.75rem;
      }
    }
  `,
  host: { '(window:focus)': 'revalidate()', '(window:pageshow)': 'revalidate()' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ActivityComparison {
  readonly from = input.required<string>();
  readonly to = input.required<string>();
  private readonly http = inject(HttpClient);
  protected readonly requested = signal(false);
  protected readonly result = rxResource({
    params: () => (this.requested() ? { from: this.from(), to: this.to() } : undefined),
    stream: ({ params }) =>
      this.http.get<ActivityComparisonReport>(
        `${environment.apiUrl}/reports/me/activity/comparison`,
        {
          params: new HttpParams({ fromObject: params }),
        },
      ),
  });
  protected readonly statusCode = computed(() => {
    const error = this.result.error();
    return error instanceof HttpErrorResponse ? error.status : undefined;
  });
  protected readonly measures = metrics;
  protected readonly dateLabel = reportDateLabel;
  protected readonly difference = (current: number, previous: number) =>
    variation.format(current - previous);
  protected readonly chartData = computed<ChartData<'bar'>>(() => {
    if (!this.result.hasValue()) return { labels: [], datasets: [] };
    const { current, previous } = this.result.value();
    const counts = metrics.slice(0, 3);
    return {
      labels: counts.map((metric) => metric.label),
      datasets: [
        {
          label: 'Seleccionado',
          data: counts.map(({ key }) => current[key]),
          backgroundColor: '#a78bfa',
          borderRadius: 4,
        },
        {
          label: 'Anterior',
          data: counts.map(({ key }) => previous[key]),
          backgroundColor: hatchedBar('#83abb8'),
          borderRadius: 4,
        },
      ],
    };
  });
  protected readonly chartOptions: ChartOptions<'bar'> = {
    indexAxis: 'y',
    responsive: true,
    maintainAspectRatio: false,
    animation: false,
    scales: {
      x: {
        beginAtZero: true,
        ticks: { color: '#bcbdd0', precision: 0 },
        grid: { color: '#ffffff14' },
      },
      y: { ticks: { color: '#deddef' }, grid: { display: false } },
    },
    plugins: { legend: { labels: { color: '#deddef', boxWidth: 12 } } },
  };

  constructor() {
    effect((onCleanup) => {
      if (this.result.isLoading() || !this.result.hasValue()) return;
      const { accessEndsAt, checkedAt } = this.result.value();
      const remaining = Date.parse(accessEndsAt) - Date.parse(checkedAt);
      const timer = setTimeout(
        () => this.revalidate(),
        Math.min(Math.max(0, remaining), 2_147_483_647),
      );
      onCleanup(() => clearTimeout(timer));
    });
  }

  protected revalidate(): void {
    if (this.requested()) this.result.reload();
  }
}
