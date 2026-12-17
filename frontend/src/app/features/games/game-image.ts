import { NgTemplateOutlet } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  effect,
  inject,
  input,
  signal,
  untracked,
} from '@angular/core';
import { GameCoversService } from './services/game-covers';

@Component({
  selector: 'app-game-image',
  host: { class: 'block h-full w-full' },
  imports: [NgTemplateOutlet],
  template: `
    @if (imageUrl(); as url) {
      <img
        [src]="url"
        alt=""
        [attr.loading]="priority() ? 'eager' : 'lazy'"
        class="h-full w-full object-center"
        [class.object-cover]="!contain()"
        [class.object-contain]="contain()"
        (error)="markFailed(url)"
        (load)="markLoaded(url)"
      />
    } @else {
      <ng-container [ngTemplateOutlet]="placeholder" />
    }
    <ng-template #placeholder>
      <div
        data-placeholder
        class="flex h-full w-full flex-col items-center justify-center gap-3 bg-slate-800 text-slate-400"
        [class.px-4]="!compact()"
        [class.pb-12]="!compact()"
      >
        <svg
          aria-hidden="true"
          [class]="compact() ? 'h-5 w-5' : 'h-10 w-10'"
          viewBox="0 0 24 24"
          fill="none"
          stroke="currentColor"
          stroke-width="1.2"
        >
          <rect x="3" y="5" width="18" height="14" rx="4" />
          <path d="M6 12h6M9 9v6M16 10h.01M18 14h.01" stroke-linecap="round" />
        </svg>
        @if (!compact()) {
          <span class="text-center text-xs">Imagen no disponible</span>
        }
      </div>
    </ng-template>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class GameImageComponent {
  readonly src = input<string | null>(null);
  readonly fallbackSources = input<readonly (string | null | undefined)[]>([]);
  readonly compact = input(false);
  readonly contain = input(false);
  readonly gameId = input<number>();
  readonly priority = input(false);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private covers?: GameCoversService;
  private readonly visible = signal(false);
  private readonly resolved = signal<
    { gameId: number; url: string | null; original: string | null } | undefined
  >(undefined);
  private readonly failedUrls = signal<ReadonlyMap<string, number>>(new Map());
  protected readonly imageUrl = computed(() => {
    const resolved = this.resolved();
    const original = this.src();
    const url =
      resolved?.gameId === this.gameId() && resolved?.original === original
        ? resolved.url
        : original;
    return (
      [url, ...this.fallbackSources()].find(
        (candidate) => candidate && !this.failedUrls().has(candidate),
      ) ?? null
    );
  });

  constructor() {
    if (typeof IntersectionObserver === 'function') {
      let observer: IntersectionObserver | undefined;
      afterNextRender(() => {
        if (!this.gameId()) return;
        observer = new IntersectionObserver(([entry]) => this.visible.set(entry.isIntersecting), {
          rootMargin: '160px',
        });
        observer.observe(this.host.nativeElement);
      });
      inject(DestroyRef).onDestroy(() => observer?.disconnect());
    }
    effect((onCleanup) => {
      const gameId = this.gameId();
      if (!gameId || !this.visible()) return;
      const stop = untracked(() => {
        const covers = (this.covers ??= this.injector.get(GameCoversService));
        const subscription = covers.watch(gameId).subscribe((url) => {
          this.resolved.set({ gameId, url, original: this.src() });
          if (!url) return;
          const failedAt = this.failedUrls().get(url);
          if (failedAt != null && Date.now() - failedAt >= 30_000) {
            this.failedUrls.update((failed) => {
              const next = new Map(failed);
              next.delete(url);
              return next;
            });
          }
        });
        const resolved = this.resolved();
        const failed = resolved?.gameId === gameId ? resolved.url : this.src();
        if (failed && this.failedUrls().has(failed)) covers.markBroken(gameId, failed);
        return () => subscription.unsubscribe();
      });
      onCleanup(stop);
    });
  }

  protected markFailed(url: string): void {
    this.failedUrls.update((urls) => new Map(urls).set(url, Date.now()));
    const gameId = this.gameId();
    if (gameId) this.covers?.markBroken(gameId, url);
  }

  protected markLoaded(url: string): void {
    const gameId = this.gameId();
    if (gameId) this.covers?.markLoaded(gameId, url);
  }
}
