import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { GameImageComponent } from '../games/game-image';
import {
  createPeriodReport,
  reportDateLabel,
  reportRangeLabel,
  reportUrlState,
} from './period-report';
import { ReportBreadcrumb } from './report-breadcrumb';
import { ReportLoadState } from './report-load-state';
import { ReportPeriodFilter } from './report-period-filter';
import { ReportDownload } from './report-download';

interface ReviewEngagementRow {
  reviewId: number;
  gameId: number;
  game: string;
  coverUrl?: string | null;
  username: string;
  publishedAt: string;
  entryId: number | null;
  likes: number;
  dislikes: number;
  comments: number;
}

interface ReviewEngagementReport {
  from: string | null;
  to: string | null;
  totals: { reviews: number; likes: number; dislikes: number; comments: number };
  byLikes: ReviewEngagementRow[];
  byDislikes: ReviewEngagementRow[];
  byComments: ReviewEngagementRow[];
}

const rankings = [
  { key: 'byLikes', metric: 'likes', label: 'Más likes' },
  { key: 'byDislikes', metric: 'dislikes', label: 'Más dislikes' },
  { key: 'byComments', metric: 'comments', label: 'Más comentarios' },
] as const;
const count = new Intl.NumberFormat('es-AR');
const percent = new Intl.NumberFormat('es-AR', { style: 'percent', maximumFractionDigits: 1 });

import { ReportTableScroll } from './report-table-scroll';

@Component({
  selector: 'app-review-engagement-report',
  imports: [
    ReportTableScroll,
    ReportLoadState,
    ReportPeriodFilter,
    ReportBreadcrumb,
    RouterLink,
    ReportDownload,
    GameImageComponent,
  ],
  templateUrl: './review-engagement-report.html',
  styleUrls: ['./library-report.css', './period-report.css', './review-engagement-report.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReviewEngagementReportPage {
  protected readonly global = inject(ActivatedRoute).snapshot.data['global'] === true;
  protected readonly title = this.global
    ? 'Ranking de reseñas de juegos'
    : 'Impacto de mis reseñas';
  protected readonly period = createPeriodReport<ReviewEngagementReport>(
    this.global ? '/reports/reviews' : '/reports/me/reviews',
    'No pudimos cargar la interacción de las reseñas.',
    { allHistory: true },
  );
  protected readonly rankings = rankings;
  protected readonly selected = signal<(typeof rankings)[number]>(rankings[0]);
  private readonly setUrl = reportUrlState((params) => {
    this.selected.set(
      rankings.find((choice) => choice.metric === params.get('rank')) ?? rankings[0],
    );
  });
  protected readonly rows = computed(() => this.period.result()?.[this.selected().key] ?? []);
  protected readonly summaryLabels = [
    { key: 'reviews', label: 'Reseñas' },
    { key: 'likes', label: 'Likes recibidos' },
    { key: 'dislikes', label: 'Dislikes recibidos' },
    { key: 'comments', label: 'Comentarios' },
  ] as const;
  protected readonly rangeLabel = reportRangeLabel;
  protected readonly dayLabel = reportDateLabel;
  protected readonly publishedLabel = (date: string) => reportDateLabel(date.slice(0, 10));
  protected readonly countLabel = (number: number) => count.format(number);
  protected readonly positiveShare = (likes: number, dislikes: number) =>
    percent.format(likes / (likes + dislikes));

  protected selectRanking(ranking: (typeof rankings)[number]): void {
    this.selected.set(ranking);
    this.setUrl({ rank: ranking === rankings[0] ? null : ranking.metric });
  }
}
