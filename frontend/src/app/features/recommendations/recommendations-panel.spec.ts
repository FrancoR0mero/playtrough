import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { environment } from '../../../environments/environment';
import { createAuthMock, createSession } from '../auth/auth-test-helpers';
import { AuthService } from '../auth/services/auth';
import { RecommendationButton } from './recommendation-button';
import { RecommendationGeneration, RecommendationQuota } from './recommendations-api';

describe('Panel de recomendaciones', () => {
  const url = `${environment.apiUrl}/recommendations/me`;
  const used: RecommendationQuota = {
    plan: 'free',
    available: true,
    limit: 5,
    used: 1,
    remaining: 4,
    inProgress: false,
    canGenerate: true,
    resetsAt: '2026-11-28T03:00:00Z',
  };
  const generation: RecommendationGeneration = {
    id: 8,
    createdAt: '2026-11-27T13:00:00Z',
    expiresAt: '2026-11-28T13:00:00Z',
    isStale: false,
    limitedContext: false,
    items: [
      {
        gameId: 42,
        name: 'Bosque encantado',
        coverUrl: null,
        reason: 'Exploración cooperativa.',
        isHelpful: null,
      },
    ],
  };
  let fixture: ComponentFixture<RecommendationButton>;
  let http: HttpTestingController;

  beforeEach(() => {
    const auth = createAuthMock();
    auth.currentUser.set(createSession().user);
    auth.isAuthenticated.set(true);
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: AuthService, useValue: auth },
      ],
    });
    fixture = TestBed.createComponent(RecommendationButton);
    http = TestBed.inject(HttpTestingController);
    render();
  });

  afterEach(() => {
    fixture.destroy();
    http.verify();
  });

  function render(): void {
    fixture.detectChanges();
    TestBed.tick();
  }

  function actions(panel: HTMLElement, label: string): HTMLButtonElement {
    return [...panel.querySelectorAll('button')].find(
      (button) => button.textContent?.trim() === label,
    )!;
  }

  async function open(): Promise<HTMLElement> {
    const trigger = (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>(
      'button',
    )!;
    trigger.click();
    await vi.waitFor(() => {
      render();
      expect(document.querySelector('app-recommendations-panel')).not.toBeNull();
    });
    return document.querySelector<HTMLElement>('app-recommendations-panel')!;
  }

  function getState(value: RecommendationGeneration | null, quota = used): void {
    http.expectOne({ method: 'GET', url }).flush({ available: quota.available, generation: value });
    http.expectOne({ method: 'GET', url: `${url}/quota` }).flush(quota);
    render();
  }

  it('opens on the same URL and reads the stored result without generating', async () => {
    const router = TestBed.inject(Router);
    const path = router.url;
    const trigger = (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>(
      'button',
    )!;
    http.expectNone(url);
    const panel = await open();
    expect(panel.textContent).toContain('Cargando recomendaciones');
    getState({ ...generation, limitedContext: true });
    expect(panel.textContent).toContain('Bosque encantado');
    expect(panel.textContent).toContain('Exploración cooperativa.');
    expect(panel.textContent).toContain('sugerencias generales');
    expect(panel.textContent).toContain('4 de 5');
    expect(panel.textContent).toContain('Se renueva el');
    http.expectNone(`${url}/generations`);
    expect(router.url).toBe(path);
    expect(trigger.getAttribute('aria-expanded')).toBe('true');
    panel.querySelector<HTMLButtonElement>('[data-action="close-recommendations"]')!.click();
    render();
    expect(document.querySelector('app-recommendations-panel')).toBeNull();
    expect(trigger.getAttribute('aria-expanded')).toBe('false');
    expect(router.url).toBe(path);
  });

  it('submits once, retries with the same UUID and renders cached or fresh responses', async () => {
    const panel = await open();
    getState(null, { ...used, used: 0, remaining: 5 });
    const button = actions(panel, 'Generar recomendaciones');
    button.focus();
    button.click();
    button.click();
    const first = http.expectOne({ method: 'POST', url: `${url}/generations` });
    expect(first.request.body).toEqual({ operationId: expect.any(String), refresh: false });
    first.flush({ code: 'provider_timeout' }, { status: 504, statusText: 'Gateway timeout' });
    http.expectOne(`${url}/quota`).flush(used);
    render();
    expect(panel.querySelector('[role="alert"]')?.textContent).toContain('tardó demasiado');
    expect(document.activeElement).toBe(button);

    button.click();
    const retry = http.expectOne({ method: 'POST', url: `${url}/generations` });
    expect(retry.request.body).toEqual(first.request.body);
    retry.flush({ source: 'cache', generation });
    http.expectOne(`${url}/quota`).flush(used);
    render();
    expect(panel.textContent).toContain('Se reutilizó una selección guardada.');
    expect(document.activeElement).toBe(panel.querySelector('.results-title'));

    actions(panel, 'Buscar otros juegos').click();
    const refresh = http.expectOne({ method: 'POST', url: `${url}/generations` });
    expect(refresh.request.body.refresh).toBe(true);
    expect(refresh.request.body.operationId).not.toBe(first.request.body.operationId);
    refresh.flush({ source: 'generated', generation: { ...generation, id: 9 } });
    http.expectOne(`${url}/quota`).flush({ ...used, used: 2, remaining: 3 });
    render();
    expect(panel.textContent).toContain('Nuevas recomendaciones disponibles.');
    expect(panel.textContent).toContain('3 de 5');
  });

  it('shows unlimited Premium generations and keeps regeneration enabled after fifteen uses', async () => {
    const panel = await open();
    getState(generation, { ...used, plan: 'premium', used: 16, limit: null, remaining: null });
    expect(panel.textContent).toContain('Generaciones sin límite diario');
    expect(panel.textContent).not.toContain('Se renueva el');
    expect(actions(panel, 'Buscar otros juegos').getAttribute('aria-disabled')).toBe('false');
  });

  it('restores saved feedback, supports clearing it and preserves it if the next save fails', async () => {
    const panel = await open();
    getState({ ...generation, items: [{ ...generation.items[0], isHelpful: true }] });
    const helpful = actions(panel, 'Me sirvió');
    const unhelpful = actions(panel, 'No me sirvió');
    const feedbackUrl = `${url}/generations/8/items/42/feedback`;
    expect(helpful.getAttribute('aria-pressed')).toBe('true');
    helpful.click();
    helpful.click();
    const clear = http.expectOne({ method: 'PUT', url: feedbackUrl });
    expect(clear.request.body).toEqual({ isHelpful: null });
    render();
    expect(panel.textContent).toContain('Guardando…');
    expect(helpful.getAttribute('aria-pressed')).toBe('true');
    clear.flush(null, { status: 204, statusText: 'No Content' });
    render();
    expect(helpful.getAttribute('aria-pressed')).toBe('false');
    expect(panel.textContent).toContain('Valoración eliminada.');

    unhelpful.click();
    const vote = http.expectOne({ method: 'PUT', url: feedbackUrl });
    expect(vote.request.body).toEqual({ isHelpful: false });
    vote.flush(null, { status: 204, statusText: 'No Content' });
    render();
    expect(unhelpful.getAttribute('aria-pressed')).toBe('true');
    expect(panel.textContent).toContain('Valoración guardada.');

    helpful.click();
    http.expectOne({ method: 'PUT', url: feedbackUrl }).flush(null, {
      status: 503,
      statusText: 'Unavailable',
    });
    render();
    expect(unhelpful.getAttribute('aria-pressed')).toBe('true');
    expect(panel.querySelector('[role="alert"]')?.textContent).toContain(
      'No pudimos guardar tu valoración',
    );
    http.expectNone(`${url}/quota`);
  });

  it('keeps feedback available on other suggestions while a vote is pending', async () => {
    const panel = await open();
    getState({
      ...generation,
      items: [...generation.items, { ...generation.items[0], gameId: 43, name: 'Otro juego' }],
    });
    const likes = [...panel.querySelectorAll<HTMLButtonElement>('.feedback-button')].filter(
      (button) => button.textContent?.trim() === 'Me sirvió',
    );
    likes[0].click();
    render();
    expect(likes[0].getAttribute('aria-disabled')).toBe('true');
    expect(likes[1].getAttribute('aria-disabled')).toBe('false');
    likes[1].click();
    const feedbackUrl = `${url}/generations/8/items`;
    http
      .expectOne(`${feedbackUrl}/43/feedback`)
      .flush(null, { status: 204, statusText: 'No Content' });
    http
      .expectOne(`${feedbackUrl}/42/feedback`)
      .flush(null, { status: 204, statusText: 'No Content' });
    render();
    expect(likes.map((button) => button.getAttribute('aria-pressed'))).toEqual(['true', 'true']);
  });

  it('shows stale and exhausted states and recovers quota by reading it again', async () => {
    const panel = await open();
    const empty = { ...used, used: 5, remaining: 0, canGenerate: false };
    getState({ ...generation, isStale: true, items: [] }, empty);
    expect(panel.textContent).toContain('selección está desactualizada');
    expect(panel.textContent).toContain('Se renueva el');
    expect(actions(panel, 'Buscar otros juegos').getAttribute('aria-disabled')).toBe('true');
    actions(panel, 'Actualizar estado').click();
    getState(generation, used);
    expect(actions(panel, 'Buscar otros juegos').getAttribute('aria-disabled')).toBe('false');
    http.expectNone(`${url}/generations`);
  });

  it('can retry a failed initial read and explains when the feature is unavailable', async () => {
    const panel = await open();
    http.expectOne(`${url}/quota`).flush(used);
    http.expectOne(url).flush(null, { status: 503, statusText: 'Unavailable' });
    render();
    expect(panel.querySelector('[role="alert"]')?.textContent).toContain('No pudimos consultar');
    const retry = actions(panel, 'Reintentar consulta');
    retry.focus();
    retry.click();
    getState(null, { ...used, available: false, canGenerate: false, limit: 0, remaining: 0 });
    expect(panel.textContent).toContain('Las recomendaciones no están disponibles');
    expect(document.activeElement).toBe(panel.querySelector('#recommendations-title'));
    expect(actions(panel, 'Generar recomendaciones')).toBeUndefined();
  });

  it('renders recommendation reasons as text even if a payload contains markup', async () => {
    const panel = await open();
    const reason = '<a href="https://example.test">Motivo</a>';
    getState({ ...generation, items: [{ ...generation.items[0], reason }] });
    expect(panel.textContent).toContain(reason);
    expect(panel.querySelector('a')).toBeNull();
  });

  it('opens a recommended game using its local ID and refreshes after returning to the panel', async () => {
    const router = TestBed.inject(Router);
    const path = router.url;
    const panel = await open();
    getState(generation);
    actions(panel, 'Bosque encantado').click();
    await vi.waitFor(() => {
      render();
      expect(document.querySelector('app-game-detail')).not.toBeNull();
    });
    http
      .expectOne(`${environment.apiUrl}/games/local/42`)
      .flush(null, { status: 404, statusText: 'Not found' });
    document.querySelector<HTMLButtonElement>('app-game-detail [data-action="close"]')!.click();
    getState({ ...generation, isStale: true, items: [] });
    expect(panel.textContent).toContain('selección está desactualizada');
    expect(router.url).toBe(path);
  });
});
