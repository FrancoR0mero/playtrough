import { MagneticActionDirective } from '../../shared/directives/magnetic-action';
import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  OnInit,
  afterNextRender,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { finalize } from 'rxjs';
import { Router } from '@angular/router';
import { GameBrainAttributionComponent } from '../../shared/components/layout/gamebrain-attribution';
import { ProblemDetails } from '../auth/models/register';
import { createRateLimitCooldown } from '../auth/rate-limit-cooldown';
import { LibraryEntryComponent } from '../library/library-entry';
import { RatingSummaryComponent } from '../reviews/rating-summary';
import { MyReviewComponent } from '../reviews/my-review';
import { ReviewService } from '../reviews/services/review';
import { CardTiltDirective } from './card-tilt';
import { GameImageComponent } from './game-image';
import { GameDetail, GameSummary } from './models/game';
import { GameCatalogService } from './services/game-catalog';

export const GAME_SUMMARY_PREVIEW_LENGTH = 220;

@Component({
  selector: 'app-game-detail',
  imports: [
    MagneticActionDirective,
    CardTiltDirective,
    GameImageComponent,
    GameBrainAttributionComponent,
    LibraryEntryComponent,
    RatingSummaryComponent,
    MyReviewComponent,
  ],
  host: { '(keydown.escape)': 'escape($event)' },
  templateUrl: './game-detail.html',
  styles: `
    :host {
      display: block;
      max-height: 100dvh;
      overflow-y: auto;
    }
    @media (min-width: 640px) {
      :host {
        max-height: 90dvh;
      }
    }
    .game-detail-cover {
      width: min(8rem, 100%);
      aspect-ratio: 3 / 4;
      margin: 0 auto;
    }
    .game-detail-cover-surface {
      position: relative;
      height: 100%;
      overflow: hidden;
      border: 1px solid var(--line);
      border-radius: var(--radius);
      background: var(--surface);
      pointer-events: none;
    }
    @media (min-width: 1024px) {
      .game-detail-cover {
        width: min(12rem, 100%);
      }
    }
    @media (min-width: 1024px) and (hover: hover) and (pointer: fine) and (prefers-reduced-motion: no-preference) {
      .game-detail-cover-surface {
        transition: transform 160ms ease-out, box-shadow 160ms ease-out;
      }
      .game-detail-cover-surface::after {
        content: '';
        position: absolute;
        inset: 0;
        background: radial-gradient(
          circle 9rem at var(--card-light-x, 50%) var(--card-light-y, 50%),
          rgb(255 255 255 / 0.34),
          transparent
        );
        opacity: 0;
        transition: opacity 160ms ease-out;
      }
      [data-tilting] .game-detail-cover-surface {
        transform: perspective(900px) rotateX(var(--card-rotate-x)) rotateY(var(--card-rotate-y));
        box-shadow: 0 14px 26px rgb(0 0 0 / 0.45);
        transition-duration: 65ms, 160ms;
      }
      [data-tilting] .game-detail-cover-surface::after {
        opacity: 1;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class GameDetailComponent implements OnInit {
  protected readonly game = inject<GameSummary>(DIALOG_DATA);
  protected readonly dialog = inject<DialogRef<void>>(DialogRef);
  private readonly catalog = inject(GameCatalogService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly reviews = inject(ReviewService);
  private readonly router = inject(Router);
  private readonly injector = inject(Injector);
  private readonly title = viewChild<ElementRef<HTMLElement>>('detailTitle');
  protected readonly myReview = viewChild(MyReviewComponent);
  protected readonly editing = signal(false);
  protected readonly rating = computed(
    () => this.detail()?.ratingSummary ?? { average: null, count: 0 },
  );
  protected readonly detail = signal<GameDetail | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly retryable = signal(false);
  protected readonly cooldown = createRateLimitCooldown();
  protected readonly expanded = signal(false);
  protected readonly summary = computed(() => this.detail()?.summary?.trim() ?? '');
  protected readonly isLongSummary = computed(
    () => this.summary().length > GAME_SUMMARY_PREVIEW_LENGTH,
  );
  protected readonly visibleSummary = computed(() =>
    this.isLongSummary() && !this.expanded()
      ? this.summary().slice(0, GAME_SUMMARY_PREVIEW_LENGTH).trimEnd() + '…'
      : this.summary(),
  );
  protected readonly releaseDate = computed(() => {
    const value = this.detail()?.releaseDate;
    if (!value) return null;
    // The API returns a calendar date. UTC prevents the previous day appearing in Argentina.
    const date = new Date(`${value}T00:00:00Z`);
    return Number.isNaN(date.getTime())
      ? null
      : new Intl.DateTimeFormat('es-AR', { dateStyle: 'long', timeZone: 'UTC' }).format(date);
  });

  ngOnInit(): void {
    this.reviews.changes$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((change) => {
      this.detail.update((detail) =>
        detail?.id === change.gameId ? { ...detail, ratingSummary: change.ratingSummary } : detail,
      );
    });
    this.loadDetail();
  }

  protected setEditing(editing: boolean): void {
    this.editing.set(editing);
    this.dialog.disableClose = editing;
    if (editing)
      afterNextRender(() => this.title()?.nativeElement.focus(), { injector: this.injector });
  }

  protected closeOrBack(): void {
    if (this.editing()) this.myReview()?.back();
    else this.dialog.close();
  }

  protected escape(event: Event): void {
    if (!this.editing()) return;
    event.preventDefault();
    event.stopPropagation();
    this.myReview()?.back();
  }

  protected refreshSummary(): void {
    this.loadDetail();
  }

  protected viewReviews(): void {
    if (this.editing() || !this.detail()) return;
    this.dialog.config.restoreFocus = false;
    this.dialog.close();
    void this.router.navigate(['/games/local', this.detail()!.id, 'reviews']);
  }

  protected retry(): void {
    if (this.retryable()) this.loadDetail();
  }

  private loadDetail(): void {
    if (this.loading() || this.cooldown.remaining() > 0) return;
    this.loading.set(true);
    this.error.set(null);
    this.retryable.set(false);
    (this.game.gameId
      ? this.catalog.getLocalDetail(this.game.gameId)
      : this.catalog.getDetail(this.game.externalId)
    )
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loading.set(false)),
      )
      .subscribe({
        next: (detail) => {
          this.detail.set(detail);
        },
        error: (error: unknown) => {
          if (error instanceof HttpErrorResponse && error.status === 401) return; // Session handling belongs to the interceptor.
          if (this.cooldown.handle(error)) {
            this.error.set('Ya podés reintentar la carga del detalle.');
            this.retryable.set(true);
            return;
          }
          const problem =
            error instanceof HttpErrorResponse ? (error.error as ProblemDetails | null) : null;
          const code = problem?.extensions?.code ?? problem?.code;
          const notFound =
            code === 'game_not_found' ||
            (error instanceof HttpErrorResponse && error.status === 404);
          this.retryable.set(!notFound);
          this.error.set(
            notFound
              ? 'No encontramos este juego'
              : code === 'catalog_unavailable'
                ? 'El catálogo no está disponible en este momento, probá más tarde'
                : 'No pudimos cargar el detalle del juego. Revisá tu conexión e intentá de nuevo.',
          );
        },
      });
  }
}
