import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Directive, input } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { BaseChartDirective } from 'ng2-charts';
import { environment } from '../../../environments/environment';
import { UserActivityReportPage } from './user-activity-report';

// Keep the chart bindings while replacing canvas rendering in jsdom.
// eslint-disable-next-line @angular-eslint/directive-selector
@Directive({ selector: 'canvas[baseChart]' })
class ChartStub {
  readonly type = input();
  readonly data = input();
  readonly options = input();
}

describe('Usuarios y actividad', () => {
  const url = `${environment.apiUrl}/admin/reports/users`;
  const sample = {
    from: '2025-12-30',
    to: '2026-01-03',
    registrations: 3,
    activeUsers: 2,
    months: [
      { month: '2025-12-01', registrations: 1, activeUsers: 2 },
      { month: '2026-01-01', registrations: 2, activeUsers: 1 },
    ],
  };
  let fixture: ComponentFixture<UserActivityReportPage>;
  let http: HttpTestingController;
  let root: HTMLElement;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).overrideComponent(UserActivityReportPage, {
      remove: { imports: [BaseChartDirective] },
      add: { imports: [ChartStub] },
    });
    fixture = TestBed.createComponent(UserActivityReportPage);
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

  function setDate(name: string, value: string): void {
    const input = root.querySelector<HTMLInputElement>(`[formControlName="${name}"]`)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
  }

  it('shows the range, both monthly series and the distinct total for the selected range', async () => {
    expect(root.textContent).toContain('Cargando métricas');
    http.expectOne(url).flush(sample);
    await fixture.whenStable();
    render();
    expect(root.textContent).toContain('Usuarios activos únicos');
    expect([...root.querySelectorAll('dd')].map((node) => node.textContent?.trim())).toEqual([
      '3',
      '2',
    ]);
    expect(root.querySelector('canvas')?.getAttribute('aria-hidden')).toBe('true');
    expect([...root.querySelectorAll('tbody td')].map((node) => node.textContent?.trim())).toEqual([
      '1',
      '2',
      '2',
      '1',
    ]);
    expect(root.querySelector('time')?.getAttribute('datetime')).toBe('2025-12-30');
  });

  it('rejects inverted dates and keeps the zero counts for an empty period', async () => {
    http.expectOne(url).flush(sample);
    await fixture.whenStable();
    render();
    const submit = () => {
      root
        .querySelector('form')!
        .dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
      render();
    };
    setDate('from', '2026-01-02');
    setDate('to', '2026-01-01');
    submit();
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('posterior');
    http.expectNone((request) => request.url === url);
    setDate('from', '2026-01-01');
    submit();
    http.expectOne(`${url}?from=2026-01-01&to=2026-01-01`).flush({
      from: '2026-01-01',
      to: '2026-01-01',
      registrations: 0,
      activeUsers: 0,
      months: [{ month: '2026-01-01', registrations: 0, activeUsers: 0 }],
    });
    await fixture.whenStable();
    render();
    expect(root.textContent).toContain('No hubo altas ni usuarios activos');
    expect(root.querySelector('canvas')).toBeNull();
    expect([...root.querySelectorAll('tbody td')].map((node) => node.textContent?.trim())).toEqual([
      '0',
      '0',
    ]);
  });
});
