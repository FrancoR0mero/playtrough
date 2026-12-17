import { DatePipe, NgTemplateOutlet } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  Injector,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { ModerationAdminNav } from './moderation-admin-nav';
import {
  ModerationApi,
  ModerationPolicyParameters,
  ModerationPolicySettings,
  ModerationThreshold,
} from './moderation-api';

interface PolicyChange {
  label: string;
  before: string;
  after: string;
}

const flags = [
  { key: 'analysisEnabled', label: 'Análisis de texto' },
  { key: 'flaggedForReview', label: 'Revisión de resultados marcados' },
  { key: 'automaticHideEnabled', label: 'Ocultamiento automático' },
] as const;
const signalCategories = [
  'harassment',
  'harassment/threatening',
  'hate',
  'hate/threatening',
  'illicit',
  'illicit/violent',
  'self-harm',
  'self-harm/instructions',
  'self-harm/intent',
  'sexual',
  'sexual/minors',
  'violence',
  'violence/graphic',
];

const thresholdLabel = (value: number | null) => String(value ?? 'Sin umbral').replace('.', ',');
const validScore = (value: number | null) =>
  value === null || (Number.isFinite(value) && value >= 0 && value <= 1);

@Component({
  selector: 'app-moderation-policy',
  imports: [DatePipe, NgTemplateOutlet, ReactiveFormsModule, RouterLink, ModerationAdminNav],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './moderation-policy.html',
})
export class ModerationPolicyPage {
  private readonly api = inject(ModerationApi);
  private readonly destroy = inject(DestroyRef);
  private readonly builder = inject(FormBuilder);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly presetRules = new WeakSet<ReturnType<ModerationPolicyPage['rule']>>();
  protected readonly settings = signal<ModerationPolicySettings | null>(null);
  protected readonly busy = signal(false);
  protected readonly conflict = signal(false);
  protected readonly latest = signal<ModerationPolicySettings | null>(null);
  protected readonly publishedPolicy = computed(() => {
    const policy = (this.latest() ?? this.settings())?.current;
    if (!policy) return null;
    const rules = new Map(policy.thresholds.map((threshold) => [threshold.category, threshold]));
    const categories = [...new Set([...signalCategories, ...rules.keys()])];
    return {
      id: policy.id,
      automaticHideEnabled: policy.automaticHideEnabled,
      flaggedForReview: policy.flaggedForReview,
      rows: categories.map((category) => {
        const threshold = rules.get(category);
        return {
          category,
          reviewAt: thresholdLabel(threshold?.reviewAt ?? null),
          hideAt: thresholdLabel(threshold?.hideAt ?? null),
        };
      }),
    };
  });
  protected readonly comparison = signal<PolicyChange[]>([]);
  protected readonly preview = signal<PolicyChange[] | null>(null);
  protected readonly notice = signal<{ error: boolean; text: string } | null>(null);
  protected readonly errors = signal<{ category: string; reviewAt: string; hideAt: string }[]>([]);
  protected readonly hideError = signal('');
  protected readonly form = this.builder.nonNullable.group({
    analysisEnabled: false,
    flaggedForReview: false,
    automaticHideEnabled: false,
    thresholds: this.builder.array<ReturnType<ModerationPolicyPage['rule']>>([]),
  });
  protected readonly thresholds = this.form.controls.thresholds;
  protected readonly thresholdLimit = 32;
  private readonly draftRows = toSignal(this.thresholds.valueChanges, {
    initialValue: this.thresholds.getRawValue(),
  });
  protected readonly missingCategories = computed(() => {
    const current = new Set(this.draftRows().map((row) => row.category));
    return signalCategories.filter((category) => !current.has(category));
  });

  constructor() {
    this.form.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => {
      if (this.errors().length || this.hideError()) this.validate(this.form.getRawValue());
    });
    this.load();
  }

  protected load(compare = false) {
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
          if (compare) {
            this.latest.set(settings);
            this.comparison.set(this.changes(settings.current, this.publishableDraft()));
            this.focus('#policy-comparison');
          } else {
            this.apply(settings);
          }
        },
        error: () =>
          this.notice.set({
            error: true,
            text: 'No pudimos cargar la política vigente. Volvé a intentar.',
          }),
      });
  }

  protected useLatest(keepDraft: boolean) {
    const latest = this.latest();
    if (!latest) return;
    if (keepDraft) this.settings.set(latest);
    else this.apply(latest);
    this.conflict.set(false);
    this.latest.set(null);
    this.comparison.set([]);
    this.notice.set({
      error: false,
      text: keepDraft
        ? 'Tu borrador quedó listo para revisar sobre la versión vigente.'
        : 'Cargamos la versión vigente.',
    });
    this.focus('#policy-behavior');
  }

  protected addRule() {
    if (this.thresholds.length < this.thresholdLimit) {
      this.thresholds.push(this.rule());
      this.focus('#category-' + (this.thresholds.length - 1));
    }
  }

  protected addMissingCategories() {
    const firstIndex = this.thresholds.length;
    const categories = this.missingCategories().slice(0, this.thresholdLimit - firstIndex);
    if (!categories.length) return;
    const rows = categories.map((category) => {
      const row = this.rule({ category, reviewAt: null, hideAt: null });
      this.presetRules.add(row);
      return row;
    });
    this.thresholds.push(rows);
    this.focus('#reviewAt-' + firstIndex);
  }

  protected isPreset(row: ReturnType<ModerationPolicyPage['rule']>): boolean {
    return this.presetRules.has(row);
  }

  protected review() {
    const settings = this.settings();
    if (!settings || this.busy() || this.conflict() || this.preview()) return;
    const values = this.form.getRawValue();
    if (!this.validate(values)) {
      this.notice.set({ error: true, text: 'Revisá los campos marcados antes de publicar.' });
      this.focus('[aria-invalid="true"]');
      return;
    }
    const changes = this.changes(settings.current, this.publishableDraft(values));
    if (!changes.length) {
      this.notice.set({ error: false, text: 'La política coincide con la versión vigente.' });
      return;
    }
    this.notice.set(null);
    this.preview.set(changes);
    this.focus('#policy-preview');
  }

  protected closePreview() {
    this.preview.set(null);
    this.focus('#review-policy');
  }

  protected save() {
    const settings = this.settings();
    if (!settings || this.busy() || this.conflict() || !this.preview()) return;
    const values = this.publishableDraft();
    this.busy.set(true);
    this.api
      .publishPolicy(settings.current.id, values)
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: (updated) => {
          this.preview.set(null);
          this.apply(updated);
          this.notice.set({ error: false, text: 'Publicamos la nueva versión de la política.' });
          this.focus('#policy-title');
        },
        error: (failure: unknown) => {
          const stale = failure instanceof HttpErrorResponse && failure.status === 409;
          this.conflict.set(stale);
          this.preview.set(null);
          this.notice.set({
            error: true,
            text: stale
              ? 'Otra persona publicó una versión. Conservamos tu borrador para compararlo con la política vigente.'
              : 'No pudimos publicar la política. Conservamos tus cambios.',
          });
          this.focus(stale ? '#compare-policy' : '#review-policy');
        },
      });
  }

  private validate(values: ModerationPolicyParameters): boolean {
    const { thresholds, automaticHideEnabled } = values;
    const errors = thresholds.map(({ category, reviewAt, hideAt }, index) => ({
      category: !/^[a-z][a-z0-9/_-]{0,63}$/.test(category)
        ? 'Usá un identificador en minúsculas.'
        : thresholds.filter((rule) => rule.category === category).length > 1
          ? 'La categoría está repetida.'
          : '',
      reviewAt: !validScore(reviewAt)
        ? 'Ingresá un valor entre 0 y 1.'
        : reviewAt === null && hideAt === null && !this.isPreset(this.thresholds.at(index))
          ? 'Ingresá al menos un umbral.'
          : '',
      hideAt: !validScore(hideAt)
        ? 'Ingresá un valor entre 0 y 1.'
        : reviewAt !== null && hideAt !== null && reviewAt > hideAt
          ? 'Debe ser mayor o igual al umbral de revisión.'
          : '',
    }));
    const hideError =
      automaticHideEnabled && !thresholds.some((rule) => rule.hideAt !== null)
        ? 'Agregá un umbral de ocultamiento para usar esta opción.'
        : '';
    this.errors.set(errors.some((row) => Object.values(row).some(Boolean)) ? errors : []);
    this.hideError.set(hideError);
    return !this.errors().length && !hideError;
  }

  private publishableDraft(values = this.form.getRawValue()): ModerationPolicyParameters {
    return {
      ...values,
      thresholds: values.thresholds.filter(
        ({ reviewAt, hideAt }, index) =>
          reviewAt !== null || hideAt !== null || !this.isPreset(this.thresholds.at(index)),
      ),
    };
  }

  private changes(
    before: ModerationPolicyParameters,
    after: ModerationPolicyParameters,
  ): PolicyChange[] {
    const active = (value: boolean) => (value ? 'Activado' : 'Desactivado');
    const changes: PolicyChange[] = flags
      .filter(({ key }) => before[key] !== after[key])
      .map(({ key, label }) => ({
        label,
        before: active(before[key]),
        after: active(after[key]),
      }));
    const previousRules = new Map(before.thresholds.map((row) => [row.category, row]));
    const currentRules = new Map(after.thresholds.map((row) => [row.category, row]));
    const describe = (row?: ModerationThreshold) =>
      row
        ? 'Revisión: ' +
          thresholdLabel(row.reviewAt) +
          ' · Ocultamiento: ' +
          thresholdLabel(row.hideAt)
        : 'Sin regla';
    for (const category of new Set([...previousRules.keys(), ...currentRules.keys()])) {
      const previous = describe(previousRules.get(category));
      const current = describe(currentRules.get(category));
      if (previous !== current) changes.push({ label: category, before: previous, after: current });
    }
    return changes;
  }

  private focus(selector: string) {
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(selector)?.focus(), {
      injector: this.injector,
    });
  }

  private apply(settings: ModerationPolicySettings) {
    const { analysisEnabled, flaggedForReview, automaticHideEnabled, thresholds } =
      settings.current;
    this.errors.set([]);
    this.hideError.set('');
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
