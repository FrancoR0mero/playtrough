import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { ModerationApi, ModerationPolicySettings, ModerationThreshold } from './moderation-api';

@Component({
  selector: 'app-moderation-policy',
  imports: [DatePipe, ReactiveFormsModule, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './moderation-policy.html',
})
export class ModerationPolicyPage {
  private readonly api = inject(ModerationApi);
  private readonly destroy = inject(DestroyRef);
  private readonly builder = inject(FormBuilder);
  protected readonly settings = signal<ModerationPolicySettings | null>(null);
  protected readonly busy = signal(false);
  protected readonly conflict = signal(false);
  protected readonly notice = signal<{ error: boolean; text: string } | null>(null);
  protected readonly form = this.builder.nonNullable.group({
    analysisEnabled: false,
    flaggedForReview: false,
    automaticHideEnabled: false,
    thresholds: this.builder.array<ReturnType<ModerationPolicyPage['rule']>>([]),
  });
  protected readonly thresholds = this.form.controls.thresholds;

  constructor() {
    this.load();
  }

  protected load() {
    if (this.busy()) return;
    this.busy.set(true);
    this.notice.set(null);
    this.api
      .policySettings()
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: (settings) => {
          this.apply(settings);
          this.conflict.set(false);
        },
        error: () => this.notice.set({ error: true, text: 'No pudimos cargar la política.' }),
      });
  }

  protected addRule() {
    if (this.thresholds.length < 32) this.thresholds.push(this.rule());
  }

  protected save() {
    const settings = this.settings();
    if (!settings || this.busy() || this.conflict()) return;
    const values = this.form.getRawValue();
    const error = this.validate(values.thresholds, values.automaticHideEnabled);
    if (error) {
      this.notice.set({ error: true, text: error });
      return;
    }

    this.busy.set(true);
    this.notice.set(null);
    this.api
      .publishPolicy(settings.current.id, values)
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: (updated) => {
          this.apply(updated);
          this.notice.set({ error: false, text: 'Publicamos la nueva versión de la política.' });
        },
        error: (failure: unknown) => {
          const stale = failure instanceof HttpErrorResponse && failure.status === 409;
          this.conflict.set(stale);
          this.notice.set({
            error: true,
            text: stale
              ? 'Otra persona publicó una versión. Cargá la política vigente para volver a editar.'
              : 'No pudimos publicar la política. Revisá los valores e intentá de nuevo.',
          });
        },
      });
  }

  private validate(rules: ModerationThreshold[], hide: boolean) {
    const names = rules.map((rule) => rule.category);
    if (
      names.some((name) => !/^[a-z][a-z0-9/_-]{0,63}$/.test(name)) ||
      new Set(names).size !== names.length
    )
      return 'Ingresá un identificador en minúsculas y distinto para cada categoría.';
    if (
      rules.some(
        ({ reviewAt, hideAt }) =>
          (reviewAt === null && hideAt === null) ||
          [reviewAt, hideAt].some(
            (value) => value !== null && (!Number.isFinite(value) || value < 0 || value > 1),
          ) ||
          (reviewAt !== null && hideAt !== null && reviewAt > hideAt),
      )
    )
      return 'Usá umbrales entre 0 y 1. El de ocultamiento debe ser mayor o igual al de revisión.';
    if (hide && !rules.some((rule) => rule.hideAt !== null))
      return 'Agregá un umbral de ocultamiento para activar esa opción.';
    return null;
  }

  private apply(settings: ModerationPolicySettings) {
    const { analysisEnabled, flaggedForReview, automaticHideEnabled, thresholds } =
      settings.current;
    this.form.patchValue({ analysisEnabled, flaggedForReview, automaticHideEnabled });
    this.thresholds.clear();
    thresholds.forEach((threshold) => this.thresholds.push(this.rule(threshold)));
    this.settings.set(settings);
  }

  private rule(value: ModerationThreshold = { category: '', reviewAt: null, hideAt: null }) {
    return this.builder.group({
      category: this.builder.nonNullable.control(value.category),
      reviewAt: this.builder.control<number | null>(value.reviewAt),
      hideAt: this.builder.control<number | null>(value.hideAt),
    });
  }
}
