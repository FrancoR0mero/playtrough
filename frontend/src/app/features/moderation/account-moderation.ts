import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  signal,
} from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { ModerationApi } from './moderation-api';
import { APPEAL_STATES, CONTENT_TYPES, label } from './moderation-labels';
import { ModerationPager } from './moderation-pager';

@Component({
  selector: 'app-account-moderation',
  imports: [DatePipe, RouterLink, ModerationPager],
  templateUrl: './account-moderation.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AccountModerationPage {
  private readonly api = inject(ModerationApi);
  private readonly destroy = inject(DestroyRef);
  protected readonly types = CONTENT_TYPES;
  protected readonly statuses = APPEAL_STATES;
  protected readonly label = label;
  protected readonly page = signal(1);
  protected readonly editing = signal<string | null>(null);
  protected readonly unavailableDraft = signal<{ id: string; reason: string } | null>(null);
  protected readonly reason = signal('');
  protected readonly length = computed(() => Array.from(this.reason().trim()).length);
  protected readonly saving = signal(false);
  protected readonly message = signal<{ error: boolean; text: string } | null>(null);
  protected readonly result = rxResource({
    params: () => this.page(),
    stream: ({ params }) => this.api.mine(params),
  });

  protected edit(decisionId: string | null) {
    this.reason.set('');
    this.editing.set(decisionId);
  }

  protected changePage(page: number) {
    this.edit(null);
    this.page.set(page);
  }

  protected submit(decisionId: string) {
    if (this.editing() !== decisionId || this.saving() || !this.length() || this.length() > 500)
      return;
    this.saving.set(true);
    this.message.set(null);
    this.api
      .appeal(decisionId, this.reason().trim())
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.saving.set(false)),
      )
      .subscribe({
        next: () => {
          this.edit(null);
          this.message.set({ error: false, text: 'Enviamos tu solicitud a moderación.' });
          this.result.reload();
        },
        error: (error: unknown) => {
          const unavailable =
            error instanceof HttpErrorResponse && [404, 409].includes(error.status);
          this.message.set({
            error: true,
            text: unavailable
              ? 'Este ocultamiento ya no admite otra solicitud.'
              : 'No pudimos enviar tu solicitud. Intentá de nuevo.',
          });
          if (unavailable) {
            this.unavailableDraft.set({ id: decisionId, reason: this.reason() });
            this.edit(null);
            this.result.reload();
          }
        },
      });
  }
}
