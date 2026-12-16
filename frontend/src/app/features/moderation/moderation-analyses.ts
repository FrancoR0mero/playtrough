import { DatePipe, KeyValuePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { ModerationAnalysisJob, ModerationApi } from './moderation-api';
import { ANALYSIS_STATES, CONTENT_TYPES, RECOMMENDATIONS, label } from './moderation-labels';
import { ModerationAdminNav } from './moderation-admin-nav';
import { ModerationPager } from './moderation-pager';

@Component({
  selector: 'app-moderation-analyses',
  imports: [DatePipe, KeyValuePipe, RouterLink, ModerationPager, ModerationAdminNav],
  templateUrl: './moderation-analyses.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ModerationAnalysesPage {
  private readonly api = inject(ModerationApi);
  private readonly destroy = inject(DestroyRef);
  protected readonly states = ANALYSIS_STATES;
  protected readonly types = CONTENT_TYPES;
  protected readonly recommendations = RECOMMENDATIONS;
  protected readonly label = label;
  protected readonly query = signal({ page: 1, status: '' });
  protected readonly requeuing = signal<string | null>(null);
  protected readonly notice = signal<{ jobId: string; error: boolean; text: string } | null>(null);
  protected readonly result = rxResource({
    params: this.query,
    stream: ({ params }) => this.api.listAnalyses(params.page, params.status),
  });

  protected filter(status: string) {
    this.notice.set(null);
    this.query.set({ page: 1, status });
  }

  protected changePage(page: number) {
    this.notice.set(null);
    this.query.update((query) => ({ ...query, page }));
  }

  protected requeue(job: ModerationAnalysisJob) {
    if (job.status !== 'failed' || this.requeuing() || this.result.isLoading()) return;
    this.requeuing.set(job.id);
    this.notice.set(null);
    this.api
      .requeueAnalysis(job.id)
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.requeuing.set(null)),
      )
      .subscribe({
        next: () => {
          this.notice.set({ jobId: job.id, error: false, text: 'El análisis volvió a la cola.' });
          const { page, status } = this.query();
          if (status === 'failed' && page > 1 && this.result.value()?.items.length === 1)
            this.query.set({ page: page - 1, status });
          else this.result.reload();
        },
        error: (failure: unknown) => {
          const refresh =
            failure instanceof HttpErrorResponse && [404, 409].includes(failure.status);
          this.notice.set({
            jobId: job.id,
            error: true,
            text:
              refresh && failure.error?.title
                ? failure.error.title
                : 'No pudimos reencolar el análisis. Intentá de nuevo.',
          });
          if (refresh) this.result.reload();
        },
      });
  }

  protected hasRow(id: string): boolean {
    return this.result.hasValue() && this.result.value().items.some((item) => item.id === id);
  }

  protected failureLabel(failure: string) {
    return FAILURE_LABELS[failure] ?? 'Fallo del análisis';
  }
}

const FAILURE_LABELS: Record<string, string> = {
  RateLimited: 'Límite de solicitudes',
  Timeout: 'Tiempo de espera agotado',
  Temporary: 'Servicio temporalmente inaccesible',
  Rejected: 'Solicitud rechazada por el proveedor',
  InvalidInput: 'Entrada inválida',
  InvalidResponse: 'Respuesta inválida',
  Disabled: 'Proveedor deshabilitado',
  InvalidPolicy: 'Política inválida',
  LeaseExpired: 'Reserva de procesamiento vencida',
};
