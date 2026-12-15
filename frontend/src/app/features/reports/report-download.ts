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
    <details>
      <summary>Exportar</summary>
      @if (scope()) {
        <p>Alcance · {{ scope() }}</p>
      }
      @if (note()) {
        <p>{{ note() }}</p>
      }
      @if (paused()) {
        <p>La exportación estará disponible al cargar el filtro aplicado.</p>
      }
      <div class="actions">
        <button
          type="button"
          class="ui-button"
          [disabled]="busy() || paused()"
          (click)="download('csv')"
        >
          Descargar CSV
        </button>
        <button
          type="button"
          class="ui-button"
          [disabled]="busy() || paused()"
          (click)="download('pdf')"
        >
          Descargar PDF
        </button>
      </div>
    </details>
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
    details {
      max-width: 48ch;
      padding-inline: 0.75rem;
      border: 1px solid var(--line);
      border-radius: 8px;
      background: var(--surface);
    }
    summary {
      min-height: 44px;
      padding-block: 0.7rem;
      color: var(--text);
      font-size: 0.875rem;
      cursor: pointer;
    }
    .actions {
      display: flex;
      flex-wrap: wrap;
      gap: 0.55rem;
      margin-block: 0.65rem;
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
  readonly scope = input('');
  readonly note = input('');
  readonly paused = input(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly downloaded = signal(false);

  protected download(format: ReportFormat): void {
    if (this.busy() || this.paused()) return;
    const path = this.path();
    const filters = this.filters();
    const suffix = filters.from && filters.to ? `-${filters.from}_${filters.to}` : '';
    const fileName = `playtrough-${this.fileName() ?? path.split('/').at(-1)}${suffix}.${format}`;
    let params = new HttpParams().set('format', format);
    for (const [name, value] of Object.entries(filters)) {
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
          link.download = fileName;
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
