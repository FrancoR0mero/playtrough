import { DatePipe, KeyValuePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  inject,
  signal,
  computed,
  afterNextRender,
  Injector,
  ElementRef,
} from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { tap } from 'rxjs';
import { ModerationAdminNav } from './moderation-admin-nav';
import { ModerationApi } from './moderation-api';
import {
  ACTIONS,
  CASE_STATES,
  CONTENT_TYPES,
  SOURCES,
  VISIBILITY,
  label,
} from './moderation-labels';
import { auditParams, ModerationReturn, readAuditFilters } from './moderation-location';
import { ModerationPager } from './moderation-pager';

@Component({
  selector: 'app-moderation-audit',
  imports: [DatePipe, KeyValuePipe, RouterLink, ModerationPager, ModerationAdminNav],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './moderation-audit.html',
})
export class ModerationAuditPage {
  private readonly api = inject(ModerationApi);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly navigation = inject(ModerationReturn);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  protected readonly label = label;
  protected readonly actions = ACTIONS;
  protected readonly states = CASE_STATES;
  protected readonly types = CONTENT_TYPES;
  protected readonly sources = SOURCES;
  protected readonly visibility = VISIBILITY;
  protected readonly invalidRange = signal(false);
  protected readonly query = signal(readAuditFilters(this.route.snapshot.queryParamMap), {
    equal: (a, b) =>
      a.page === b.page &&
      a.action === b.action &&
      a.actorId === b.actorId &&
      a.caseId === b.caseId &&
      a.from === b.from &&
      a.to === b.to &&
      a.source === b.source,
  });
  protected readonly linkParams = computed(() => auditParams(this.query()));
  protected readonly result = rxResource({
    params: () => this.query(),
    stream: ({ params }) => this.api.audit(params).pipe(tap(() => this.restoreFocus())),
  });

  constructor() {
    this.route.queryParamMap?.pipe(takeUntilDestroyed()).subscribe((params) => {
      this.query.set(readAuditFilters(params));
    });
  }

  protected filter(
    action: string,
    actorId: string,
    caseId: string,
    from: string,
    to: string,
    source: string,
  ) {
    const invalid = !!from && !!to && from > to;
    this.invalidRange.set(invalid);
    if (!invalid)
      this.apply({
        page: 1,
        action,
        actorId: actorId.trim(),
        caseId: caseId.trim(),
        from,
        to,
        source,
      });
  }

  protected page(page: number) {
    this.apply({ ...this.query(), page });
  }

  protected clearFilters() {
    this.invalidRange.set(false);
    this.apply(readAuditFilters());
  }

  protected remember(event: MouseEvent, id: string) {
    if (!event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey)
      this.navigation.auditDecision = id;
  }

  private apply(filters: ReturnType<typeof readAuditFilters>) {
    this.query.set(filters);
    if (this.route.snapshot.routeConfig) {
      void this.router.navigate([], {
        relativeTo: this.route,
        queryParams: auditParams(filters),
        replaceUrl: true,
      });
    }
  }

  private restoreFocus() {
    const id = this.navigation.auditDecision || this.route.snapshot.queryParamMap?.get('decision');
    if (!id) return;
    this.navigation.auditDecision = undefined;
    afterNextRender(
      () => {
        const host = this.host.nativeElement;
        const link = Array.from(host.querySelectorAll<HTMLElement>('[data-audit-decision]')).find(
          (element) => element.dataset['auditDecision'] === id,
        );
        (link ?? host.querySelector<HTMLElement>('#audit-results'))?.focus();
      },
      { injector: this.injector },
    );
  }
}
