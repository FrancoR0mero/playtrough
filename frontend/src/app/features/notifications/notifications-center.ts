import { DatePipe } from '@angular/common';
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
  signal,
  untracked,
  viewChild,
  viewChildren,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import {
  auditTime,
  catchError,
  EMPTY,
  expand,
  finalize,
  Observable,
  of,
  reduce,
  startWith,
  Subscription,
  switchMap,
} from 'rxjs';
import { NotificationItem, NotificationPage, NotificationsApi } from './notifications-api';
import { NotificationsState } from './notifications-state';

@Component({
  selector: 'app-notifications-center',
  imports: [DatePipe, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './notifications-center.html',
})
export class NotificationsCenterComponent {
  private readonly api = inject(NotificationsApi);
  private readonly state = inject(NotificationsState);
  protected readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly heading = viewChild<ElementRef<HTMLElement>>('heading');
  private readonly renderedRows = viewChildren<ElementRef<HTMLElement>>('row');
  private readonly notice = viewChild<ElementRef<HTMLElement>>('notice');
  private loaded = false;
  private retryOrigin?: HTMLButtonElement;
  private olderRequest?: Subscription;
  protected readonly rows = signal<NotificationItem[]>([]);
  protected readonly datedRows = computed(() => {
    let previous = '';
    return this.rows().map((item) => {
      const day = new Date(item.createdAt).toDateString();
      const startsDay = day !== previous;
      previous = day;
      return { item, startsDay };
    });
  });
  protected readonly nextCursor = signal<string | null>(null);
  protected readonly cutoff = signal<string | null>(null);
  protected readonly loading = signal(true);
  protected readonly refreshing = signal(false);
  protected readonly loadingOlder = signal(false);
  protected readonly error = signal(false);
  protected readonly olderError = signal(false);
  protected readonly actionError = signal(false);
  protected readonly pending = signal(false);
  protected readonly unread = this.state.unreadCount;
  protected readonly feedback = signal('');

  constructor() {
    afterNextRender(() => this.heading()?.nativeElement.focus());
    effect((onCleanup) => {
      const account = this.state.account();
      this.loaded = false;
      this.retryOrigin = undefined;
      this.rows.set([]);
      this.nextCursor.set(null);
      this.cutoff.set(null);
      this.error.set(false);
      this.actionError.set(false);
      this.pending.set(false);
      this.feedback.set('');
      this.refreshing.set(false);
      this.loading.set(account !== null);
      if (account === null) return;

      const pages = untracked(() =>
        this.state.changes
          .pipe(
            auditTime(50),
            startWith(undefined),
            switchMap(() => {
              this.olderRequest?.unsubscribe();
              this.loading.set(!this.loaded);
              this.refreshing.set(this.loaded);
              return this.loadWindow().pipe(catchError(() => of(null)));
            }),
          )
          .subscribe((page) => {
            if (this.state.account() !== account) return;
            this.loading.set(false);
            this.refreshing.set(false);
            if (page) {
              this.loaded = true;
              this.rows.set(this.mergeItems(page.items));
              this.nextCursor.set(page.nextCursor);
              this.cutoff.set(page.readCutoff);
            }
            this.error.set(page === null);
            const origin = this.retryOrigin;
            this.retryOrigin = undefined;
            if (origin && page) this.restoreFocus(origin, () => this.heading()?.nativeElement);
          }),
      );
      onCleanup(() => {
        pages.unsubscribe();
        this.olderRequest?.unsubscribe();
      });
    });
  }

  protected retry(trigger: HTMLButtonElement): void {
    if (this.loading() || this.refreshing()) return;
    if (trigger.ownerDocument.activeElement === trigger) this.retryOrigin = trigger;
    this.state.refresh();
  }

  private loadWindow() {
    const boundary = this.rows().at(-1);
    const seenCursors = new Set<string>();
    return this.api.list().pipe(
      expand((page) => {
        const last = page.items.at(-1);
        if (
          !boundary ||
          !last ||
          !page.nextCursor ||
          !this.isNewer(last, boundary) ||
          seenCursors.has(page.nextCursor)
        )
          return EMPTY;
        seenCursors.add(page.nextCursor);
        return this.api.list(page.nextCursor);
      }, 1),
      reduce<NotificationPage, NotificationPage | null>(
        (window, page) =>
          window
            ? { ...window, items: [...window.items, ...page.items], nextCursor: page.nextCursor }
            : page,
        null,
      ),
    );
  }

  private isNewer(item: NotificationItem, boundary: NotificationItem): boolean {
    const dates = Date.parse(item.createdAt) - Date.parse(boundary.createdAt);
    return (
      dates > 0 ||
      (dates === 0 &&
        (item.id.length > boundary.id.length ||
          (item.id.length === boundary.id.length && item.id > boundary.id)))
    );
  }

  private mergeItems(items: NotificationItem[]): NotificationItem[] {
    const previous = new Map(this.rows().map((item) => [item.id, item.readAt]));
    return [
      ...new Map(
        items.map((item) => [
          item.id,
          { ...item, readAt: item.readAt ?? previous.get(item.id) ?? null },
        ]),
      ).values(),
    ];
  }

  protected loadOlder(trigger: HTMLButtonElement): void {
    const cursor = this.nextCursor();
    const account = this.state.account();
    if (
      cursor === null ||
      account === null ||
      this.loading() ||
      this.refreshing() ||
      this.loadingOlder()
    )
      return;
    const focused = trigger.ownerDocument.activeElement === trigger;
    this.loadingOlder.set(true);
    this.olderError.set(false);
    this.olderRequest = this.api
      .list(cursor)
      .pipe(finalize(() => this.loadingOlder.set(false)))
      .subscribe({
        next: (page: NotificationPage) => {
          if (this.state.account() !== account) return;
          const existing = new Set(this.rows().map((item) => item.id));
          const added = page.items.filter((item) => !existing.has(item.id));
          this.rows.set(this.mergeItems([...this.rows(), ...added]));
          this.nextCursor.set(page.nextCursor);
          if (focused)
            this.restoreFocus(
              trigger,
              () =>
                this.findRow(added[0]?.id) ??
                (trigger.isConnected ? trigger : this.heading()?.nativeElement),
            );
        },
        error: () => this.olderError.set(true),
      });
  }

  protected open(item: NotificationItem, event: MouseEvent): void {
    if (
      item.readAt === null &&
      event.button === 0 &&
      !event.ctrlKey &&
      !event.metaKey &&
      !event.shiftKey &&
      !event.altKey
    )
      this.state.markOpened(item.id);
  }

  protected read(item: NotificationItem, trigger: HTMLButtonElement): void {
    if (item.readAt === null) this.mutate(this.api.read(item.id), [item.id], trigger, item.id);
  }

  protected readAll(trigger: HTMLButtonElement): void {
    const cutoff = this.cutoff();
    if (cutoff !== null && !this.loading() && this.unread() !== 0)
      this.mutate(
        this.api.readAll(cutoff),
        this.rows().map((item) => item.id),
        trigger,
      );
  }

  private mutate(
    request: Observable<unknown>,
    ids: string[],
    trigger: HTMLButtonElement,
    itemId?: string,
  ): void {
    const account = this.state.account();
    if (account === null || this.pending()) return;
    const focused = trigger.ownerDocument.activeElement === trigger;
    this.pending.set(true);
    this.actionError.set(false);
    this.feedback.set('');
    request
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => {
          if (this.state.account() === account) this.pending.set(false);
        }),
      )
      .subscribe({
        next: () => {
          if (this.state.account() !== account) return;
          const marked = new Set(ids);
          const readAt = new Date().toISOString();
          this.rows.update((rows) =>
            rows.map((item) => (marked.has(item.id) && !item.readAt ? { ...item, readAt } : item)),
          );
          this.feedback.set(
            itemId ? 'Notificación marcada como leída.' : 'Notificaciones marcadas como leídas.',
          );
          if (focused)
            this.restoreFocus(trigger, () =>
              itemId ? this.findRow(itemId) : this.notice()?.nativeElement,
            );
          this.state.refresh();
        },
        error: () => {
          if (this.state.account() === account) this.actionError.set(true);
        },
      });
  }

  private findRow(id?: string): HTMLElement | undefined {
    return this.renderedRows().find((ref) => ref.nativeElement.dataset['notificationId'] === id)
      ?.nativeElement;
  }

  private restoreFocus(origin: HTMLButtonElement, target: () => HTMLElement | undefined): void {
    afterNextRender(
      () => {
        const { activeElement, body } = origin.ownerDocument;
        if (activeElement === origin || activeElement === body) target()?.focus();
      },
      { injector: this.injector },
    );
  }
}
