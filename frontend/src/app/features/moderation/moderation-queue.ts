import { DatePipe, KeyValuePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { AuthService } from '../auth/services/auth';
import { ModerationApi } from './moderation-api';
import { CASE_STATES, CONTENT_TYPES, PRIORITIES, SOURCES, label } from './moderation-labels';
import { ModerationPager } from './moderation-pager';

@Component({
  selector: 'app-moderation-queue',
  imports: [DatePipe, KeyValuePipe, RouterLink, ModerationPager],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './moderation-queue.html',
})
export class ModerationQueuePage {
  private readonly api = inject(ModerationApi);
  protected readonly auth = inject(AuthService);
  protected readonly states = CASE_STATES;
  protected readonly types = CONTENT_TYPES;
  protected readonly priorities = PRIORITIES;
  protected readonly sources = SOURCES;
  protected readonly label = label;
  protected readonly query = signal({
    page: 1,
    status: '',
    priority: '',
    contentType: '',
    source: '',
    appealsOnly: '',
  });
  protected readonly result = rxResource({
    params: () => this.query(),
    stream: ({ params }) => this.api.list(params),
  });

  protected filter(status: string, priority: string, contentType: string, source: string) {
    const appeals = status === 'appeals';
    this.query.set({
      page: 1,
      status: appeals ? '' : status,
      priority,
      contentType,
      source,
      appealsOnly: appeals ? 'true' : '',
    });
  }

  protected page(page: number) {
    this.query.update((query) => ({ ...query, page }));
  }
}
