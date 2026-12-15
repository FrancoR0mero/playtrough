import { ChangeDetectionStrategy, Component, computed } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BarController, BarElement, CategoryScale, LinearScale, Tooltip } from 'chart.js';
import type { ChartData, ChartOptions } from 'chart.js';
import { BaseChartDirective, provideCharts } from 'ng2-charts';
import { createPeriodReport, reportDateLabel, reportRangeLabel } from './period-report';
import { ReportBreadcrumb } from './report-breadcrumb';
import { ReportLoadState } from './report-load-state';
import { ReportPeriodFilter } from './report-period-filter';
import { ReportDownload } from './report-download';

interface SubscriptionMetricsReport {
  from: string;
  to: string;
  asOf: string;
  activeSubscriptions: number;
  activations: number;
  accessLosses: number;
  byCurrency: { currency: string; gross: number; refunds: number; estimatedRevenue: number }[];
}

const cutoffTime = new Intl.DateTimeFormat('es-AR', {
  dateStyle: 'medium',
  timeStyle: 'short',
  timeZone: 'UTC',
  hourCycle: 'h23',
});
const amount = new Intl.NumberFormat('es-AR', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

import { ReportTableScroll } from './report-table-scroll';

@Component({
  selector: 'app-subscription-metrics-report',
  imports: [
    ReportTableScroll,
    ReportLoadState,
    ReportPeriodFilter,
    ReportBreadcrumb,
    BaseChartDirective,
    RouterLink,
    ReportDownload,
  ],
  providers: [
    provideCharts({
      registerables: [BarController, BarElement, CategoryScale, LinearScale, Tooltip],
    }),
  ],
  templateUrl: './subscription-metrics-report.html',
  styleUrls: ['./library-report.css', './period-report.css', './subscription-metrics-report.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SubscriptionMetricsReportPage {
  protected readonly period = createPeriodReport<SubscriptionMetricsReport>(
    '/admin/reports/subscriptions',
    'No pudimos cargar las métricas de suscripciones.',
  );
  protected readonly rangeLabel = reportRangeLabel;
  protected readonly dayLabel = reportDateLabel;
  protected readonly timeLabel = (instant: string) => cutoffTime.format(new Date(instant));
  protected readonly amountLabel = (value: number, currency: string) =>
    /^[A-Z]{3}$/.test(currency)
      ? new Intl.NumberFormat('es-AR', {
          style: 'currency',
          currency,
          currencyDisplay: 'narrowSymbol',
        }).format(value)
      : amount.format(value);
  protected readonly metrics = computed(() => {
    const report = this.period.result();
    if (!report) return [];
    return [
      {
        label: 'Activas al corte',
        summary: 'Activas al corte',
        count: report.activeSubscriptions,
        color: '#a78bfa',
      },
      {
        label: 'Altas iniciales',
        summary: 'Altas en el período',
        count: report.activations,
        color: '#6ed9b0',
      },
      {
        label: 'Bajas de acceso',
        summary: 'Bajas en el período',
        count: report.accessLosses,
        color: '#edbf79',
      },
    ];
  });
  protected readonly chartData = computed<ChartData<'bar'>>(() => ({
    labels: this.metrics().map((metric) => metric.label),
    datasets: [
      {
        label: 'Suscripciones',
        data: this.metrics().map((metric) => metric.count),
        backgroundColor: this.metrics().map((metric) => metric.color),
        borderRadius: 4,
      },
    ],
  }));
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
    plugins: { legend: { display: false } },
  };
}
