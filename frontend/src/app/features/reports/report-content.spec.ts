import { DialogModule } from '@angular/cdk/dialog';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { ReportContentComponent } from './report-content';

describe('Reportar contenido', () => {
  it('requires a reason, keeps the choice on error, and sends the original message ID as text', async () => {
    TestBed.configureTestingModule({
      imports: [ReportContentComponent, DialogModule],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const fixture = TestBed.createComponent(ReportContentComponent);
    fixture.componentRef.setInput('contentType', 'message');
    fixture.componentRef.setInput('targetId', '9007199254740993');
    fixture.detectChanges();
    fixture.nativeElement.querySelector('button').click();
    await fixture.whenStable();

    const dialog = document.querySelector<HTMLElement>('app-report-content-dialog')!;
    const select = dialog.querySelector('select')!;
    const submit = dialog.querySelector<HTMLButtonElement>('button[type="submit"]')!;
    const http = TestBed.inject(HttpTestingController);
    expect(submit.disabled).toBe(true);
    select.value = 'spam';
    select.dispatchEvent(new Event('change'));
    await fixture.whenStable();
    submit.click();
    const url = `${environment.apiUrl}/reports`;
    const request = http.expectOne({ method: 'POST', url });
    expect(request.request.body).toEqual({
      contentType: 'message',
      targetId: '9007199254740993',
      reason: 'spam',
    });
    request.flush({}, { status: 429, statusText: 'Too Many Requests' });
    await fixture.whenStable();
    expect(dialog.querySelector('[role="alert"]')?.textContent).toContain('límite de reportes');
    expect(select.value).toBe('spam');
    submit.click();
    http
      .expectOne({ method: 'POST', url })
      .flush({ id: '17' }, { status: 202, statusText: 'Accepted' });
    await fixture.whenStable();
    expect(dialog.querySelector('[role="status"]')?.textContent).toContain('Recibimos tu reporte');
    http.verify();
  });
});
