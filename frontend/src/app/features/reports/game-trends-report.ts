import { Dialog } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BarController, BarElement, CategoryScale, Legend, LinearScale, Tooltip } from 'chart.js';
import type { ChartData, ChartOptions } from 'chart.js';
import { hatchedBar } from './report-chart-fill';
import { BaseChartDirective, provideCharts } from 'ng2-charts';
import { GameDetailComponent } from '../games/game-detail';
import { GameSummary } from '../games/models/game';
import { createPeriodReport, reportDateLabel, reportRangeLabel } from './period-report';
import { ReportBreadcrumb } from './report-breadcrumb';
import { ReportLoadState } from './report-load-state';
import { ReportPeriodFilter } from './report-period-filter';
import { ReportDownload } from './report-download';

interface GameTrend {
  gameId: number;
  game: string;
  currentAdds: number;
  previousAdds: number;
}

interface GameTrendsReport {
  from: string;
  to: string;
  previousFrom: string;
  previousTo: string;
  games: GameTrend[];
}

const count = new Intl.NumberFormat('es-AR');
const change = new Intl.NumberFormat('es-AR', { signDisplay: 'exceptZero' });

import { ReportTableScroll } from './report-table-scroll';

@Component({
  selector: 'app-game-trends-report',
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
      registerables: [BarController, BarElement, CategoryScale, Legend, LinearScale, Tooltip],
    }),
  ],
  templateUrl: './game-trends-report.html',
  styleUrls: ['./library-report.css', './period-report.css', './game-trends-report.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class GameTrendsReportPage {
  private readonly dialogs = inject(Dialog);
  protected readonly chartOpen = signal(false);
  protected readonly period = createPeriodReport<GameTrendsReport>(
    '/reports/games/trending',
    'No pudimos cargar los juegos en tendencia.',
    { defaultDays: 30, comparePrevious: true },
  );
  protected readonly rangeLabel = reportRangeLabel;
  protected readonly dateLabel = reportDateLabel;
  protected readonly countLabel = (value: number) => count.format(value);
  protected readonly changeLabel = (value: number) => change.format(value);
  protected openGame(row: GameTrend, origin: HTMLButtonElement): void {
    const id = 'trending-game-detail';
    if (this.dialogs.getDialogById(id)) return;
    const game: GameSummary = {
      gameId: row.gameId,
      externalId: 0,
      name: row.game,
      slug: '',
      coverUrl: null,
      releaseYear: null,
      platforms: [],
    };
    this.dialogs.open(GameDetailComponent, {
      id,
      data: game,
      ariaModal: true,
      ariaLabelledBy: 'game-detail-title',
      autoFocus: '[data-action="close"]',
      restoreFocus: origin,
      width: '100vw',
      maxWidth: '64rem',
    });
  }

  protected readonly chartData = computed<ChartData<'bar'>>(() => {
    const games = this.period.result()?.games ?? [];
    return {
      labels: games.map((row) => row.game),
      datasets: [
        {
          label: 'Seleccionado',
          data: games.map((row) => row.currentAdds),
          backgroundColor: '#a78bfa',
          borderRadius: 4,
        },
        {
          label: 'Anterior',
          data: games.map((row) => row.previousAdds),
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
    datasets: { bar: { maxBarThickness: 22 } },
    scales: {
      x: {
        beginAtZero: true,
        ticks: { color: '#bcbdd0', precision: 0 },
        grid: { color: '#ffffff14' },
      },
      y: {
        grid: { display: false },
        ticks: {
          color: '#deddef',
          callback(value) {
            const title = this.getLabelForValue(Number(value));
            return title.length > 22 ? Array.from(title).slice(0, 21).join('') + '…' : title;
          },
        },
      },
    },
    plugins: { legend: { labels: { color: '#deddef', boxWidth: 12 } } },
  };
}
