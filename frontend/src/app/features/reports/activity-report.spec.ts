import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Directive, input } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { BaseChartDirective } from 'ng2-charts';
import { environment } from '../../../environments/environment';
import { ActivityReportPage } from './activity-report';

// Keep the chart bindings while replacing canvas rendering in jsdom.
// eslint-disable-next-line @angular-eslint/directive-selector
@Directive({ selector: 'canvas[baseChart]' })
class ChartStub {
  readonly type = input();
  readonly data = input();
  readonly options = input();
}

describe('Actividad mensual y rachas', () => {
  const url = `${environment.apiUrl}/reports/me/activity`;
  const sample = {
    from: '2025-12-30',
    to: '2026-01-03',
    activeDays: 4,
    endingStreak: 1,
    longestStreak: 3,
    months: [
      { month: '2025-12-01', libraryChanges: 1, reviewsPublished: 1 },
      { month: '2026-01-01', libraryChanges: 2, reviewsPublished: 1 },
    ],
  };
  let fixture: ComponentFixture<ActivityReportPage>;
  let http: HttpTestingController;
  let root: HTMLElement;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).overrideComponent(ActivityReportPage, {
      remove: { imports: [BaseChartDirective] },
      add: { imports: [ChartStub] },
    });
    fixture = TestBed.createComponent(ActivityReportPage);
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

  it('shows the range, both series in the table and streaks at the end of the selected range', async () => {
    expect(root.textContent).toContain('Cargando actividad');
    http.expectOne(url).flush(sample);
    await fixture.whenStable();
    render();
    expect(root.textContent).toContain('Racha al cierre');
    expect([...root.querySelectorAll('dd')].map((node) => node.textContent?.trim())).toEqual([
      '4',
      '1 día',
      '3 días',
    ]);
    expect(root.querySelector('canvas')?.getAttribute('aria-hidden')).toBe('true');
    expect([...root.querySelectorAll('tbody td')].map((node) => node.textContent?.trim())).toEqual([
      '1',
      '1',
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
      activeDays: 0,
      endingStreak: 0,
      longestStreak: 0,
      months: [{ month: '2026-01-01', libraryChanges: 0, reviewsPublished: 0 }],
    });
    await fixture.whenStable();
    render();
    expect(root.textContent).toContain('No se registró actividad');
    expect(root.querySelector('canvas')).toBeNull();
    expect([...root.querySelectorAll('tbody td')].map((node) => node.textContent?.trim())).toEqual([
      '0',
      '0',
    ]);
  });

  it('keeps the last report visible and pauses export while a new period loads or fails', async () => {
    http.expectOne(url).flush(sample);
    render();
    const preset = [...root.querySelectorAll('button')].find((button) =>
      button.textContent?.includes('Últimos 30 días'),
    )!;
    preset.click();
    render();
    const request = http.expectOne(
      (candidate) => candidate.url === url && candidate.params.has('from'),
    );
    expect(preset.getAttribute('aria-pressed')).toBe('true');
    expect(root.querySelector('tbody tr')).not.toBeNull();
    expect(root.querySelector('[role="status"]')?.textContent).toContain('Seguís viendo');
    expect(root.querySelector<HTMLButtonElement>('app-report-download button')?.disabled).toBe(
      true,
    );

    request.flush(null, { status: 500, statusText: 'Error' });
    await fixture.whenStable();
    render();
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('Seguís viendo');
    expect(root.querySelector('tbody tr')).not.toBeNull();
    expect(root.querySelector<HTMLButtonElement>('app-report-download button')?.disabled).toBe(
      true,
    );
    [...root.querySelectorAll('button')]
      .find((button) => button.textContent?.trim() === 'Reintentar')!
      .click();
    render();
    http.expectOne(request.request.urlWithParams).flush(sample);
    await fixture.whenStable();
    render();
    expect(root.querySelector<HTMLButtonElement>('app-report-download button')?.disabled).toBe(
      false,
    );
  });
});
