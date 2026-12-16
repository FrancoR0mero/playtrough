import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { computed, inject, signal } from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup } from '@angular/forms';
import { ActivatedRoute, ParamMap, Params, Router } from '@angular/router';
import { tap } from 'rxjs';
import { environment } from '../../../environments/environment';

const dates = new Intl.DateTimeFormat('es-AR', { dateStyle: 'medium', timeZone: 'UTC' });
const earliest = '1970-01-01';
const presets = [30, 90, 365] as const;
const dayMs = 86_400_000;

interface DateRange {
  from: string;
  to: string;
}

interface ReportRange {
  from: string | null;
  to: string | null;
}

export function reportDateLabel(day: string): string {
  return dates.format(new Date(day + 'T00:00:00Z'));
}

export function reportRangeLabel(range: ReportRange): string {
  return range.from && range.to
    ? reportDateLabel(range.from) + ' al ' + reportDateLabel(range.to)
    : 'Todo el historial';
}

export function reportUrlState(onChange: (params: ParamMap) => void) {
  const route = inject(ActivatedRoute);
  const router = inject(Router);
  route.queryParamMap.pipe(takeUntilDestroyed()).subscribe(onChange);

  return (queryParams: Params) => {
    if (route.snapshot.routeConfig) {
      void router.navigate([], {
        relativeTo: route,
        queryParams,
        queryParamsHandling: 'merge',
        replaceUrl: true,
      });
    }
  };
}

function todayUtc(): string {
  return new Date().toISOString().slice(0, 10);
}

function dateError(range: DateRange, today: string): string {
  if (range.from && range.to && range.from > range.to) {
    return 'La fecha final debe ser igual o posterior a la inicial.';
  }
  for (const day of [range.from, range.to]) {
    if (
      day &&
      (day < earliest ||
        day > today ||
        !/^\d{4}-\d{2}-\d{2}$/.test(day) ||
        !Number.isFinite(Date.parse(day)) ||
        new Date(day).toISOString().slice(0, 10) !== day)
    ) {
      return 'Elegí fechas válidas entre el 1 de enero de 1970 y hoy (UTC).';
    }
  }
  if (range.from && Date.parse(range.to || today) - Date.parse(range.from) >= 366 * dayMs) {
    return 'Elegí un período de hasta 366 días.';
  }
  return '';
}

function presetRange(days: (typeof presets)[number], today: string): DateRange {
  const from = new Date(Date.parse(today) - (days - 1) * dayMs).toISOString().slice(0, 10);
  return { from, to: today };
}

export function createPeriodReport<T extends ReportRange>(
  path: string,
  failureMessage: string,
  { defaultDays = 90, allHistory = false, comparePrevious = false } = {},
) {
  const http = inject(HttpClient);
  const query = signal<DateRange>(
    { from: '', to: '' },
    {
      equal: (previous, next) => previous.from === next.from && previous.to === next.to,
    },
  );
  const filters = new FormGroup({
    from: new FormControl('', { nonNullable: true }),
    to: new FormControl('', { nonNullable: true }),
  });
  const rangeError = signal('');
  const result = signal<T | undefined>(undefined);
  const validate = (range: DateRange) => {
    const today = todayUtc();
    const error = dateError(range, today);
    if (error || !comparePrevious) return error;
    const end = Date.parse(range.to || today);
    const start = range.from
      ? Date.parse(range.from)
      : Math.max(Date.parse(earliest), end - (defaultDays - 1) * dayMs);
    return start - (end - start + dayMs) < Date.parse(earliest)
      ? 'Elegí fechas más recientes. El período anterior debe comenzar en 1970 o más adelante.'
      : '';
  };
  let urlRange: DateRange | undefined;
  const writeUrl = reportUrlState((params) => {
    const range = { from: params.get('from') ?? '', to: params.get('to') ?? '' };
    if (range.from === urlRange?.from && range.to === urlRange?.to) return;
    urlRange = range;
    filters.setValue(range);
    const error = validate(range);
    rangeError.set(error);
    query.set(error ? { from: '', to: '' } : range);
  });
  const report = rxResource({
    params: () => query(),
    stream: ({ params: { from, to } }) => {
      let params = new HttpParams();
      if (from) params = params.set('from', from);
      if (to) params = params.set('to', to);
      return http
        .get<T>(`${environment.apiUrl}${path}`, { params })
        .pipe(tap((value) => result.set(value)));
    },
  });
  const loading = report.isLoading;
  const requestError = computed(() => {
    const error = report.error();
    if (!error) return '';
    return error instanceof HttpErrorResponse && error.status === 400
      ? 'El período no está disponible. Ajustá las fechas y volvé a aplicar el filtro.'
      : failureMessage;
  });
  const activePreset = computed(() => {
    const range = query();
    if (!range.from && !range.to) return allHistory ? null : defaultDays;
    return (
      presets.find((days) => {
        const candidate = presetRange(days, todayUtc());
        return candidate.from === range.from && candidate.to === range.to;
      }) ?? null
    );
  });
  const apply = () => {
    const range = filters.getRawValue();
    const error = validate(range);
    rangeError.set(error);
    if (error) return;
    const changed = range.from !== query().from || range.to !== query().to;
    query.set(range);
    writeUrl({ from: range.from || null, to: range.to || null });
    if (!changed && requestError()) report.reload();
  };
  const clear = () => {
    filters.reset();
    apply();
  };
  const selectPreset = (days: (typeof presets)[number]) => {
    filters.setValue(presetRange(days, todayUtc()));
    apply();
  };
  return {
    path,
    filters,
    rangeError,
    result: result.asReadonly(),
    loading,
    requestError,
    reload: () => report.reload(),
    apply,
    clear,
    presets,
    activePreset,
    selectPreset,
    todayUtc,
    earliest,
  };
}

export type PeriodReportControls = ReturnType<typeof createPeriodReport<ReportRange>>;
