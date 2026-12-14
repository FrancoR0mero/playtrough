import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../environments/environment';
import { AuthService } from '../auth/services/auth';
import { AccountSubscriptionPage } from './account-subscription';
import { CheckoutAction } from './checkout-action';
import { PlansPage } from './plans';
import { AccountSubscription, SubscriptionPlan } from './subscriptions-api';

describe('Pantallas de suscripción', () => {
  const appearanceBenefit = { key: 'premiumAppearance', value: 1, isAvailable: true };
  const premium: SubscriptionPlan = {
    code: 'premium',
    version: 2,
    price: 8500,
    currency: 'ARS',
    interval: 'month',
    benefits: [
      { key: 'recommendationsUnlimited', value: 1, isAvailable: false },
      appearanceBenefit,
    ],
  };
  const free: SubscriptionPlan = {
    code: 'free',
    version: 1,
    price: 0,
    currency: 'ARS',
    interval: null,
    benefits: [],
  };
  const date = '2026-12-12T15:00:00Z';
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { isAuthenticated: () => false } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('reuses a pending intent and redirects as soon as Mercado Pago returns the checkout', async () => {
    const fixture = TestBed.createComponent(CheckoutAction);
    const redirect = vi
      .spyOn(
        fixture.componentInstance as unknown as { redirectToCheckout(url: string): void },
        'redirectToCheckout',
      )
      .mockImplementation(() => undefined);
    fixture.componentRef.setInput('planVersion', 2);
    const view = render(fixture);
    const url = `${environment.apiUrl}/subscriptions`;
    const button = () => view.querySelector<HTMLButtonElement>('button')!;
    button().focus();
    button().click();
    render(fixture);
    const first = http.expectOne({ method: 'POST', url });
    expect(button().getAttribute('aria-disabled')).toBe('true');
    expect(document.activeElement).toBe(button());
    expect(first.request.body).toEqual({ planVersion: 2, idempotencyKey: expect.any(String) });
    first.flush({ status: 'pending', checkoutUrl: null }, { status: 202, statusText: 'Accepted' });
    await fixture.whenStable();
    render(fixture);
    expect(view.querySelector('[role="status"]')?.textContent).toContain('pendiente');
    expect(redirect).not.toHaveBeenCalled();
    button().click();
    render(fixture);
    const retry = http.expectOne({ method: 'POST', url });
    expect(retry.request.body).toEqual(first.request.body);
    const checkoutUrl =
      'https://www.mercadopago.com.ar/subscriptions/checkout?preapproval_id=example';
    retry.flush({ status: 'ready', checkoutUrl });
    await fixture.whenStable();
    render(fixture);
    expect(redirect).toHaveBeenCalledExactlyOnceWith(checkoutUrl);
    expect(view.querySelector('a[href^="https://"]')?.getAttribute('href')).toBe(checkoutUrl);
  });

  it('keeps the user on Playtrough when the checkout link is invalid', async () => {
    const fixture = TestBed.createComponent(CheckoutAction);
    fixture.componentRef.setInput('planVersion', 2);
    const view = render(fixture);
    view.querySelector('button')!.click();
    http.expectOne({ method: 'POST', url: `${environment.apiUrl}/subscriptions` }).flush({
      status: 'ready',
      checkoutUrl: 'https://another.example/subscriptions/checkout?preapproval_id=example',
    });
    await fixture.whenStable();
    render(fixture);
    expect(view.querySelector('[role="alert"]')?.textContent).toContain(
      'enlace de checkout inválido',
    );
    expect(view.querySelector('a')).toBeNull();
  });

  function render<T>(fixture: ComponentFixture<T>): HTMLElement {
    fixture.detectChanges();
    TestBed.tick();
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('renders the server price and hides benefits that are still unavailable', async () => {
    const fixture = TestBed.createComponent(PlansPage);
    const view = render(fixture);
    http.expectOne(`${environment.apiUrl}/plans`).flush([free, premium]);
    await fixture.whenStable();
    render(fixture);
    expect(view.textContent).toContain('Gratis');
    expect(view.textContent).toContain('8.500');
    expect(view.textContent).toContain('ARS por mes');
    expect(view.textContent).not.toContain('15 recomendaciones');
    expect(view.querySelector('table')?.textContent).toContain('Temas para el perfil');
    expect(view.querySelector('table')?.textContent).not.toContain('Sin límite diario');
    expect(view.querySelector('details')?.open).toBe(false);
    const themes = view.querySelectorAll('details [aria-label="Temas disponibles"] li');
    expect(Array.from(themes, (theme) => theme.textContent?.trim())).toEqual([
      'Clásico',
      'Nebulosa',
      'Glacial',
      'Solar',
    ]);
    expect(view.querySelector('a[href="/subscription"]')?.textContent).toContain('Iniciar sesión');
  });

  it('can retry a failed catalog request and show an empty catalog', async () => {
    const fixture = TestBed.createComponent(PlansPage);
    const view = render(fixture);
    const url = `${environment.apiUrl}/plans`;
    http.expectOne(url).flush(null, { status: 500, statusText: 'Server error' });
    await fixture.whenStable();
    render(fixture);
    expect(view.querySelector('[role="alert"]')?.textContent).toContain('No pudimos cargar');
    view.querySelector('button')!.click();
    render(fixture);
    http.expectOne(url).flush([]);
    await fixture.whenStable();
    render(fixture);
    expect(view.textContent).toContain('Todavía no hay planes disponibles');
  });

  it('checks a pending subscription again and stops when Premium is active', async () => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    const fixture = TestBed.createComponent(AccountSubscriptionPage);
    try {
      const view = render(fixture);
      const url = `${environment.apiUrl}/subscriptions/me`;
      const pending: AccountSubscription = {
        status: 'pending',
        effectivePlan: 'free',
        plan: premium,
        nextRenewalAt: null,
        accessEndsAt: null,
      };
      http.expectOne(url).flush(pending);
      await fixture.whenStable();
      render(fixture);
      expect(view.textContent).toContain('Pendiente de confirmación');

      await vi.advanceTimersByTimeAsync(15_000);
      render(fixture);
      http.expectOne(url).flush({
        ...pending,
        status: 'active',
        effectivePlan: 'premium',
        accessEndsAt: date,
      });
      await fixture.whenStable();
      render(fixture);
      expect(view.textContent).toContain('Activa');
      expect(view.textContent).not.toContain('Pendiente de confirmación');

      await vi.advanceTimersByTimeAsync(15_000);
      render(fixture);
      http.expectNone(url);
    } finally {
      fixture.destroy();
      vi.useRealTimers();
    }
  });

  it('waits for confirmed cancellation and keeps the paid access date', async () => {
    const fixture = TestBed.createComponent(AccountSubscriptionPage);
    const view = render(fixture);
    const url = `${environment.apiUrl}/subscriptions/me`;
    const active: AccountSubscription = {
      status: 'active',
      effectivePlan: 'premium',
      plan: premium,
      nextRenewalAt: date,
      accessEndsAt: date,
      canCancel: true,
    };
    const button = (label: string) =>
      [...view.querySelectorAll('button')].find((item) => item.textContent?.trim() === label)!;
    http.expectOne(url).flush(active);
    await fixture.whenStable();
    render(fixture);
    button('Cancelar renovación').click();
    render(fixture);
    http.expectNone(`${url}/cancel`);
    expect(document.activeElement).toBe(button('Conservar renovación'));
    expect(view.querySelectorAll('time')[1]?.dateTime).toBe(date);
    const confirm = button('Confirmar cancelación');
    confirm.focus();
    confirm.click();
    confirm.click();
    render(fixture);
    http
      .expectOne({ method: 'POST', url: `${url}/cancel` })
      .flush({ status: 'pending' }, { status: 202, statusText: 'Accepted' });
    render(fixture);
    http.expectOne(url).flush({ ...active, canCancel: false, cancellationStatus: 'pending' });
    await fixture.whenStable();
    render(fixture);
    expect(view.textContent).toContain('Cancelación pendiente de confirmación');
    expect(view.textContent).toContain('Próxima renovación');

    button('Actualizar estado').click();
    render(fixture);
    http.expectOne(url).flush({
      ...active,
      status: 'canceled',
      nextRenewalAt: null,
      canCancel: false,
      cancellationStatus: 'confirmed',
    });
    await fixture.whenStable();
    render(fixture);
    expect(view.textContent).toContain('Renovación cancelada');
    expect(view.textContent).toContain('Fin del acceso');
    expect(view.querySelector('time')?.dateTime).toBe(date);
  });

  it('keeps the confirmed plan and renewal date when a foreground refresh fails', async () => {
    const fixture = TestBed.createComponent(AccountSubscriptionPage);
    const view = render(fixture);
    const url = `${environment.apiUrl}/subscriptions/me`;
    http.expectOne(url).flush({
      status: 'active',
      effectivePlan: 'premium',
      plan: premium,
      nextRenewalAt: date,
      accessEndsAt: date,
    });
    await fixture.whenStable();
    render(fixture);

    window.dispatchEvent(new Event('focus'));
    render(fixture);
    http.expectOne(url).flush(null, { status: 503, statusText: 'Unavailable' });
    await fixture.whenStable();
    render(fixture);
    expect(view.querySelector('[role="alert"]')?.textContent).toContain('último estado confirmado');
    expect(view.textContent).toContain('Activa');
    expect(view.querySelector('time')?.dateTime).toBe(date);
  });

  it('loads private payments on request, appends pages and resets the cursor when filtering', async () => {
    const fixture = TestBed.createComponent(AccountSubscriptionPage);
    const view = render(fixture);
    const url = `${environment.apiUrl}/payments/me`;
    http.expectOne(`${environment.apiUrl}/subscriptions/me`).flush({
      status: 'none',
      effectivePlan: 'free',
      plan: null,
      nextRenewalAt: null,
      accessEndsAt: null,
      benefits: [],
    });
    await fixture.whenStable();
    render(fixture);
    http.expectNone(url);
    const panel = view.querySelector('details')!;
    panel.open = true;
    panel.dispatchEvent(new Event('toggle'));
    render(fixture);
    const refunded = {
      periodStart: date,
      amount: 12.34,
      currency: 'USD',
      status: 'refunded',
      provider: 'mercadopago',
      reference: 'first',
    };
    http.expectOne(url).flush({ items: [refunded], nextCursor: 'after-first' });
    await fixture.whenStable();
    render(fixture);
    expect(panel.textContent).toContain('12,34 USD');
    expect(panel.textContent).toContain('Reembolsado');
    expect(panel.textContent).toContain('first');

    panel.querySelector('button')!.click();
    render(fixture);
    http.expectOne(`${url}?cursor=after-first`).flush({
      items: [
        { ...refunded, amount: 8500, currency: 'ARS', status: 'approved', reference: 'second' },
      ],
      nextCursor: null,
    });
    await fixture.whenStable();
    render(fixture);
    expect(panel.querySelectorAll('li')).toHaveLength(2);
    expect(panel.textContent).toContain('8.500,00 ARS');

    const filter = panel.querySelector('select')!;
    filter.value = 'charged_back';
    filter.dispatchEvent(new Event('change'));
    render(fixture);
    http
      .expectOne(`${url}?status=charged_back`)
      .flush(null, { status: 500, statusText: 'Server error' });
    await fixture.whenStable();
    render(fixture);
    expect(panel.querySelectorAll('li')).toHaveLength(0);
    expect(panel.querySelector('[role="alert"]')?.textContent).toContain('No pudimos cargar');
    panel.querySelector('button')!.click();
    render(fixture);
    http.expectOne(`${url}?status=charged_back`).flush({ items: [], nextCursor: null });
    await fixture.whenStable();
    render(fixture);
    expect(panel.textContent).toContain('No hay pagos con este estado.');
  });

  it('refreshes effective capabilities from the server when the account regains focus', async () => {
    const fixture = TestBed.createComponent(AccountSubscriptionPage);
    const view = render(fixture);
    const url = `${environment.apiUrl}/subscriptions/me`;
    const account: AccountSubscription = {
      status: 'canceled',
      effectivePlan: 'premium',
      plan: premium,
      nextRenewalAt: null,
      accessEndsAt: date,
      benefits: [
        { key: 'recommendationsUnlimited', value: 1, isAvailable: true },
        appearanceBenefit,
      ],
    };
    http.expectOne(url).flush(account);
    await fixture.whenStable();
    render(fixture);
    expect(view.textContent).toContain('Generaciones de recomendaciones sin límite diario');
    expect(view.querySelector('a[href="/profile?edit=appearance"]')?.textContent).toContain(
      'Elegir tema',
    );

    window.dispatchEvent(new Event('focus'));
    render(fixture);
    http.expectOne(url).flush({
      ...account,
      status: 'expired',
      effectivePlan: 'free',
      benefits: [{ key: 'recommendationsPerDay', value: 5, isAvailable: true }],
    });
    await fixture.whenStable();
    render(fixture);
    expect(view.textContent).toContain('Free');
    expect(view.textContent).toContain('5 generaciones de recomendaciones por día');
    expect(view.querySelector('a[href="/profile?edit=appearance"]')).toBeNull();
  });

  it.each([
    ['none', 'free', 'Sin suscripción', null, null, null],
    ['pending', 'free', 'Pendiente de confirmación', null, null, null],
    ['active', 'premium', 'Activa', date, date, 'Próxima renovación'],
    ['pastDue', 'premium', 'Pago pendiente', null, date, 'Fin del acceso'],
    ['canceled', 'premium', 'Renovación cancelada', null, date, 'Fin del acceso'],
    ['expired', 'free', 'Vencida', null, date, 'El acceso terminó el'],
  ] as const)(
    'shows account status %s with the correct date',
    async (status, effectivePlan, label, nextRenewalAt, accessEndsAt, dateLabel) => {
      const fixture = TestBed.createComponent(AccountSubscriptionPage);
      const view = render(fixture);
      const account: AccountSubscription = {
        status,
        effectivePlan,
        nextRenewalAt,
        accessEndsAt,
        plan: status === 'none' ? null : premium,
        benefits: effectivePlan === 'premium' ? [appearanceBenefit] : [],
      };
      http.expectOne(`${environment.apiUrl}/subscriptions/me`).flush(account);
      await fixture.whenStable();
      render(fixture);
      const values = Array.from(view.querySelectorAll('dd'), (node) => node.textContent?.trim());
      expect(values.slice(0, 2)).toEqual([effectivePlan === 'free' ? 'Free' : 'Premium', label]);
      expect(!!view.querySelector('a[href="/profile?edit=appearance"]')).toBe(
        effectivePlan === 'premium',
      );
      if (dateLabel) {
        expect(view.textContent).toContain(dateLabel);
        expect(view.querySelector('time')?.dateTime).toBe(date);
        expect(view.querySelector('time')?.textContent).toContain('12/12/2026');
      } else expect(view.querySelector('time')).toBeNull();
    },
  );
});
