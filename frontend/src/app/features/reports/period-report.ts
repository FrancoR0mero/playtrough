import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup } from '@angular/forms';
import { environment } from '../../../environments/environment';

const dates = new Intl.DateTimeFormat('es-AR', { dateStyle: 'medium', timeZone: 'UTC' });

export function reportDateLabel(day: string): string {
  return dates.format(new Date(`${day}T00:00:00Z`));
}

export function createPeriodReport<T>(path: string, failureMessage: string) {
  const http = inject(HttpClient);
  const query = signal({ from: '', to: '' });
  const filters = new FormGroup({
    from: new FormControl('', { nonNullable: true }),
    to: new FormControl('', { nonNullable: true }),
  });
  const rangeError = signal(false);
  const report = rxResource({
    params: () => query(),
    stream: ({ params: { from, to } }) => {
      let params = new HttpParams();
      if (from) params = params.set('from', from);
      if (to) params = params.set('to', to);
      return http.get<T>(`${environment.apiUrl}${path}`, { params });
    },
  });
  const requestError = computed(() => {
    const error = report.error();
    return error instanceof HttpErrorResponse && error.status === 400
      ? 'Elegí un período de hasta 366 días, desde 1970 hasta hoy.'
      : failureMessage;
  });
  const apply = () => {
    const range = filters.getRawValue();
    rangeError.set(Boolean(range.from && range.to && range.from > range.to));
    if (!rangeError()) query.set(range);
  };
  const clear = () => {
    filters.reset();
    apply();
  };
  const presets = [30, 90, 365] as const;
  const selectPreset = (days: (typeof presets)[number]) => {
    const to = new Date();
    const from = new Date(to.getTime());
    from.setUTCDate(from.getUTCDate() - days + 1);
    filters.setValue({ from: from.toISOString().slice(0, 10), to: to.toISOString().slice(0, 10) });
    apply();
  };
  return { path, filters, rangeError, report, requestError, apply, clear, presets, selectPreset };
}
