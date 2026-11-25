import { DatePipe, KeyValuePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { ModerationApi } from './moderation-api';
import {
  ACTIONS,
  CASE_STATES,
  CONTENT_TYPES,
  SOURCES,
  VISIBILITY,
  label,
} from './moderation-labels';
import { ModerationPager } from './moderation-pager';

@Component({
  selector: 'app-moderation-audit',
  imports: [DatePipe, KeyValuePipe, RouterLink, ModerationPager],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './moderation-audit.html',
})
export class ModerationAuditPage {
  private readonly api = inject(ModerationApi);
  protected readonly label = label;
  protected readonly actions = ACTIONS;
  protected readonly states = CASE_STATES;
  protected readonly types = CONTENT_TYPES;
  protected readonly sources = SOURCES;
  protected readonly visibility = VISIBILITY;
  protected readonly invalidRange = signal(false);
  private readonly query = signal({
    page: 1,
    action: '',
    actorId: '',
    caseId: '',
    from: '',
    to: '',
    source: '',
  });
  protected readonly result = rxResource({
    params: () => this.query(),
    stream: ({ params }) => this.api.audit(params),
  });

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
      this.query.set({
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
    this.query.update((current) => ({ ...current, page }));
  }
}
