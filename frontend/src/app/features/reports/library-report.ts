import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { BarController, BarElement, CategoryScale, LinearScale, Tooltip } from 'chart.js';
import type { ChartData, ChartOptions } from 'chart.js';
import { BaseChartDirective, provideCharts } from 'ng2-charts';
import { LIBRARY_STATUSES, LibraryStatus } from '../library/models/library';
import { LibraryReportApi, LibraryReportFilters } from './library-report-api';
import { ReportBreadcrumb } from './report-breadcrumb';
import { ReportDownload } from './report-download';

const breakdowns = [
  { key: 'status', label: 'Estado', title: 'Juegos por estado actual' },
  { key: 'year', label: 'Lanzamiento', title: 'Juegos por año de lanzamiento' },
  { key: 'rating', label: 'Puntuación', title: 'Tus puntuaciones sobre 5' },
  { key: 'genre', label: 'Género', title: 'Juegos por género' },
] as const;

type Breakdown = (typeof breakdowns)[number];

interface Row {
  key: string;
  label: string;
  count: number;
  color?: string;
}

const colors: Record<LibraryStatus, string> = {
  playing: '#80b5ef',
  backlog: '#e9c474',
  beaten: '#6ed9b0',
  completed: '#a78bfa',
  abandoned: '#a4a6b8',
};
const chartLimit = 10;
const integer = new Intl.NumberFormat('es-AR');
const score = new Intl.NumberFormat('es-AR', { maximumFractionDigits: 1 });

@Component({
  selector: 'app-library-report',
  imports: [ReportBreadcrumb, BaseChartDirective, ReactiveFormsModule, RouterLink, ReportDownload],
  providers: [
    provideCharts({
      registerables: [BarController, BarElement, CategoryScale, LinearScale, Tooltip],
    }),
  ],
  templateUrl: './library-report.html',
  styleUrl: './library-report.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LibraryReportPage {
  private readonly api = inject(LibraryReportApi);
  private readonly query = signal<LibraryReportFilters>({});
  protected readonly appliedFilters = this.query.asReadonly();
  protected readonly report = rxResource({
    params: () => this.query(),
    stream: ({ params }) => this.api.get(params),
  });
  protected readonly breakdowns = breakdowns;
  protected readonly active = signal<Breakdown>(breakdowns[0]);
  protected readonly statuses = LIBRARY_STATUSES;
  protected readonly filterError = signal('');
  protected readonly formatCount = (count: number) => integer.format(count);
  protected readonly chartLimit = chartLimit;

  protected readonly filters = new FormGroup({
    status: new FormControl<LibraryStatus | ''>('', { nonNullable: true }),
    fromYear: new FormControl<number | null>(null, [
      Validators.pattern(/^\d{4}$/),
      Validators.min(1000),
    ]),
    toYear: new FormControl<number | null>(null, [
      Validators.pattern(/^\d{4}$/),
      Validators.min(1000),
    ]),
  });

  protected readonly rows = computed<Row[]>(() => {
    if (!this.report.hasValue()) return [];
    const data = this.report.value();
    const absence = (label: string, count: number): Row[] =>
      count > 0 ? [{ key: 'missing', label, count, color: '#a4a6b8' }] : [];
    switch (this.active().key) {
      case 'status':
        return this.statuses.map(({ value, label }) => ({
          key: value,
          label,
          color: colors[value],
          count: data.byStatus.find((item) => item.status === value)?.count ?? 0,
        }));
      case 'year':
        return [
          ...data.byReleaseYear.map(({ year, count }) => ({
            key: String(year),
            label: String(year),
            count,
          })),
          ...absence('Sin año', data.withoutReleaseYear),
        ];
      case 'rating':
        return [
          ...data.byRating.map(({ rating, count }) => ({
            key: String(rating),
            label: score.format(rating),
            count,
          })),
          ...absence('Sin puntuación', data.withoutRating),
        ];
      case 'genre':
        return [
          ...data.byGenre.map(({ genre, count }) => ({
            key: `genre:${genre}`,
            label: genre,
            count,
          })),
          ...absence('Sin género', data.withoutGenre),
        ];
    }
  });

  protected readonly chartData = computed<ChartData<'bar'>>(() => {
    const rows = this.rows().slice(0, chartLimit);
    return {
      labels: rows.map(({ label }) => (label.length > 25 ? `${label.slice(0, 24)}…` : label)),
      datasets: [
        {
          label: 'Juegos',
          data: rows.map(({ count }) => count),
          backgroundColor: rows.map(({ color }) => color ?? '#9d80ef'),
          borderRadius: 5,
          maxBarThickness: 24,
        },
      ],
    };
  });
  protected readonly chartHeight = computed(() =>
    Math.max(185, Math.min(this.rows().length, chartLimit) * 32 + 34),
  );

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
      y: { ticks: { color: '#deddef', autoSkip: false }, grid: { display: false } },
    },
  };

  protected applyFilters(): void {
    const { status, fromYear, toYear } = this.filters.getRawValue();
    if (this.filters.invalid || (fromYear !== null && toYear !== null && fromYear > toYear)) {
      this.filterError.set(
        'Ingresá años de cuatro cifras. El año final debe ser igual o posterior al inicial.',
      );
      return;
    }
    this.filterError.set('');
    this.query.set({
      status: status || undefined,
      fromYear: fromYear ?? undefined,
      toYear: toYear ?? undefined,
    });
  }

  protected clearFilters(): void {
    this.filters.reset();
    this.applyFilters();
  }
}
