import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../environments/environment';
import { AccountSanctionsPage } from './account-sanctions';
import { ManageSanctionsPage } from './manage-sanctions';

describe('Sanciones de cuenta', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('shows the suspension and only treats the reason as plain text', async () => {
    const fixture = TestBed.createComponent(AccountSanctionsPage);
    fixture.detectChanges();
    TestBed.tick();
    http.expectOne(`${environment.apiUrl}/users/me/sanctions?page=1`).flush({
      suspension: { reason: '<strong>Motivo permitido</strong>', endsAt: '2026-11-25T16:00:00Z' },
      history: { items: [], page: 1, pageSize: 20, hasMore: false },
    });
    await fixture.whenStable();
    fixture.detectChanges();
    const view: HTMLElement = fixture.nativeElement;
    expect(view.textContent).toContain('Suspensión temporal');
    expect(view.textContent).toContain('<strong>Motivo permitido</strong>');
    expect(view.querySelector('article strong')).toBeNull();
  });

  it('asks for duration only for a suspension and posts the explicit reason', async () => {
    const fixture = TestBed.createComponent(ManageSanctionsPage);
    fixture.detectChanges();
    TestBed.tick();
    const url = `${environment.apiUrl}/admin/moderation/sanctions`;
    http
      .expectOne((req) => req.url === url && req.method === 'GET')
      .flush({ items: [], page: 1, pageSize: 20, hasMore: false });
    await fixture.whenStable();
    fixture.detectChanges();
    const view: HTMLElement = fixture.nativeElement;
    const click = (label: string) =>
      [...view.querySelectorAll('button')]
        .find((button) => button.textContent?.trim() === label)!
        .click();
    click('Nueva sanción');
    fixture.detectChanges();
    const form = view.querySelector<HTMLFormElement>('#issue-sanction')!;
    const name = form.querySelector('input:not([type])') as HTMLInputElement;
    const duration = form.querySelector<HTMLInputElement>('input[type=number]')!;
    const type = form.querySelector('select')!;
    expect(duration.disabled).toBe(true);
    type.value = 'suspension';
    type.dispatchEvent(new Event('change', { bubbles: true }));
    fixture.detectChanges();
    expect(duration.disabled).toBe(false);
    name.value = 'jugador';
    duration.value = '12';
    form.querySelector('textarea')!.value = 'Motivo';
    form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    fixture.detectChanges();
    http.expectNone({ url, method: 'POST' });
    click('Aplicar suspensión');
    const request = http.expectOne({ url, method: 'POST' });
    expect(request.request.body).toEqual({
      username: 'jugador',
      kind: 'suspension',
      reason: 'Motivo',
      hours: 12,
    });
    request.flush({}, { status: 201, statusText: 'Created' });
    fixture.detectChanges();
    TestBed.tick();
    http
      .expectOne((req) => req.url === url && req.method === 'GET')
      .flush({ items: [], page: 1, pageSize: 20, hasMore: false });
    await fixture.whenStable();
  });
});
