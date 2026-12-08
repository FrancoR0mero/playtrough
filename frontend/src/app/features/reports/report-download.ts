import { DOCUMENT } from '@angular/common';
import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  inject,
  input,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { finalize } from 'rxjs';
import { environment } from '../../../environments/environment';

type ReportFormat = 'csv' | 'pdf';
type DownloadFilters = Partial<
  Record<'status' | 'fromYear' | 'toYear' | 'from' | 'to', string | number>
>;

@Component({
  selector: 'app-report-download',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="actions">
      <button type="button" class="ui-button" [disabled]="busy()" (click)="download('csv')">
        Descargar CSV
      </button>
      <button type="button" class="ui-button" [disabled]="busy()" (click)="download('pdf')">
        Descargar PDF
      </button>
    </div>
    @if (busy()) {
      <p role="status">Preparando la descarga…</p>
    } @else if (error()) {
      <p role="alert">{{ error() }}</p>
    } @else if (downloaded()) {
      <p role="status">Descarga iniciada.</p>
    }
  `,
  styles: `
    :host {
      display: block;
      margin-block: 0.95rem 0;
    }
    .actions {
      display: flex;
      flex-wrap: wrap;
      gap: 0.55rem;
    }
    button {
      min-height: 44px;
      padding-inline: 0.75rem;
      border: 1px solid #444659;
      color: var(--text);
      font-size: 0.875rem;
    }
    button:hover:enabled {
      background: var(--surface-raised);
    }
    p {
      margin-top: 0.45rem;
      color: var(--muted);
      font-size: 0.875rem;
    }
    [role='alert'] {
      color: #fecaca;
    }
  `,
})
export class ReportDownload {
  private readonly http = inject(HttpClient);
  private readonly document = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);
  readonly path = input.required<string>();
  readonly filters = input<DownloadFilters>({});
  readonly fileName = input<string>();
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly downloaded = signal(false);

  protected download(format: ReportFormat): void {
    if (this.busy()) return;
    const path = this.path();
    let params = new HttpParams().set('format', format);
    for (const [name, value] of Object.entries(this.filters())) {
      if (value !== undefined && value !== '') params = params.set(name, value);
    }
    this.error.set('');
    this.downloaded.set(false);
    this.busy.set(true);
    this.http
      .get(`${environment.apiUrl}${path}/export`, { params, responseType: 'blob' })
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: (file) => {
          const url = URL.createObjectURL(file);
          const link = this.document.createElement('a');
          link.href = url;
          link.download = `playtrough-${this.fileName() ?? path.split('/').at(-1)}.${format}`;
          link.hidden = true;
          this.document.body.append(link);
          link.click();
          link.remove();
          setTimeout(() => URL.revokeObjectURL(url), 1000);
          this.downloaded.set(true);
        },
        error: (error: unknown) => {
          this.error.set(
            error instanceof HttpErrorResponse && error.status === 422
              ? 'El informe es demasiado grande. Reducí el alcance y volvé a intentar.'
              : 'No pudimos preparar el archivo. Volvé a intentar.',
          );
        },
      });
  }
}
