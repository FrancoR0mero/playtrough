import { ChangeDetectionStrategy, Component, computed } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BarController, BarElement, CategoryScale, LinearScale, Tooltip } from 'chart.js';
import type { ChartData, ChartOptions } from 'chart.js';
import { BaseChartDirective, provideCharts } from 'ng2-charts';
import { CASE_STATES, label } from '../moderation/moderation-labels';
import { createPeriodReport, reportDateLabel, reportRangeLabel } from './period-report';
import { ReportBreadcrumb } from './report-breadcrumb';
import { ReportLoadState } from './report-load-state';
import { ReportPeriodFilter } from './report-period-filter';
import { ReportDownload } from './report-download';

interface ModerationMetricsReport {
  from: string;
  to: string;
  totalCases: number;
  byStatus: { status: string; count: number }[];
  casesWithFirstClosure: number;
  averageResolutionHours: number | null;
  aiAssistedCases: number;
  reviewedAutomaticHides: number;
  reversedAutomaticHides: number;
  automaticHideBreakdown: {
    model: string | null;
    policyVersionId: number | null;
    category: string | null;
    reviewed: number;
    reversed: number;
  }[];
}

const stateColors: Record<string, string> = {
  open: '#a78bfa',
  inReview: '#edbf79',
  resolved: '#6ed9b0',
  dismissed: '#a4adc4',
};
const hours = new Intl.NumberFormat('es-AR', { maximumFractionDigits: 2 });
const percent = new Intl.NumberFormat('es-AR', { style: 'percent', maximumFractionDigits: 1 });

import { ReportTableScroll } from './report-table-scroll';

@Component({
  selector: 'app-moderation-metrics-report',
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
  templateUrl: './moderation-metrics-report.html',
  styleUrls: ['./library-report.css', './period-report.css', './moderation-metrics-report.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ModerationMetricsReportPage {
  protected readonly period = createPeriodReport<ModerationMetricsReport>(
    '/admin/reports/moderation',
    'No pudimos cargar las métricas de moderación.',
  );
  protected readonly rangeLabel = reportRangeLabel;
  protected readonly dayLabel = reportDateLabel;
  protected readonly statusLabel = (status: string) => label(CASE_STATES, status);
  protected readonly hourLabel = (value: number) => hours.format(value);
  protected readonly percentage = (count: number, total: number) => percent.format(count / total);
  protected readonly chartData = computed<ChartData<'bar'>>(() => {
    const rows = this.period.result()?.byStatus ?? [];
    return {
      labels: rows.map((row) => this.statusLabel(row.status)),
      datasets: [
        {
          label: 'Casos',
          data: rows.map((row) => row.count),
          backgroundColor: rows.map((row) => stateColors[row.status] ?? '#a78bfa'),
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
    plugins: { legend: { display: false } },
  };
}
