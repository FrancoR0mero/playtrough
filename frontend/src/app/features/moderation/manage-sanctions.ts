import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { Observable, finalize } from 'rxjs';
import { ModerationPager } from './moderation-pager';
import { ManagedSanction, SANCTION_STATES, SANCTION_TYPES, SanctionsApi } from './sanctions-api';

@Component({
  selector: 'app-manage-sanctions',
  imports: [DatePipe, RouterLink, ModerationPager],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './manage-sanctions.html',
})
export class ManageSanctionsPage {
  private readonly api = inject(SanctionsApi);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly filters = signal({ page: 1, username: '' });
  protected readonly kind = signal('warning');
  protected readonly reviewing = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly message = signal<{ error: boolean; text: string } | null>(null);
  protected readonly states = SANCTION_STATES;
  protected readonly types = SANCTION_TYPES;
  protected readonly result = rxResource({
    params: () => this.filters(),
    stream: ({ params }) => this.api.list(params.page, params.username),
  });

  protected issue(username: string, reason: string, hours: string) {
    if (this.busy()) return;
    const duration = this.kind() === 'suspension' ? Number(hours) : null;
    if (
      !username.trim() ||
      !this.reasonIsValid(reason) ||
      (duration !== null && (!Number.isInteger(duration) || duration < 1 || duration > 720))
    )
      return;
    this.save(
      this.api.issue(username.trim(), this.kind(), reason.trim(), duration),
      'La sanción quedó registrada.',
    );
  }

  protected review(row: ManagedSanction, reason: string) {
    if (this.busy() || !this.reasonIsValid(reason)) return;
    this.save(this.api.review(row.sanction.id, reason.trim()), 'La revisión quedó registrada.');
  }

  private reasonIsValid(reason: string) {
    if (reason.trim() && [...reason.trim()].length <= 500) return true;
    this.message.set({ error: true, text: 'Ingresá un motivo de hasta 500 caracteres.' });
    return false;
  }

  private save(request: Observable<unknown>, text: string) {
    this.busy.set(true);
    this.message.set(null);
    request
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: () => {
          this.reviewing.set(null);
          this.message.set({ error: false, text });
          this.result.reload();
        },
        error: (error: unknown) => {
          this.message.set({
            error: true,
            text:
              error instanceof HttpErrorResponse && typeof error.error?.title === 'string'
                ? error.error.title
                : 'No pudimos guardar el cambio. Intentá de nuevo.',
          });
          if (error instanceof HttpErrorResponse && error.status === 409) this.result.reload();
        },
      });
  }
}
