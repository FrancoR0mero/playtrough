import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Directive, input } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { BaseChartDirective } from 'ng2-charts';
import { environment } from '../../../environments/environment';
import { ModerationMetricsReportPage } from './moderation-metrics-report';

// Keep the chart bindings while replacing canvas rendering in jsdom.
// eslint-disable-next-line @angular-eslint/directive-selector
@Directive({ selector: 'canvas[baseChart]' })
class ChartStub {
  readonly type = input();
  readonly data = input();
  readonly options = input();
}

describe('Métricas de moderación', () => {
  const url = `${environment.apiUrl}/admin/reports/moderation`;
  const sample = {
    from: '2026-02-01',
    to: '2026-02-02',
    totalCases: 7,
    byStatus: [
      { status: 'open', count: 2 },
      { status: 'inReview', count: 1 },
      { status: 'resolved', count: 3 },
      { status: 'dismissed', count: 1 },
    ],
    casesWithFirstClosure: 4,
    averageResolutionHours: 3.25,
    aiAssistedCases: 4,
    reviewedAutomaticHides: 2,
    reversedAutomaticHides: 1,
    automaticHideBreakdown: [
      {
        model: 'modelo-ejemplo',
        policyVersionId: 2,
        category: 'harassment',
        reviewed: 2,
        reversed: 1,
      },
      { model: null, policyVersionId: null, category: null, reviewed: 0, reversed: 0 },
    ],
  };
  let fixture: ComponentFixture<ModerationMetricsReportPage>;
  let http: HttpTestingController;
  let root: HTMLElement;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).overrideComponent(ModerationMetricsReportPage, {
      remove: { imports: [BaseChartDirective] },
      add: { imports: [ChartStub] },
    });
    fixture = TestBed.createComponent(ModerationMetricsReportPage);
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

  it('shows chart counts, units, and the denominator for each metric', async () => {
    expect(root.textContent).toContain('Cargando métricas');
    http.expectOne(url).flush(sample);
    await fixture.whenStable();
    render();
    expect(root.querySelector('canvas')?.getAttribute('aria-hidden')).toBe('true');
    expect(root.querySelector('time')?.getAttribute('datetime')).toBe('2026-02-01');
    expect(
      [...root.querySelectorAll('details tbody td')].map((cell) => cell.textContent?.trim()),
    ).toEqual(['2', '1', '3', '1']);
    expect(root.querySelector('tfoot td')?.textContent).toContain('7');
    expect(root.textContent).toContain('3,25 h');
    expect(root.textContent).toContain('4 de 7 casos cerrados al menos una vez');
    expect(root.textContent).toContain('57,1');
    expect(root.textContent).toContain('1 de 2 ocultamientos automáticos revisados');
  });

  it('shows reversal counts and rates by model, policy and triggering category', async () => {
    http.expectOne(url).flush(sample);
    await fixture.whenStable();
    render();
    const breakdown = root.querySelector('[aria-labelledby="moderation-reversals-title"]')!;
    const rows = [...breakdown.querySelectorAll('tbody tr')].map((row) =>
      [...row.children].map((cell) => cell.textContent?.trim()),
    );
    expect(rows).toEqual([
      ['harassment', '2', '1', '50%', 'modelo-ejemplo', '2'],
      ['Sin registro', '0', '0', 'Sin datos', 'Sin registro', 'Sin registro'],
    ]);
    expect(breakdown.textContent).toContain('Esa muestra');
  });

  it('retries the selected period and displays missing denominators as empty states', async () => {
    http.expectOne(url).flush(sample);
    await fixture.whenStable();
    render();
    for (const name of ['from', 'to']) {
      const input = root.querySelector<HTMLInputElement>(`[formControlName="${name}"]`)!;
      input.value = '2026-02-04';
      input.dispatchEvent(new Event('input'));
    }
    root
      .querySelector('form')!
      .dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    render();
    const filtered = `${url}?from=2026-02-04&to=2026-02-04`;
    http.expectOne(filtered).flush({}, { status: 500, statusText: 'Internal Server Error' });
    await fixture.whenStable();
    render();
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('No pudimos cargar');
    const retry = [...root.querySelectorAll('button')].find(
      (button) => button.textContent?.trim() === 'Reintentar',
    )!;
    retry.click();
    render();
    http.expectOne(filtered).flush({
      from: '2026-02-04',
      to: '2026-02-04',
      totalCases: 0,
      byStatus: sample.byStatus.map((row) => ({ ...row, count: 0 })),
      casesWithFirstClosure: 0,
      averageResolutionHours: null,
      aiAssistedCases: 0,
      reviewedAutomaticHides: 0,
      reversedAutomaticHides: 0,
      automaticHideBreakdown: [],
    });
    await fixture.whenStable();
    render();
    expect(root.querySelector('[role="status"]')?.textContent).toContain('No se crearon casos');
    expect(root.querySelector('canvas')).toBeNull();
    expect(root.textContent).toContain('Sin casos cerrados');
    expect(root.textContent).toContain('Sin ocultamientos automáticos revisados');
    expect(root.textContent).toContain(
      'Sin ocultamientos automáticos en los casos de este período.',
    );
  });
});
