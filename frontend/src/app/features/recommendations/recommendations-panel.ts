import { Dialog, DialogRef } from '@angular/cdk/dialog';
import { DatePipe } from '@angular/common';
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
import { finalize, forkJoin } from 'rxjs';
import type { GameSummary } from '../games/models/game';
import {
  RecommendationGeneration,
  RecommendationOperation,
  RecommendationQuota,
  RecommendationResponse,
  RecommendationsApi,
  RecommendedGame,
} from './recommendations-api';

const REQUEST_ERRORS: Partial<Record<string, string>> = {
  generation_in_progress: 'Ya hay una generación en curso. Actualizá el estado en unos segundos.',
  reservation_expired: 'La espera venció. Volvé a intentar.',
  context_changed: 'Tu biblioteca cambió durante la búsqueda. Volvé a intentar.',
  no_candidates:
    'Todavía no hay juegos aptos para recomendar. Podés explorar el catálogo o actualizar tu biblioteca.',
  no_new_candidates:
    'No hay otros juegos aptos para recomendar. Podés explorar el catálogo o actualizar tu biblioteca.',
  no_suggestions:
    'No encontramos recomendaciones para tu biblioteca actual. Probá de nuevo más tarde.',
  quota_exhausted: 'Alcanzaste el límite diario de generaciones.',
  attempts_exhausted: 'Alcanzaste el límite diario de intentos fallidos.',
  provider_timeout: 'La búsqueda tardó demasiado. Podés reintentar.',
  provider_busy: 'El servicio está ocupado. Probá de nuevo en unos segundos.',
  recommendations_unavailable: 'Las recomendaciones no están disponibles en este momento.',
};

type FeedbackState = 'saving' | 'saved' | 'cleared' | 'error';

@Component({
  selector: 'app-recommendations-panel',
  imports: [DatePipe],
  templateUrl: './recommendations-panel.html',
  styleUrl: './recommendations-panel.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RecommendationsPanel implements OnInit {
  protected readonly dialog = inject<DialogRef<void>>(DialogRef);
  private readonly dialogs = inject(Dialog);
  private readonly api = inject(RecommendationsApi);
  private readonly destroy = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly title = viewChild.required<ElementRef<HTMLElement>>('title');
  private readonly content = viewChild.required<ElementRef<HTMLElement>>('content');
  private readonly results = viewChild<ElementRef<HTMLElement>>('results');
  private readonly retryRead = viewChild<ElementRef<HTMLButtonElement>>('retryRead');
  private readonly generateButton = viewChild<ElementRef<HTMLButtonElement>>('generateButton');

  protected readonly generation = signal<RecommendationGeneration | null>(null);
  protected readonly quota = signal<RecommendationQuota | null>(null);
  protected readonly available = signal(false);
  protected readonly loading = signal(false);
  protected readonly generating = signal(false);
  protected readonly checkingQuota = signal(false);
  protected readonly openingGame = signal(false);
  protected readonly loadError = signal(false);
  protected readonly quotaError = signal(false);
  protected readonly actionError = signal('');
  protected readonly feedbackStates = signal<ReadonlyMap<number, FeedbackState>>(new Map());
  protected readonly savingFeedback = computed(() =>
    Array.from(this.feedbackStates().values()).includes('saving'),
  );
  protected readonly source = signal<RecommendationResponse['source'] | null>(null);
  protected readonly failedCovers = signal<ReadonlySet<string>>(new Set());
  private readonly retryOperation = signal<RecommendationOperation | null>(null);
  private gameDialog: DialogRef<void> | null = null;

  protected readonly canGenerate = computed(
    () =>
      this.available() &&
      !this.loading() &&
      !this.loadError() &&
      !this.generating() &&
      !this.savingFeedback() &&
      !this.checkingQuota() &&
      !this.quotaError() &&
      this.quota()?.canGenerate === true,
  );
  protected readonly actionLabel = computed(() => {
    if (this.generating()) return 'Buscando juegos…';
    if (this.retryOperation()) return 'Reintentar generación';
    return this.generation() ? 'Buscar otros juegos' : 'Generar recomendaciones';
  });

  ngOnInit(): void {
    this.load();
    this.destroy.onDestroy(() => this.gameDialog?.close());
  }

  protected load(trigger?: HTMLButtonElement): void {
    if (this.loading() || this.generating() || this.checkingQuota() || this.savingFeedback())
      return;
    const origin = this.focusOrigin(trigger);
    this.loading.set(true);
    this.loadError.set(false);
    this.actionError.set('');
    this.feedbackStates.set(new Map());
    forkJoin({ current: this.api.current(), quota: this.api.quota() })
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.loading.set(false)),
      )
      .subscribe({
        next: ({ current, quota }) => {
          if (current.generation?.id !== this.generation()?.id) this.source.set(null);
          this.available.set(current.available && quota.available);
          this.generation.set(current.generation);
          this.quota.set(quota);
          this.quotaError.set(false);
          if (origin) this.revealResults(origin);
        },
        error: () => {
          this.loadError.set(true);
          this.restoreFocus(
            origin,
            () => this.retryRead()?.nativeElement ?? this.title().nativeElement,
          );
        },
      });
  }

  protected generate(trigger: HTMLButtonElement): void {
    if (!this.canGenerate()) return;
    const origin = this.focusOrigin(trigger);
    const operation = this.retryOperation() ?? {
      operationId: crypto.randomUUID(),
      refresh: this.generation() !== null,
    };
    this.generating.set(true);
    this.actionError.set('');
    this.api
      .generate(operation)
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.generating.set(false)),
      )
      .subscribe({
        next: (response) => {
          this.retryOperation.set(null);
          this.feedbackStates.set(new Map());
          this.generation.set(response.generation);
          this.source.set(response.source);
          this.revealResults(origin);
          this.updateQuota();
        },
        error: (error: unknown) => {
          const code =
            error instanceof HttpErrorResponse && typeof error.error?.code === 'string'
              ? error.error.code
              : '';
          this.retryOperation.set(operation);
          this.actionError.set(
            REQUEST_ERRORS[code] ?? 'No pudimos cargar nuevas recomendaciones. Probá de nuevo.',
          );
          this.restoreFocus(
            origin,
            () => this.generateButton()?.nativeElement ?? this.title().nativeElement,
          );
          this.updateQuota();
        },
      });
  }

  private focusOrigin(trigger?: HTMLButtonElement): HTMLButtonElement | undefined {
    return trigger?.ownerDocument.activeElement === trigger ? trigger : undefined;
  }

  private revealResults(origin?: HTMLButtonElement): void {
    afterNextRender(
      () => {
        const area = this.content().nativeElement;
        const target = this.results()?.nativeElement ?? this.title().nativeElement;
        if (origin && this.canRestoreFocus(origin)) target.focus({ preventScroll: true });
        if (
          !area.contains(area.ownerDocument.activeElement) ||
          area.ownerDocument.activeElement === target
        )
          area.scrollTop = 0;
      },
      { injector: this.injector },
    );
  }

  private restoreFocus(origin: HTMLButtonElement | undefined, target: () => HTMLElement): void {
    if (!origin) return;
    afterNextRender(
      () => {
        if (this.canRestoreFocus(origin)) target().focus();
      },
      { injector: this.injector },
    );
  }

  private canRestoreFocus(origin: HTMLButtonElement): boolean {
    const { activeElement, body } = origin.ownerDocument;
    return activeElement === origin || activeElement === body;
  }

  protected rate(game: RecommendedGame, helpful: boolean): void {
    const generation = this.generation();
    if (
      !generation ||
      this.loading() ||
      this.generating() ||
      this.feedbackStates().get(game.gameId) === 'saving'
    )
      return;

    const isHelpful = game.isHelpful === helpful ? null : helpful;
    this.setFeedbackState(game.gameId, 'saving');
    this.api
      .setFeedback(generation.id, game.gameId, isHelpful)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: () => {
          this.generation.update((current) =>
            current?.id === generation.id
              ? {
                  ...current,
                  items: current.items.map((item) =>
                    item.gameId === game.gameId ? { ...item, isHelpful } : item,
                  ),
                }
              : current,
          );
          this.setFeedbackState(game.gameId, isHelpful === null ? 'cleared' : 'saved');
        },
        error: () => this.setFeedbackState(game.gameId, 'error'),
      });
  }

  private setFeedbackState(gameId: number, state: FeedbackState): void {
    this.feedbackStates.update((states) => new Map(states).set(gameId, state));
  }

  private updateQuota(): void {
    this.checkingQuota.set(true);
    this.quotaError.set(false);
    this.api
      .quota()
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.checkingQuota.set(false)),
      )
      .subscribe({
        next: (quota) => {
          this.quota.set(quota);
          this.available.set(quota.available);
          if (!quota.available) this.generation.set(null);
        },
        error: () => this.quotaError.set(true),
      });
  }

  protected markCoverFailed(url: string): void {
    this.failedCovers.update((urls) => new Set([...urls, url]));
  }

  protected async openGame(game: RecommendedGame, origin: HTMLButtonElement): Promise<void> {
    if (this.openingGame() || this.gameDialog) return;
    this.openingGame.set(true);
    this.actionError.set('');
    try {
      const { GameDetailComponent } = await import('../games/game-detail');
      if (this.destroy.destroyed) return;
      const data: GameSummary = {
        gameId: game.gameId,
        externalId: game.gameId,
        name: game.name,
        slug: '',
        coverUrl: game.coverUrl,
        releaseYear: null,
        platforms: [],
      };
      this.gameDialog = this.dialogs.open<void, GameSummary>(GameDetailComponent, {
        data,
        ariaModal: true,
        ariaLabelledBy: 'game-detail-title',
        autoFocus: '[data-action="close"]',
        restoreFocus: origin,
        width: '100vw',
        maxWidth: '64rem',
      });
      this.gameDialog.closed.pipe(takeUntilDestroyed(this.destroy)).subscribe(() => {
        this.gameDialog = null;
        if (!this.destroy.destroyed) this.load();
      });
    } catch {
      if (!this.destroy.destroyed) this.actionError.set('No pudimos abrir la ficha del juego.');
    } finally {
      if (!this.destroy.destroyed) this.openingGame.set(false);
    }
  }
}
