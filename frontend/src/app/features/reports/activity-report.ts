import { ChangeDetectionStrategy, Component, computed } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BarController, BarElement, CategoryScale, Legend, LinearScale, Tooltip } from 'chart.js';
import type { ChartData, ChartOptions } from 'chart.js';
import { hatchedBar } from './report-chart-fill';
import { BaseChartDirective, provideCharts } from 'ng2-charts';
import { ActivityComparison } from './activity-comparison';
import { createPeriodReport, reportDateLabel, reportRangeLabel } from './period-report';
import { ReportBreadcrumb } from './report-breadcrumb';
import { ReportLoadState } from './report-load-state';
import { ReportPeriodFilter } from './report-period-filter';
import { ReportDownload } from './report-download';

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

@Component({
  selector: 'app-activity-report',
  imports: [
    ReportLoadState,
    ReportPeriodFilter,
    ReportBreadcrumb,
    BaseChartDirective,

    RouterLink,
    ReportDownload,
    ActivityComparison,
  ],
  providers: [
    provideCharts({
      registerables: [BarController, BarElement, CategoryScale, Legend, LinearScale, Tooltip],
    }),
  ],
  templateUrl: './activity-report.html',
  styleUrls: ['./library-report.css', './period-report.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ActivityReportPage {
  protected readonly period = createPeriodReport<ActivityReport>(
    '/reports/me/activity',
    'No pudimos cargar tu actividad.',
  );
  protected readonly rangeLabel = reportRangeLabel;
  protected readonly dayLabel = reportDateLabel;
  protected readonly monthLabel = (day: string) => months.format(new Date(`${day}T00:00:00Z`));
  protected readonly chartData = computed<ChartData<'bar'>>(() => {
    const rows = this.period.result()?.months ?? [];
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
          backgroundColor: hatchedBar('#6ed9b0'),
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
}
