import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { ModerationPager } from './moderation-pager';
import { SANCTION_STATES, SANCTION_TYPES, SanctionsApi } from './sanctions-api';

@Component({
  selector: 'app-account-sanctions',
  imports: [DatePipe, RouterLink, ModerationPager],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './account-sanctions.html',
})
export class AccountSanctionsPage {
  private readonly api = inject(SanctionsApi);
  protected readonly page = signal(1);
  protected readonly states = SANCTION_STATES;
  protected readonly types = SANCTION_TYPES;
  protected readonly result = rxResource({
    params: () => this.page(),
    stream: ({ params }) => this.api.mine(params),
  });
}
