import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  inject,
  Injector,
  signal,
} from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { Observable, finalize } from 'rxjs';
import { ModerationAdminNav } from './moderation-admin-nav';
import { ModerationPager } from './moderation-pager';
import { ManagedSanction, SANCTION_STATES, SANCTION_TYPES, SanctionsApi } from './sanctions-api';

@Component({
  selector: 'app-manage-sanctions',
  imports: [DatePipe, RouterLink, ModerationPager, ModerationAdminNav],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './manage-sanctions.html',
})
export class ManageSanctionsPage {
  private readonly api = inject(SanctionsApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  protected readonly filters = signal({ page: 1, username: '' });
  protected readonly kind = signal('warning');
  protected readonly issueOpen = signal(false);
  protected readonly issueReasonLength = signal(0);
  protected readonly reviewReasonLength = signal(0);
  protected readonly preview = signal<{
    username: string;
    reason: string;
    kind: 'warning' | 'suspension';
    hours: number | null;
    estimatedEnd: Date | null;
  } | null>(null);
  protected readonly reviewing = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly message = signal<{ error: boolean; text: string } | null>(null);
  protected readonly states = SANCTION_STATES;
  protected readonly types = SANCTION_TYPES;
  protected readonly result = rxResource({
    params: () => this.filters(),
    stream: ({ params }) => this.api.list(params.page, params.username),
  });

  protected openIssue() {
    this.kind.set('warning');
    this.issueReasonLength.set(0);
    this.message.set(null);
    this.issueOpen.set(true);
    this.focus('#sanction-username');
  }

  protected closeIssue() {
    this.preview.set(null);
    this.issueOpen.set(false);
    this.focus('#create-sanction');
  }

  protected updateLength(value: string, review = false) {
    (review ? this.reviewReasonLength : this.issueReasonLength).set(
      Array.from(value.trim()).length,
    );
  }

  protected prepare(username: string, reason: string, hours: string) {
    if (this.busy()) return;
    const kind = this.kind() === 'suspension' ? 'suspension' : 'warning';
    const duration = kind === 'suspension' ? Number(hours) : null;
    if (!username.trim()) {
      this.message.set({ error: true, text: 'Ingresá el nombre de usuario de la cuenta.' });
      this.focus('#sanction-username');
      return;
    }
    if (!this.reasonIsValid(reason)) {
      this.focus('#sanction-reason');
      return;
    }
    if (duration !== null && (!Number.isInteger(duration) || duration < 1 || duration > 720)) {
      this.message.set({
        error: true,
        text: 'Ingresá una duración entera de entre 1 y 720 horas.',
      });
      this.focus('#sanction-hours');
      return;
    }
    this.message.set(null);
    this.preview.set({
      username: username.trim(),
      reason: reason.trim(),
      kind,
      hours: duration,
      estimatedEnd: duration === null ? null : new Date(Date.now() + duration * 3_600_000),
    });
    this.focus('#sanction-preview');
  }

  protected editIssue() {
    this.preview.set(null);
    this.focus('#sanction-username');
  }

  protected issue() {
    const preview = this.preview();
    if (!preview || this.busy()) return;
    this.save(
      this.api.issue(preview.username, preview.kind, preview.reason, preview.hours),
      'La sanción quedó registrada.',
      () => this.closeIssue(),
    );
  }

  protected openReview(id: string) {
    this.reviewReasonLength.set(0);
    this.message.set(null);
    this.reviewing.set(id);
    this.focus('#sanction-review-reason');
  }

  private focus(selector: string) {
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(selector)?.focus(), {
      injector: this.injector,
    });
  }

  protected review(row: ManagedSanction, reason: string) {
    if (this.busy() || row.sanction.reviewedAt || !this.reasonIsValid(reason)) return;
    this.save(this.api.review(row.sanction.id, reason.trim()), 'La revisión quedó registrada.');
  }

  private reasonIsValid(reason: string) {
    if (reason.trim() && [...reason.trim()].length <= 500) return true;
    this.message.set({ error: true, text: 'Ingresá un motivo de hasta 500 caracteres.' });
    return false;
  }

  private save(request: Observable<unknown>, text: string, onSuccess?: () => void) {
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
          onSuccess?.();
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
