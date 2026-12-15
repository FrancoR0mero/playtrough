import { Dialog, DialogRef } from '@angular/cdk/dialog';
import { DatePipe, DecimalPipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { rxResource, takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Observable, finalize, map } from 'rxjs';
import { AuthService } from '../auth/services/auth';
import { ConfirmDecision, ConfirmDecisionData } from './confirm-decision';
import { Decision, ModerationApi, ModerationCaseDetail } from './moderation-api';
import {
  ACTIONS,
  APPEAL_STATES,
  ANALYSIS_STATES,
  RECOMMENDATIONS,
  SOURCES,
  CASE_STATES,
  CONTENT_TYPES,
  PRIORITIES,
  REPORT_REASONS,
  label,
} from './moderation-labels';
import {
  auditParams,
  queueParams,
  readAuditFilters,
  readQueueFilters,
} from './moderation-location';
import { ModerationPager } from './moderation-pager';

@Component({
  selector: 'app-moderation-case',
  imports: [DatePipe, DecimalPipe, RouterLink, ModerationPager],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './moderation-case.html',
})
export class ModerationCasePage {
  private readonly api = inject(ModerationApi);
  private readonly route = inject(ActivatedRoute);
  protected readonly auth = inject(AuthService);
  private readonly dialog = inject(Dialog);
  private readonly destroyRef = inject(DestroyRef);
  private readonly caseId = toSignal(
    this.route.paramMap.pipe(map((params) => params.get('id') ?? '')),
    { initialValue: this.route.snapshot.paramMap.get('id') ?? '' },
  );
  private confirmation: DialogRef<string, ConfirmDecision> | undefined;

  private readonly routeQuery = this.route.snapshot.queryParamMap;
  protected readonly auditDecision = this.auth.hasRole('Admin') ? this.routeQuery?.get('fromAudit') : null;
  protected readonly returnLocation = this.auditDecision
    ? { ...auditParams(readAuditFilters(this.routeQuery)), decision: this.auditDecision }
    : queueParams(readQueueFilters(this.routeQuery));
  protected readonly page = signal(1);
  protected readonly busy = signal(false);
  protected readonly confirming = signal(false);
  protected readonly notice = signal<{ error: boolean; text: string } | null>(null);
  private readonly draft = signal<{
    caseId: string;
    action: Decision;
    appeal?: 'accept' | 'reject';
    reason: string;
  } | null>(null);
  protected readonly states = CASE_STATES;
  protected readonly priorities = PRIORITIES;
  protected readonly types = CONTENT_TYPES;
  protected readonly reasons = REPORT_REASONS;
  protected readonly analysisStates = ANALYSIS_STATES;
  protected readonly recommendations = RECOMMENDATIONS;
  protected readonly appealStates = APPEAL_STATES;
  protected readonly sources = SOURCES;
  private readonly actions: Decision[] = ['hide', 'warn', 'dismiss'];
  private readonly automaticHideActions: Decision[] = ['hide'];
  protected readonly actionLabels = ACTIONS;
  protected readonly label = label;
  protected draftFor(item: ModerationCaseDetail) {
    const draft = this.draft();
    return draft?.caseId === item.case.id ? draft : null;
  }
  protected readonly detail = rxResource({
    params: () => ({ id: this.caseId(), page: this.page() }),
    stream: ({ params }) => this.api.detail(params.id, params.page),
  });

  constructor() {
    this.destroyRef.onDestroy(() => this.confirmation?.close());
  }

  protected ownsAssignment(item: ModerationCaseDetail) {
    return item.case.assignedModeratorId === this.auth.currentUser()?.id;
  }

  protected availableActions(item: ModerationCaseDetail): Decision[] {
    return item.hasAutomaticHide ? this.automaticHideActions : this.actions;
  }

  protected claim(item: ModerationCaseDetail) {
    if (this.busy() || this.confirming() || this.detail.isLoading()) return;
    this.send(
      this.api.claim(item.case.id, item.case.concurrencyToken),
      'El caso quedó asignado a tu cuenta.',
    );
  }

  protected canReviewAppeal(item: ModerationCaseDetail) {
    return (
      item.appeal?.status === 'pending' &&
      (item.case.status !== 'inReview' || this.ownsAssignment(item))
    );
  }

  protected openConfirmation(
    item: ModerationCaseDetail,
    action: Decision,
    appeal?: 'accept' | 'reject',
  ) {
    if (
      this.busy() ||
      this.confirming() ||
      this.detail.isLoading() ||
      (appeal ? !this.canReviewAppeal(item) : !this.ownsAssignment(item))
    )
      return;
    this.confirming.set(true);
    const draft = this.draftFor(item);
    this.confirmation = this.dialog.open<string, ConfirmDecisionData, ConfirmDecision>(
      ConfirmDecision,
      {
        data: {
          action,
          caseId: item.case.id,
          contentType: label(CONTENT_TYPES, item.case.contentType),
          confirmExistingHide: action === 'hide' && !!item.hasAutomaticHide,
          appeal,
          initialReason:
            draft && draft.action === action && draft.appeal === appeal ? draft.reason : '',
        },
        ariaLabelledBy: 'decision-title',
        ariaDescribedBy: 'decision-effect',
        ariaModal: true,
        autoFocus: '#decision-reason',
        width: 'min(30rem, calc(100vw - 2rem))',
      },
    );
    this.confirmation.closed.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((reason) => {
      this.confirmation = undefined;
      this.confirming.set(false);
      if (reason && this.caseId() === item.case.id) {
        const { id, concurrencyToken } = item.case;
        this.draft.set({ caseId: id, action, appeal, reason });
        if (appeal)
          this.send(
            this.api.reviewAppeal(id, concurrencyToken, appeal === 'accept', reason),
            'Guardamos el resultado de la solicitud.',
            id,
          );
        else
          this.send(
            this.api.resolve(id, concurrencyToken, action, reason),
            'Guardamos la decisión.',
            id,
          );
      }
    });
  }

  protected loadError(error: unknown) {
    return error instanceof HttpErrorResponse && error.status === 404
      ? 'Este caso no está disponible para tu cuenta.'
      : 'No pudimos cargar el caso.';
  }

  private send(request: Observable<unknown>, success: string, decisionCaseId?: string) {
    const caseId = this.caseId();
    this.busy.set(true);
    this.notice.set(null);
    request
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: () => {
          if (this.draft()?.caseId === decisionCaseId) this.draft.set(null);
          if (this.caseId() !== caseId) return;
          this.notice.set({ error: false, text: success });
          this.detail.reload();
        },
        error: (error: unknown) => {
          if (this.caseId() !== caseId) return;
          if (error instanceof HttpErrorResponse && error.status === 409) {
            const code = error.error?.code ?? error.error?.extensions?.code;
            const text =
              code === 'moderation_content_changed'
                ? 'El contenido cambió desde que se reportó.'
                : code === 'moderation_content_unavailable'
                  ? 'El contenido reportado ya no está disponible.'
                  : 'El caso cambió mientras lo revisabas.';
            this.notice.set({
              error: true,
              text: decisionCaseId
                ? text + ' Conservamos el motivo. Revisá el caso actualizado.'
                : text,
            });
            this.detail.reload();
            return;
          }
          this.notice.set({ error: true, text: 'No pudimos guardar el cambio. Intentá de nuevo.' });
          if (error instanceof HttpErrorResponse && [401, 403, 404].includes(error.status))
            this.detail.reload();
        },
      });
  }
}
