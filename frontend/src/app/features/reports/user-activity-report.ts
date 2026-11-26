import { HttpClient, HttpParams, HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { BarController, BarElement, CategoryScale, Legend, LinearScale, Tooltip } from 'chart.js';
import type { ChartData, ChartOptions } from 'chart.js';
import { BaseChartDirective, provideCharts } from 'ng2-charts';
import { environment } from '../../../environments/environment';

interface UserActivityMonth {
  month: string;
  registrations: number;
  activeUsers: number;
}

interface UserActivityReport {
  from: string;
  to: string;
  registrations: number;
  activeUsers: number;
  months: UserActivityMonth[];
}

const months = new Intl.DateTimeFormat('es-AR', {
  month: 'short',
  year: 'numeric',
  timeZone: 'UTC',
});
const dates = new Intl.DateTimeFormat('es-AR', { dateStyle: 'medium', timeZone: 'UTC' });

@Component({
  selector: 'app-user-activity-report',
  imports: [BaseChartDirective, ReactiveFormsModule, RouterLink],
  providers: [
    provideCharts({
      registerables: [BarController, BarElement, CategoryScale, Legend, LinearScale, Tooltip],
    }),
  ],
  templateUrl: './user-activity-report.html',
  styleUrls: ['./library-report.css', './period-report.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UserActivityReportPage {
  private readonly http = inject(HttpClient);
  private readonly query = signal({ from: '', to: '' });
  protected readonly filters = new FormGroup({
    from: new FormControl('', { nonNullable: true }),
    to: new FormControl('', { nonNullable: true }),
  });
  protected readonly rangeError = signal(false);
  protected readonly report = rxResource({
    params: () => this.query(),
    stream: ({ params: { from, to } }) => {
      let params = new HttpParams();
      if (from) params = params.set('from', from);
      if (to) params = params.set('to', to);
      return this.http.get<UserActivityReport>(`${environment.apiUrl}/admin/reports/users`, {
        params,
      });
    },
  });
  protected readonly requestError = computed(() => {
    const error = this.report.error();
    return error instanceof HttpErrorResponse && error.status === 400
      ? 'Elegí un período de hasta 366 días, desde 1970 hasta hoy.'
      : 'No pudimos cargar la actividad de usuarios.';
  });
  protected readonly dayLabel = (day: string) => dates.format(new Date(`${day}T00:00:00Z`));
  protected readonly monthLabel = (day: string) => months.format(new Date(`${day}T00:00:00Z`));
  protected readonly chartData = computed<ChartData<'bar'>>(() => {
    const rows = this.report.hasValue() ? this.report.value().months : [];
    return {
      labels: rows.map((row) => this.monthLabel(row.month)),
      datasets: [
        {
          label: 'Altas de usuarios',
          data: rows.map((row) => row.registrations),
          backgroundColor: '#a78bfa',
          borderRadius: 4,
        },
        {
          label: 'Usuarios activos',
          data: rows.map((row) => row.activeUsers),
          backgroundColor: '#6ed9b0',
          borderRadius: 4,
        },
      ],
    };
  });
  protected readonly chartOptions: ChartOptions<'bar'> = {
    responsive: true,
    maintainAspectRatio: false,
    animation: false,
    scales: {
      x: { ticks: { color: '#deddef' }, grid: { display: false } },
      y: {
        beginAtZero: true,
        ticks: { color: '#bcbdd0', precision: 0 },
        grid: { color: '#ffffff14' },
      },
    },
    plugins: { legend: { labels: { color: '#deddef', boxWidth: 12 } } },
  };

  protected apply(): void {
    const range = this.filters.getRawValue();
    this.rangeError.set(Boolean(range.from && range.to && range.from > range.to));
    if (!this.rangeError()) this.query.set(range);
  }

  protected clear(): void {
    this.filters.reset();
    this.apply();
  }
}
