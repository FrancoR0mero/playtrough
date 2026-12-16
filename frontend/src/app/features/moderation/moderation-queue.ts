import { DatePipe, KeyValuePipe } from '@angular/common';
import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  inject,
  Injector,
  signal,
} from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { tap } from 'rxjs';
import { AuthService } from '../auth/services/auth';
import { ModerationAdminNav } from './moderation-admin-nav';
import { ModerationApi, ModerationCase, ModerationPage } from './moderation-api';
import { CASE_STATES, CONTENT_TYPES, PRIORITIES, SOURCES, label } from './moderation-labels';
import {
  ModerationReturn,
  queueParams,
  readQueueFilters,
  QueueFilters,
} from './moderation-location';
import { ModerationPager } from './moderation-pager';

@Component({
  selector: 'app-moderation-queue',
  imports: [DatePipe, KeyValuePipe, RouterLink, ModerationAdminNav, ModerationPager],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './moderation-queue.html',
})
export class ModerationQueuePage {
  private readonly relativeTime = new Intl.RelativeTimeFormat('es-AR', { numeric: 'auto' });
  private readonly api = inject(ModerationApi);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly navigation = inject(ModerationReturn);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  protected readonly auth = inject(AuthService);
  protected readonly states = CASE_STATES;
  protected readonly types = CONTENT_TYPES;
  protected readonly priorities = PRIORITIES;
  protected readonly sources = SOURCES;
  protected readonly label = label;
  protected readonly query = signal(readQueueFilters(this.route.snapshot.queryParamMap), {
    equal: (a, b) =>
      a.page === b.page &&
      a.status === b.status &&
      a.priority === b.priority &&
      a.contentType === b.contentType &&
      a.source === b.source &&
      a.appealsOnly === b.appealsOnly,
  });
  protected readonly linkParams = computed(() => queueParams(this.query()));
  protected readonly appliedFilters = computed(() => {
    const { status, priority, contentType, source } = this.query();
    return [
      status && label(this.states, status),
      priority && 'Prioridad ' + label(this.priorities, priority).toLowerCase(),
      contentType && label(this.types, contentType),
      source && label(this.sources, source),
    ].filter(Boolean);
  });
  protected readonly returnedNotice = signal('');
  protected readonly result = rxResource({
    params: () => this.query(),
    stream: ({ params }) =>
      this.api.list({ ...params }).pipe(tap((list) => this.restoreFocus(list))),
  });

  constructor() {
    this.route.queryParamMap?.pipe(takeUntilDestroyed()).subscribe((params) => {
      this.query.set(readQueueFilters(params));
    });
  }

  protected filter(status: string, priority: string, contentType: string, source: string) {
    this.apply({ ...this.query(), page: 1, status, priority, contentType, source });
  }

  protected showAppeals(appeals: boolean) {
    this.apply({ ...this.query(), page: 1, status: '', appealsOnly: appeals ? 'true' : '' });
  }

  protected resetFilters() {
    this.apply({ ...readQueueFilters(), appealsOnly: this.query().appealsOnly });
  }

  protected page(page: number) {
    this.apply({ ...this.query(), page });
  }

  protected age(createdAt: string) {
    const hours = Math.max(0, Math.floor((Date.now() - Date.parse(createdAt)) / 3_600_000));
    if (!Number.isFinite(hours)) return 'Fecha no disponible';
    return hours < 24
      ? this.relativeTime.format(-hours, 'hour')
      : this.relativeTime.format(-Math.floor(hours / 24), 'day');
  }

  protected remember(event: MouseEvent, id: string, row: number) {
    if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
    this.navigation.last = { id, row };
  }

  private apply(next: QueueFilters) {
    this.returnedNotice.set('');
    this.query.set(next);
    if (this.route.snapshot.routeConfig) {
      void this.router.navigate([], {
        relativeTo: this.route,
        queryParams: queueParams(next),
        replaceUrl: true,
      });
    }
  }

  private restoreFocus(list: ModerationPage<ModerationCase>) {
    const previous = this.navigation.last;
    if (!previous) return;
    if (!list.items.length && list.page > 1) {
      afterNextRender(() => this.page(list.page - 1), { injector: this.injector });
      return;
    }
    this.navigation.last = undefined;
    const match = list.items.findIndex((item) => item.id === previous.id);
    if (match === -1) this.returnedNotice.set('El caso ya no aparece en esta página de la cola.');
    const position = match >= 0 ? match : Math.min(previous.row, list.items.length - 1);
    afterNextRender(
      () => {
        const host = this.host.nativeElement;
        const row = host.querySelectorAll<HTMLAnchorElement>('[data-case-row]').item(position);
        (row ?? host.querySelector<HTMLElement>('#moderation-results'))?.focus();
      },
      { injector: this.injector },
    );
  }
}
