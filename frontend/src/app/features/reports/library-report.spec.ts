import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Directive, input } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { BaseChartDirective } from 'ng2-charts';
import { environment } from '../../../environments/environment';
import { LibraryReportPage } from './library-report';
import type { LibraryReport } from './library-report-api';

// Keep the library directive's selector so the browser can be replaced in this fixture.
// eslint-disable-next-line @angular-eslint/directive-selector
@Directive({ selector: 'canvas[baseChart]' })
class ChartStub {
  readonly type = input();
  readonly data = input();
  readonly options = input();
}

describe('Estadísticas de la biblioteca', () => {
  const endpoint = `${environment.apiUrl}/reports/me/library`;
  const sample: LibraryReport = {
    totalGames: 2,
    byStatus: [
      { status: 'backlog', count: 1 },
      { status: 'completed', count: 1 },
    ],
    byReleaseYear: [{ year: 2020, count: 1 }],
    byRating: [{ rating: 4.5, count: 1 }],
    byGenre: [
      { genre: 'Aventura', count: 2 },
      { genre: 'Acción', count: 1 },
    ],
    withoutReleaseYear: 1,
    withoutRating: 1,
    withoutGenre: 0,
  };
  let fixture: ComponentFixture<LibraryReportPage>;
  let http: HttpTestingController;
  let root: HTMLElement;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).overrideComponent(LibraryReportPage, {
      remove: { imports: [BaseChartDirective] },
      add: { imports: [ChartStub] },
    });
    fixture = TestBed.createComponent(LibraryReportPage);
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

  function click(label: string): void {
    [...root.querySelectorAll('button')]
      .find((item) => item.textContent?.trim() === label)!
      .click();
    render();
  }

  function submit(): void {
    root
      .querySelector('form')!
      .dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    render();
  }

  function year(control: string, value: string): void {
    const field = root.querySelector<HTMLInputElement>(`[formControlName="${control}"]`)!;
    field.value = value;
    field.dispatchEvent(new Event('input'));
  }

  function names(): string[] {
    return [...root.querySelectorAll<HTMLTableCellElement>('tbody th')].map((cell) =>
      cell.textContent!.trim(),
    );
  }

  it('shows each breakdown with a table and retains the library total when genres overlap', async () => {
    expect(root.querySelector('[role="status"]')?.textContent).toContain('Cargando');
    http.expectOne(endpoint).flush(sample);
    await fixture.whenStable();
    render();
    expect(root.querySelector('canvas')?.getAttribute('aria-hidden')).toBe('true');
    expect(names()).toContain('Completado');
    click('Lanzamiento');
    expect(names()).toEqual(['2020', 'Sin año']);
    click('Puntuación');
    expect(names()).toEqual(['4,5', 'Sin puntuación']);
    click('Género');
    expect(names()).toEqual(['Aventura', 'Acción']);
    expect(root.textContent).toContain('varios géneros');
    expect(root.querySelector('.report-meta strong')?.textContent).toBe('2');
    expect(root.querySelector('th[scope="col"]')?.textContent?.trim()).toBe('Género');
  });

  it('validates the interval, applies filters through the API and can reset them', async () => {
    http.expectOne(endpoint).flush(sample);
    await fixture.whenStable();
    render();
    year('fromYear', '2021');
    year('toYear', '2020');
    submit();
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('igual o posterior');
    http.expectNone((request) => request.url === endpoint);
    year('fromYear', '2020');
    const status = root.querySelector('select')!;
    status.value = 'completed';
    status.dispatchEvent(new Event('change'));
    submit();
    http
      .expectOne(`${endpoint}?status=completed&fromYear=2020&toYear=2020`)
      .flush({ ...sample, totalGames: 0 });
    await fixture.whenStable();
    render();
    expect(root.querySelector('[role="status"]')?.textContent).toContain('No hay juegos');
    click('Restablecer filtros');
    http.expectOne(endpoint).flush(sample);
    await fixture.whenStable();
    render();
    expect(root.querySelector('.report-meta strong')?.textContent).toBe('2');
  });

  it('retries a failed report request', async () => {
    http.expectOne(endpoint).flush(null, { status: 500, statusText: 'Error' });
    await fixture.whenStable();
    render();
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('No pudimos cargar');
    click('Reintentar');
    http.expectOne(endpoint).flush(sample);
    await fixture.whenStable();
    render();
    expect(root.querySelector('table')).not.toBeNull();
  });
});
