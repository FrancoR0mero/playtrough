import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { Decision } from './moderation-api';
import { ACTIONS } from './moderation-labels';

const consequences: Record<Decision, string> = {
  hide: 'Se ocultará la versión reportada y se avisará al autor.',
  warn: 'Se enviará una advertencia al autor.',
  dismiss: 'Se cerrará el caso y se avisará a quienes lo reportaron.',
  restore: 'El contenido volverá a mostrarse según su configuración de privacidad.',
};

export interface ConfirmDecisionData {
  action: Decision;
  caseId: string;
  contentType: string;
  initialReason: string;
  confirmExistingHide: boolean;
  appeal?: 'accept' | 'reject';
}

@Component({
  selector: 'app-confirm-decision',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './confirm-decision.html',
})
export class ConfirmDecision {
  protected readonly dialog = inject<DialogRef<string>>(DialogRef);
  private readonly data = inject<ConfirmDecisionData>(DIALOG_DATA);
  protected readonly target = this.data.contentType + ' del caso #' + this.data.caseId;
  protected readonly title =
    this.data.appeal === 'accept'
      ? 'Aceptar y restaurar'
      : this.data.appeal === 'reject'
        ? 'Rechazar solicitud'
        : this.data.confirmExistingHide
          ? ACTIONS.confirmHide
          : ACTIONS[this.data.action];
  protected readonly consequence =
    this.data.appeal === 'accept'
      ? 'Se restaurará el contenido y se avisará a su autor.'
      : this.data.appeal === 'reject'
        ? 'Se mantendrá el ocultamiento y se avisará al autor del resultado.'
        : this.data.confirmExistingHide
          ? 'La versión seguirá oculta y tu confirmación quedará registrada.'
          : consequences[this.data.action];
  protected readonly reason = signal(this.data.initialReason);
  protected readonly length = computed(() => Array.from(this.reason().trim()).length);

  protected confirm() {
    if (this.length() >= 1 && this.length() <= 500) this.dialog.close(this.reason().trim());
  }
}
