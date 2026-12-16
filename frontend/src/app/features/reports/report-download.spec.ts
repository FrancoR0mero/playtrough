import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { ReportDownload } from './report-download';

describe('Descarga de reportes', () => {
  const exportUrl = `${environment.apiUrl}/reports/me/library/export`;
  let fixture: ComponentFixture<ReportDownload>;
  let root: HTMLElement;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    fixture = TestBed.createComponent(ReportDownload);
    fixture.componentRef.setInput('path', '/reports/me/library');
    fixture.componentRef.setInput('filters', { status: 'backlog', fromYear: 2020, toYear: 2020 });
    fixture.detectChanges();
    root = fixture.nativeElement as HTMLElement;
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
    vi.useRealTimers();
  });

  it('downloads CSV using the applied filters, reports progress and releases the object URL', () => {
    vi.useFakeTimers();
    const create = vi.fn(() => 'blob:test-report');
    const revoke = vi.fn();
    vi.stubGlobal(
      'URL',
      class extends URL {
        static override createObjectURL = create;
        static override revokeObjectURL = revoke;
      },
    );
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (
      this: HTMLAnchorElement,
    ) {
      expect(this.download).toBe('playtrough-library.csv');
      expect(this.href).toBe('blob:test-report');
    });
    const buttons = root.querySelectorAll('button');
    buttons[0].click();
    fixture.detectChanges();
    expect(root.querySelector('[role="status"]')?.textContent).toContain('Preparando');
    expect(buttons[1].disabled).toBe(true);
    const request = http.expectOne(
      `${exportUrl}?format=csv&status=backlog&fromYear=2020&toYear=2020`,
    );
    expect(request.request.responseType).toBe('blob');
    const file = new Blob(['Valor\n1']);
    request.flush(file);
    fixture.detectChanges();
    expect(create).toHaveBeenCalledWith(file);
    expect(click).toHaveBeenCalledOnce();
    expect(root.querySelector('[role="status"]')?.textContent).toContain('Descarga iniciada');
    expect(buttons[1].disabled).toBe(false);
    vi.advanceTimersByTime(1000);
    expect(revoke).toHaveBeenCalledWith('blob:test-report');
  });

  it('sends PDF with explicit report dates and allows retry after a size error', () => {
    fixture.componentRef.setInput('path', '/admin/reports/users');
    fixture.componentRef.setInput('filters', { from: '2026-01-01', to: '2026-02-01' });
    fixture.detectChanges();
    const pdf = root.querySelectorAll('button')[1];
    pdf.click();
    const url = `${environment.apiUrl}/admin/reports/users/export?format=pdf&from=2026-01-01&to=2026-02-01`;
    http.expectOne(url).flush(new Blob(), { status: 422, statusText: 'Unprocessable Content' });
    fixture.detectChanges();
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('demasiado grande');
    expect(pdf.disabled).toBe(false);
    pdf.click();
    http.expectOne(url).flush(new Blob(), { status: 500, statusText: 'Internal Server Error' });
    fixture.detectChanges();
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('No pudimos');
  });
});
