import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Directive, input } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { BaseChartDirective } from 'ng2-charts';
import { environment } from '../../../environments/environment';
import { ActivityComparison } from './activity-comparison';

// Keep chart input bindings without drawing to a canvas in jsdom.
// eslint-disable-next-line @angular-eslint/directive-selector
@Directive({ selector: 'canvas[baseChart]' })
class ChartStub {
  readonly type = input();
  readonly data = input();
  readonly options = input();
}

describe('Comparación de períodos', () => {
  const url = `${environment.apiUrl}/reports/me/activity/comparison?from=2026-02-01&to=2026-02-03`;
  const sample = {
    current: {
      from: '2026-02-01',
      to: '2026-02-03',
      activeDays: 2,
      libraryChanges: 4,
      reviewsPublished: 1,
      endingStreak: 2,
      longestStreak: 2,
    },
    previous: {
      from: '2026-01-29',
      to: '2026-01-31',
      activeDays: 1,
      libraryChanges: 1,
      reviewsPublished: 0,
      endingStreak: 0,
      longestStreak: 1,
    },
    accessEndsAt: '2026-02-04T12:10:00Z',
    checkedAt: '2026-02-04T12:00:00Z',
  };
  let fixture: ComponentFixture<ActivityComparison>;
  let http: HttpTestingController;
  let root: HTMLElement;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).overrideComponent(ActivityComparison, {
      remove: { imports: [BaseChartDirective] },
      add: { imports: [ChartStub] },
    });
    fixture = TestBed.createComponent(ActivityComparison);
    fixture.componentRef.setInput('from', '2026-02-01');
    fixture.componentRef.setInput('to', '2026-02-03');
    http = TestBed.inject(HttpTestingController);
    root = fixture.nativeElement as HTMLElement;
    render();
  });

  afterEach(() => {
    http.verify();
    fixture.destroy();
    vi.restoreAllMocks();
  });

  function render(): void {
    fixture.detectChanges();
    TestBed.tick();
    fixture.detectChanges();
  }

  it('loads only on request and shows the Premium plans link for a denied benefit', async () => {
    http.expectNone(url);
    root.querySelector('button')!.click();
    render();
    expect(root.querySelector('[role="status"]')?.textContent).toContain('Comprobando acceso');
    http.expectOne(url).flush({}, { status: 403, statusText: 'Forbidden' });
    await fixture.whenStable();
    render();
    expect(root.querySelector('[role="status"]')?.textContent).toContain('requiere Premium');
    expect(root.querySelector('a')?.getAttribute('href')).toBe('/plans');
    expect(root.querySelector('table')).toBeNull();
    root.querySelector('button')!.click();
    render();
    http.expectOne(url).flush({}, { status: 400, statusText: 'Bad Request' });
    await fixture.whenStable();
    render();
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('1970');
  });

  it('revalidates at expiration and hides the previously loaded metrics while checking', async () => {
    const timers = vi.spyOn(globalThis, 'setTimeout');
    root.querySelector('button')!.click();
    render();
    http.expectOne(url).flush(sample);
    await fixture.whenStable();
    render();
    expect(root.querySelector('canvas')?.getAttribute('aria-hidden')).toBe('true');
    expect(root.querySelector('tbody tr')?.textContent?.replace(/\s+/g, '')).toBe(
      'Díasactivos21+1',
    );
    expect(root.querySelector('time[datetime="2026-01-29"]')).not.toBeNull();
    const callback = timers.mock.calls.find(([, delay]) => delay === 600_000)?.[0];
    expect(typeof callback).toBe('function');
    if (typeof callback === 'function') callback();
    render();
    expect(root.querySelector('table')).toBeNull();
    http.expectOne(url).flush({}, { status: 403, statusText: 'Forbidden' });
    await fixture.whenStable();
    render();
    expect(root.textContent).toContain('requiere Premium');
    window.dispatchEvent(new Event('focus'));
    render();
    http.expectOne(url).flush(sample);
    await fixture.whenStable();
    render();
    expect(root.querySelector('table')).not.toBeNull();
  });
});
