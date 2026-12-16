import { DIALOG_DATA, Dialog, DialogRef } from '@angular/cdk/dialog';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  Injector,
  inject,
  input,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { finalize } from 'rxjs';
import { environment } from '../../../environments/environment';

const labels = {
  review: 'Reportar reseña',
  comment: 'Reportar comentario',
  message: 'Reportar mensaje',
  profile: 'Reportar perfil',
} as const;
type ContentType = keyof typeof labels;
interface ReportTarget {
  contentType: ContentType;
  targetId: string;
}

@Component({
  selector: 'app-report-content-dialog',
  templateUrl: './report-content.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReportContentDialog {
  private readonly target = inject<ReportTarget>(DIALOG_DATA);
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly dialog = inject<DialogRef<void>>(DialogRef);
  protected readonly title = labels[this.target.contentType];
  protected readonly reason = signal('');
  protected readonly busy = signal(false);
  protected readonly sent = signal(false);
  protected readonly error = signal('');

  protected send(): void {
    if (this.busy() || this.sent() || !this.reason()) return;
    this.error.set('');
    this.busy.set(true);
    this.http
      .post(`${environment.apiUrl}/reports`, { ...this.target, reason: this.reason() })
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: () => this.sent.set(true),
        error: (response: HttpErrorResponse) =>
          this.error.set(
            response.status === 404
              ? 'Este contenido ya no está disponible para reportar.'
              : response.status === 429
                ? 'Alcanzaste el límite de reportes. Volvé a intentarlo más tarde.'
                : 'No pudimos enviar el reporte. Volvé a intentarlo.',
          ),
      });
  }
}

@Component({
  selector: 'app-report-content',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <button
      type="button"
      [attr.aria-label]="label()"
      class="min-h-11 rounded px-2 text-sm text-slate-300 underline hover:text-white focus-visible:outline-2 focus-visible:outline-accent"
      (click)="open()"
    >
      Reportar
    </button>
  `,
})
export class ReportContentComponent {
  readonly contentType = input.required<ContentType>();
  readonly targetId = input.required<string | number>();
  private readonly injector = inject(Injector);
  protected label() {
    return labels[this.contentType()];
  }
  protected open(): void {
    this.injector.get(Dialog).open<void, ReportTarget>(ReportContentDialog, {
      data: { contentType: this.contentType(), targetId: String(this.targetId()) },
      ariaLabelledBy: 'report-content-title',
      width: 'min(28rem, calc(100vw - 2rem))',
    });
  }
}
