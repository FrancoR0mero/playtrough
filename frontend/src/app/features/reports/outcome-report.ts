import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { BarController, BarElement, CategoryScale, Legend, LinearScale, Tooltip } from 'chart.js';
import type { ChartData, ChartOptions } from 'chart.js';
import { hatchedBar } from './report-chart-fill';
import { BaseChartDirective, provideCharts } from 'ng2-charts';
import { createPeriodReport, reportDateLabel, reportRangeLabel } from './period-report';
import { ReportBreadcrumb } from './report-breadcrumb';
import { ReportLoadState } from './report-load-state';
import { ReportPeriodFilter } from './report-period-filter';
import { ReportDownload } from './report-download';

interface ReportRange {
  from: string;
  to: string;
}

const addedStatus = {
  backlog: { label: 'Por jugar', color: '#929bbf' },
  playing: { label: 'Jugando', color: '#a78bfa' },
  beaten: { label: 'Terminados', color: '#6ed9b0' },
  abandoned: { label: 'Abandonados', color: '#dfa5a7' },
};

interface LibraryProgress extends ReportRange {
  addedGames: number;
  backlogAsOf: string;
  backlogCount: number;
  addedByStatus: { status: keyof typeof addedStatus; count: number }[];
  oldestBacklog: { game: string; addedOn: string; daysWaiting: number }[];
}

interface PremiumFunnel extends ReportRange {
  asOf: string;
  checkoutsStarted: number;
  checkoutsReady: number;
  firstPayments: number;
  eligibleForRenewal: number;
  renewed: number;
  rejectedRenewalPeriods: number;
  recoveredRenewalPeriods: number;
}

interface RecommendationCounts {
  generations: number;
  suggested: number;
  helpful: number;
  unhelpful: number;
  unrated: number;
}

interface RecommendationUsefulness extends ReportRange, RecommendationCounts {
  months: (RecommendationCounts & { month: string })[];
}

const reports = {
  progress: { title: 'Progreso de tu biblioteca', path: '/reports/me/library/progress' },
  premium: { title: 'Conversión y renovación Premium', path: '/admin/reports/premium-funnel' },
  recommendations: {
    title: 'Utilidad de las recomendaciones',
    path: '/admin/reports/recommendations',
  },
};
const monthFormat = new Intl.DateTimeFormat('es-AR', {
  month: 'short',
  year: 'numeric',
  timeZone: 'UTC',
});
const cutoffFormat = new Intl.DateTimeFormat('es-AR', {
  dateStyle: 'medium',
  timeStyle: 'short',
  timeZone: 'UTC',
});
const percentFormat = new Intl.NumberFormat('es-AR', {
  style: 'percent',
  maximumFractionDigits: 1,
});

import { ReportTableScroll } from './report-table-scroll';

@Component({
  selector: 'app-outcome-report',
  imports: [
    ReportTableScroll,
    ReportLoadState,
    ReportPeriodFilter,
    ReportBreadcrumb,
    BaseChartDirective,
    NgTemplateOutlet,

    RouterLink,
    ReportDownload,
  ],
  providers: [
    provideCharts({
      registerables: [BarController, BarElement, CategoryScale, Legend, LinearScale, Tooltip],
    }),
  ],
  templateUrl: './outcome-report.html',
  styleUrls: ['./library-report.css', './period-report.css', './outcome-report.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OutcomeReportPage {
  protected readonly config =
    reports[inject(ActivatedRoute).snapshot.data['report'] as keyof typeof reports];
  protected readonly period = createPeriodReport<
    LibraryProgress | PremiumFunnel | RecommendationUsefulness
  >(this.config.path, 'No pudimos cargar el reporte.');
  protected readonly rangeLabel = reportRangeLabel;
  protected readonly dayLabel = reportDateLabel;
  protected readonly monthLabel = (day: string) => monthFormat.format(new Date(`${day}T00:00:00Z`));
  protected readonly cutoffLabel = (time: string) => cutoffFormat.format(new Date(time));
  protected readonly addedStatus = addedStatus;
  protected readonly percentage = (count: number, total: number) =>
    total ? percentFormat.format(count / total) : 'Sin base de cálculo';
  protected readonly chartOptions: ChartOptions<'bar'> = {
    responsive: true,
    maintainAspectRatio: false,
    animation: false,
    datasets: { bar: { maxBarThickness: 68 } },
    scales: {
      x: { stacked: true, ticks: { color: '#deddef' }, grid: { display: false } },
      y: {
        stacked: true,
        beginAtZero: true,
        ticks: { color: '#bcbdd0', precision: 0 },
        grid: { color: '#ffffff14' },
      },
    },
    plugins: { legend: { labels: { color: '#deddef', boxWidth: 12 } } },
  };
  protected readonly progressChartOptions: ChartOptions<'bar'> = {
    ...this.chartOptions,
    indexAxis: 'y',
    datasets: { bar: { maxBarThickness: 30 } },
    scales: {
      x: {
        beginAtZero: true,
        ticks: { color: '#bcbdd0', precision: 0 },
        grid: { color: '#ffffff14' },
      },
      y: { ticks: { color: '#deddef' }, grid: { display: false } },
    },
    plugins: { legend: { display: false } },
  };
  protected readonly chartData = computed<ChartData<'bar'>>(() => {
    const result = this.period.result();
    if (result && 'addedGames' in result) {
      return {
        labels: result.addedByStatus.map((row) => addedStatus[row.status].label),
        datasets: [
          {
            label: 'Juegos',
            data: result.addedByStatus.map((row) => row.count),
            backgroundColor: result.addedByStatus.map((row) => addedStatus[row.status].color),
            borderRadius: 4,
          },
        ],
      };
    }
    if (result && 'suggested' in result) {
      return {
        labels: result.months.map((row) => this.monthLabel(row.month)),
        datasets: [
          {
            label: 'Útiles',
            data: result.months.map((row) => row.helpful),
            backgroundColor: '#6ed9b0',
          },
          {
            label: 'No útiles',
            data: result.months.map((row) => row.unhelpful),
            backgroundColor: hatchedBar('#d1a5f4'),
          },
          {
            label: 'Sin valoración',
            data: result.months.map((row) => row.unrated),
            backgroundColor: hatchedBar('#9299b1', 'horizontal'),
          },
        ],
      };
    }
    return { labels: [], datasets: [] };
  });

  protected readonly funnel = computed(() => {
    const result = this.period.result();
    if (!result || !('checkoutsStarted' in result)) return [];
    return [
      { label: 'Checkouts iniciados', count: result.checkoutsStarted },
      { label: 'Confirmados por el proveedor', count: result.checkoutsReady },
      { label: 'Primer cobro aprobado', count: result.firstPayments },
    ];
  });
}
