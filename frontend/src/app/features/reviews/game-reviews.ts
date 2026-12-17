import { MagneticActionDirective } from '../../shared/directives/magnetic-action';
import { Location, NgTemplateOutlet } from '@angular/common';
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
  viewChildren,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ReportContentComponent } from '../reports/report-content';
import { EMPTY, Subscription, combineLatest, expand, finalize, find, map } from 'rxjs';
import { createRateLimitCooldown } from '../auth/rate-limit-cooldown';
import { GameImageComponent } from '../games/game-image';
import { GameDetail } from '../games/models/game';
import { GameCatalogService } from '../games/services/game-catalog';
import { ReactionButtonsComponent } from '../reactions/reaction-buttons';
import { MyReviewDto, PublicReviewDto, RatingSummary, ReviewSort } from './models/review';
import { MyReviewComponent } from './my-review';
import { RatingSummaryComponent } from './rating-summary';
import { ReviewContentComponent } from './review-content';
import { reviewErrorCode } from './review-error';
import { ReviewService } from './services/review';
import { UserAvatarComponent } from '../../shared/components/user-avatar/user-avatar';
import { PremiumBadgeComponent } from '../../shared/components/premium-badge/premium-badge';

type Section = 'detail' | 'mine' | 'list';
const SORTS = [
  { value: 'recent', label: 'Más recientes' },
  { value: 'top', label: 'Mejor puntuadas' },
  { value: 'low', label: 'Peor puntuadas' },
  { value: 'helpful', label: 'Más útiles' },
] as const;
const PAGE_SIZE = 20;

@Component({
  selector: 'app-game-reviews',
  imports: [
    MagneticActionDirective,
    ReportContentComponent,
    RouterLink,
    ReactiveFormsModule,
    GameImageComponent,
    RatingSummaryComponent,
    ReviewContentComponent,
    UserAvatarComponent,
    PremiumBadgeComponent,
    ReactionButtonsComponent,
    MyReviewComponent,
    NgTemplateOutlet,
  ],
  templateUrl: './game-reviews.html',
  styleUrl: '../../shared/components/premium-badge/premium-themes.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class GameReviewsComponent implements OnInit {
  private readonly catalog = inject(GameCatalogService);
  private readonly reviews = inject(ReviewService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly location = inject(Location);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly title = viewChild<ElementRef<HTMLElement>>('title');
  private readonly listTitle = viewChild<ElementRef<HTMLElement>>('listTitle');
  private readonly rows = viewChildren<ElementRef<HTMLElement>>('row');
  private readonly more = viewChild<ElementRef<HTMLButtonElement>>('more');
  private readonly retry = viewChild<ElementRef<HTMLButtonElement>>('retry');
  // Capture entry history once. Replacing ?sort must not turn a direct entry into a back target.
  private readonly hasPrevious = !!this.router.currentNavigation()?.previousNavigation;
  private detailRequest?: Subscription;
  private mineRequest?: Subscription;
  private listRequest?: Subscription;
  private ownReactionsRequest?: Subscription;
  private readonly missingReviews = new Set<number>();
  private externalId = '';
  private localIdentity = false;
  private page = 0;
  private failedPage = 1;
  protected readonly detail = signal<GameDetail | null>(null);
  protected readonly mine = signal<MyReviewDto | null>(null);
  protected readonly editing = signal(false);
  protected readonly editorInitial = signal<MyReviewDto | null>(null);
  protected readonly editorNotice = signal('');
  private readonly editorTrigger = viewChild<ElementRef<HTMLButtonElement>>('editorTrigger');
  protected readonly ownReactions = signal<PublicReviewDto | null>(null);
  protected readonly loadingOwnReactions = signal(false);
  protected readonly ownReactionsError = signal(false);
  protected readonly reactionNotice = signal('');
  protected readonly items = signal<PublicReviewDto[]>([]);
  protected readonly playerItems = computed(() =>
    this.mine() ? this.items().filter((review) => !review.isMine) : this.items(),
  );
  protected readonly summary = signal<RatingSummary>({ average: null, count: 0 });
  protected readonly sorts = SORTS;
  protected readonly sort = new FormControl<ReviewSort>('recent', { nonNullable: true });
  private selectedSort: ReviewSort = 'recent';
  protected readonly loading = { detail: signal(false), mine: signal(false), list: signal(false) };
  protected readonly errors = {
    detail: signal<string | null>(null),
    mine: signal<string | null>(null),
    list: signal<string | null>(null),
  };
  protected readonly cooldowns = {
    detail: createRateLimitCooldown(),
    mine: createRateLimitCooldown(),
    list: createRateLimitCooldown(),
    ownReactions: createRateLimitCooldown(),
  };
  protected readonly notFound = signal(false);
  protected readonly listLoaded = signal(false);
  protected readonly hasMore = signal(false);
  protected readonly pageNotice = signal('');

  ngOnInit(): void {
    combineLatest([this.route.paramMap, this.route.queryParamMap])
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(([params, query]) => {
        const localIdentity = params.has('gameId');
        const externalId = params.get('gameId') ?? params.get('externalId') ?? '';
        const sort = SORTS.find((option) => option.value === query.get('sort'))?.value ?? 'recent';
        const changedSort = this.selectedSort !== sort;
        this.selectedSort = sort;
        this.sort.setValue(sort, { emitEvent: false });
        if (this.externalId !== externalId || this.localIdentity !== localIdentity) {
          this.localIdentity = localIdentity;
          this.externalId = externalId;
          this.loadDetail();
        } else if (changedSort && this.detail()) this.resetList();
      });
    this.sort.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((sort) => {
      void this.router.navigate([], {
        relativeTo: this.route,
        queryParams: { sort },
        queryParamsHandling: 'merge',
        replaceUrl: true,
      });
    });
    this.reviews.changes$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((change) => {
      if (change.gameId !== this.detail()?.id) return;
      this.mineRequest?.unsubscribe();
      this.mine.set(change.type === 'deleted' ? null : change.review);
      if (this.editing() && change.type !== 'deleted') {
        this.editorNotice.set(
          change.type === 'created' ? 'Reseña publicada' : 'Reseña actualizada',
        );
      }
      if (this.ownReactions()?.id !== this.mine()?.id) this.ownReactions.set(null);
      this.errors.mine.set(null);
      this.summary.set(change.ratingSummary);
      this.resetList();
    });
    this.focusTitle();
  }

  protected back(): void {
    if (this.hasPrevious) this.location.back();
    else void this.router.navigate(['/games']);
  }

  protected loadDetail(): void {
    this.detailRequest?.unsubscribe();
    this.mineRequest?.unsubscribe();
    this.listRequest?.unsubscribe();
    this.ownReactionsRequest?.unsubscribe();
    this.ownReactions.set(null);
    this.ownReactionsError.set(false);
    this.reactionNotice.set('');
    this.missingReviews.clear();
    this.detail.set(null);
    this.mine.set(null);
    this.editing.set(false);
    this.editorNotice.set('');
    this.pageNotice.set('');
    this.items.set([]);
    this.listLoaded.set(false);
    this.hasMore.set(false);
    this.notFound.set(false);
    for (const section of ['detail', 'mine', 'list'] as const) this.errors[section].set(null);
    if (
      !/^\d+$/.test(this.externalId) ||
      Number(this.externalId) <= 0 ||
      !Number.isSafeInteger(Number(this.externalId))
    ) {
      this.notFound.set(true);
      this.errors.detail.set('No encontramos este juego');
      return;
    }
    if (this.cooldowns.detail.remaining()) {
      this.errors.detail.set('Ya podés reintentar la carga del juego.');
      return;
    }
    this.loading.detail.set(true);
    this.detailRequest = (
      this.localIdentity
        ? this.catalog.getLocalDetail(Number(this.externalId))
        : this.catalog.getDetail(Number(this.externalId))
    )
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loading.detail.set(false)),
      )
      .subscribe({
        next: (detail) => {
          this.detail.set(detail);
          this.summary.set(detail.ratingSummary);
          this.focusTitle();
          this.loadMine();
          this.resetList();
        },
        error: (error: unknown) => this.handleError('detail', error),
      });
  }

  protected loadMine(): void {
    const game = this.detail();
    if (!game || this.loading.mine() || this.notFound()) return;
    if (this.cooldowns.mine.remaining()) {
      this.errors.mine.set('Ya podés reintentar la carga de tu reseña.');
      return;
    }
    this.errors.mine.set(null);
    this.loading.mine.set(true);
    this.mineRequest = this.reviews
      .getMine(game.id)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loading.mine.set(false)),
      )
      .subscribe({
        next: (review) => {
          this.mine.set(review);
          this.resolveOwnReactions();
        },
        error: (error: unknown) => {
          if (reviewErrorCode(error) === 'review_not_found') this.mine.set(null);
          else this.handleError('mine', error);
        },
      });
  }

  protected loadMore(trigger: HTMLButtonElement): void {
    if (this.hasMore()) this.loadPage(this.page + 1, trigger);
  }

  protected openEditor(): void {
    this.editorNotice.set('');
    this.editorInitial.set(this.mine());
    this.editing.set(true);
  }

  protected editorChanged(editing: boolean): void {
    if (editing) return;
    this.editing.set(false);
    afterNextRender(() => this.editorTrigger()?.nativeElement.focus(), { injector: this.injector });
  }
  protected retryList(trigger: HTMLButtonElement): void {
    this.loadPage(this.failedPage, trigger);
  }

  private resetList(): void {
    this.listRequest?.unsubscribe();
    this.ownReactionsRequest?.unsubscribe();
    this.ownReactionsError.set(false);
    this.items.set([]);
    this.page = 0;
    this.failedPage = 1;
    this.hasMore.set(false);
    this.listLoaded.set(false);
    this.pageNotice.set('');
    this.errors.list.set(null);
    if (this.cooldowns.list.remaining()) {
      this.errors.list.set('Ya podés reintentar la carga de las reseñas.');
      return;
    }
    this.loadPage(1);
  }

  private loadPage(page: number, trigger?: HTMLButtonElement): void {
    const game = this.detail();
    if (!game || this.loading.list() || this.cooldowns.list.remaining() || this.notFound()) return;
    const origin = trigger?.ownerDocument.activeElement === trigger ? trigger : undefined;
    const previousIds = new Set(this.playerItems().map((item) => item.id));
    const sort = this.selectedSort;
    this.failedPage = page;
    this.loading.list.set(true);
    this.errors.list.set(null);
    this.listRequest = this.reviews
      .list(game.id, this.selectedSort, page, PAGE_SIZE)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loading.list.set(false)),
      )
      .subscribe({
        next: (response) => {
          const unique = new Map(this.items().map((item) => [item.id, item]));
          for (const item of response.items) {
            if (!this.missingReviews.has(item.id)) unique.set(item.id, item);
          }
          this.items.set([...unique.values()]);
          this.summary.set(response.ratingSummary);
          this.page = response.page;
          this.hasMore.set(response.hasMore);
          this.listLoaded.set(true);
          this.resolveOwnReactions();
          if (!trigger) return;
          const added = this.playerItems().filter((item) => !previousIds.has(item.id));
          this.pageNotice.set(
            added.length === 1
              ? 'Se cargó 1 reseña'
              : added.length
                ? `Se cargaron ${added.length} reseñas`
                : 'No se agregaron reseñas a la lista',
          );
          this.restoreListFocus(origin, game.id, sort, () => {
            const index = this.playerItems().findIndex((item) => item.id === added[0]?.id);
            return this.rows()[index]?.nativeElement ?? this.more()?.nativeElement;
          });
        },
        error: (error: unknown) => {
          this.handleError('list', error);
          this.restoreListFocus(origin, game.id, sort, () => this.retry()?.nativeElement);
        },
      });
  }

  private restoreListFocus(
    origin: HTMLButtonElement | undefined,
    gameId: number,
    sort: ReviewSort,
    target: () => HTMLElement | undefined,
  ): void {
    if (!origin) return;
    afterNextRender(
      () => {
        const { activeElement, body } = origin.ownerDocument;
        if (this.detail()?.id !== gameId || this.selectedSort !== sort) return;
        if (activeElement === origin || activeElement === body) {
          const element = target();
          (element && !element.matches(':disabled')
            ? element
            : this.listTitle()?.nativeElement
          )?.focus();
        }
      },
      { injector: this.injector },
    );
  }

  protected retryOwnReactions(): void {
    this.ownReactionsError.set(false);
    this.resolveOwnReactions();
  }

  protected reviewUnavailable(id: number, row: HTMLElement): void {
    const restoreFocus = row.contains(row.ownerDocument.activeElement);
    this.missingReviews.add(id);
    this.items.update((items) => items.filter((item) => item.id !== id));
    this.reactionNotice.set('Esta reseña ya no está disponible.');
    if (restoreFocus)
      afterNextRender(() => this.listTitle()?.nativeElement.focus(), { injector: this.injector });
  }

  private resolveOwnReactions(): void {
    const mine = this.mine();
    const game = this.detail();
    if (!mine || !game || !this.listLoaded()) return;
    const listed = this.items().find((item) => item.id === mine.id && item.isMine);
    if (listed) {
      this.ownReactionsRequest?.unsubscribe();
      this.ownReactionsError.set(false);
      this.ownReactions.set(listed);
      return;
    }
    if (
      this.ownReactions()?.id === mine.id ||
      this.loadingOwnReactions() ||
      this.ownReactionsError() ||
      this.cooldowns.ownReactions.remaining() ||
      !this.hasMore()
    )
      return;

    // The /me DTO has no reaction counts. Search pages beyond the loaded list without
    // changing the user's page or sort, and stop as soon as the review is found.
    const sort = this.selectedSort;
    const match = (item: PublicReviewDto) => item.id === mine.id && item.isMine;
    this.loadingOwnReactions.set(true);
    this.ownReactionsRequest = this.reviews
      .list(game.id, sort, this.page + 1, PAGE_SIZE)
      .pipe(
        expand(
          (page) =>
            page.hasMore && !page.items.some(match)
              ? this.reviews.list(game.id, sort, page.page + 1, PAGE_SIZE)
              : EMPTY,
          1,
        ),
        map((page) => page.items.find(match)),
        find((item) => item !== undefined),
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loadingOwnReactions.set(false)),
      )
      .subscribe({
        next: (item) => this.ownReactions.set(item ?? null),
        error: (error: unknown) => {
          this.cooldowns.ownReactions.handle(error);
          this.ownReactionsError.set(true);
        },
      });
  }

  private handleError(section: Section, error: unknown): void {
    if (error instanceof HttpErrorResponse && error.status === 401) return;
    if (this.cooldowns[section].handle(error)) {
      this.errors[section].set('Ya podés reintentar la carga.');
      return;
    }
    const code = reviewErrorCode(error);
    if (code === 'game_not_found') {
      this.notFound.set(true);
      this.errors[section].set('No encontramos este juego');
    } else
      this.errors[section].set(
        code === 'catalog_unavailable'
          ? 'El catálogo no está disponible en este momento, probá más tarde'
          : 'No pudimos cargar las reseñas. Revisá tu conexión e intentá de nuevo.',
      );
  }

  private focusTitle(): void {
    afterNextRender(() => this.title()?.nativeElement.focus(), { injector: this.injector });
  }
}
