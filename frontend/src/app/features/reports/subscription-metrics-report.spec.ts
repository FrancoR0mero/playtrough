import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Directive, input } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { BaseChartDirective } from 'ng2-charts';
import { environment } from '../../../environments/environment';
import { SubscriptionMetricsReportPage } from './subscription-metrics-report';

// Keep the chart bindings while replacing canvas rendering in jsdom.
// eslint-disable-next-line @angular-eslint/directive-selector
@Directive({ selector: 'canvas[baseChart]' })
class ChartStub {
  readonly type = input();
  readonly data = input();
  readonly options = input();
}

describe('Métricas de suscripciones', () => {
  const url = `${environment.apiUrl}/admin/reports/subscriptions`;
  const sample = {
    from: '2026-01-01',
    to: '2026-01-31',
    asOf: '2026-01-31T23:59:59.999999Z',
    activeSubscriptions: 3,
    activations: 4,
    accessLosses: 2,
    byCurrency: [
      { currency: 'ARS', gross: 17000, refunds: 250.25, estimatedRevenue: 16749.75 },
      { currency: 'USD', gross: 0, refunds: 2, estimatedRevenue: -2 },
    ],
  };
  let fixture: ComponentFixture<SubscriptionMetricsReportPage>;
  let http: HttpTestingController;
  let root: HTMLElement;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).overrideComponent(SubscriptionMetricsReportPage, {
      remove: { imports: [BaseChartDirective] },
      add: { imports: [ChartStub] },
    });
    fixture = TestBed.createComponent(SubscriptionMetricsReportPage);
    root = fixture.nativeElement as HTMLElement;
    http = TestBed.inject(HttpTestingController);
    render();
  });
  afterEach(() => http.verify());

  function render(): void {
    fixture.detectChanges();
    TestBed.tick();
    fixture.detectChanges();
  }

  it('shows the historical cutoff, access counts and one row per currency', async () => {
    expect(root.querySelector('[role="status"]')?.textContent).toContain('Cargando métricas');
    http.expectOne(url).flush(sample);
    await fixture.whenStable();
    render();
    expect(root.querySelector('canvas')?.getAttribute('aria-hidden')).toBe('true');
    expect(root.querySelector(`time[datetime="${sample.asOf}"]`)?.textContent).toContain(
      '23:59 UTC',
    );
    expect([...root.querySelectorAll('dd')].map((cell) => cell.textContent?.trim())).toEqual([
      '3',
      '4',
      '2',
    ]);
    expect(
      [...root.querySelectorAll('.currency-table tbody tr')].map((row) =>
        [...row.querySelectorAll('th,td')].map((cell) => cell.textContent?.replace(/\s/g, '')),
      ),
    ).toEqual([
      ['ARS', '$17.000,00', '$250,25', '$16.749,75'],
      ['USD', '$0,00', '$2,00', '-$2,00'],
    ]);
  });

  it('filters on the server and shows both empty states', async () => {
    http.expectOne(url).flush(sample);
    await fixture.whenStable();
    render();
    const field = root.querySelector<HTMLInputElement>('[formControlName="from"]')!;
    field.value = '2026-02-01';
    field.dispatchEvent(new Event('input'));
    root
      .querySelector('form')!
      .dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    render();
    http.expectOne(`${url}?from=2026-02-01`).flush({
      from: '2026-02-01',
      to: '2026-02-04',
      asOf: '2026-02-04T17:00:00Z',
      activeSubscriptions: 0,
      activations: 0,
      accessLosses: 0,
      byCurrency: [],
    });
    await fixture.whenStable();
    render();
    expect(root.querySelector('canvas')).toBeNull();
    expect(root.querySelector('table')).toBeNull();
    expect(root.textContent).toContain('No hubo acceso activo ni cambios de acceso');
    expect(root.textContent).toContain('No hubo cobros ni devoluciones');
  });
});
