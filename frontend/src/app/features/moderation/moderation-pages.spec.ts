import { DialogModule } from '@angular/cdk/dialog';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AuthService } from '../auth/services/auth';
import { AccountModerationPage } from './account-moderation';
import { ModerationAnalysesPage } from './moderation-analyses';
import { ModerationAuditPage } from './moderation-audit';
import { ModerationCasePage } from './moderation-case';
import { ModerationPolicyPage } from './moderation-policy';
import { ModerationCaseDetail } from './moderation-api';
import { ModerationQueuePage } from './moderation-queue';

const root = `${environment.apiUrl}/moderation/cases`;
const item: ModerationCaseDetail = {
  case: {
    id: '9007199254740993',
    contentType: 'review',
    contentId: '2',
    contentVersion: 'v1',
    status: 'inReview',
    priority: 'high',
    source: 'human',
    createdAt: '2026-11-24T15:00:00Z',
    assignedModeratorId: 9,
    concurrencyToken: 'revision-one',
    reportCount: 1,
  },
  contentOwnerId: 5,
  evidence: {
    text: '<strong>Evidencia privada</strong>',
    rating: 2,
    username: null,
    avatarReference: null,
  },
  reports: { items: [], page: 1, pageSize: 20, hasMore: false },
  evidenceExpired: false,
  canRestore: false,
};

describe('Páginas de moderación', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    const params = convertToParamMap({ id: item.case.id });
    TestBed.configureTestingModule({
      imports: [DialogModule],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: AuthService, useValue: { currentUser: () => ({ id: 9 }), hasRole: () => true } },
        {
          provide: ActivatedRoute,
          useValue: { paramMap: of(params), snapshot: { paramMap: params } },
        },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  function render<T>(fixture: ComponentFixture<T>): HTMLElement {
    fixture.detectChanges();
    TestBed.tick();
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  function button(view: ParentNode, text: string) {
    return Array.from(view.querySelectorAll('button')).find(
      (el) => el.textContent?.trim() === text,
    )!;
  }

  it('loads filters, allows retry, and shows an empty queue', async () => {
    const fixture = TestBed.createComponent(ModerationQueuePage);
    const view = render(fixture);
    http.expectOne(`${root}?page=1`).flush({ items: [], page: 1, pageSize: 20, hasMore: false });
    await fixture.whenStable();
    render(fixture);
    expect(view.textContent).toContain('No hay casos pendientes en la cola');
    view.querySelectorAll('select')[1].value = 'high';
    view.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    render(fixture);
    http.expectOne(`${root}?page=1&priority=high`).flush({}, { status: 500, statusText: 'Error' });
    await fixture.whenStable();
    render(fixture);
    expect(view.querySelector('[role="alert"]')?.textContent).toContain('No pudimos cargar');
    button(view, 'Reintentar').click();
    render(fixture);
    http
      .expectOne(`${root}?page=1&priority=high`)
      .flush({ items: [item.case], page: 1, pageSize: 20, hasMore: false });
    await fixture.whenStable();
    render(fixture);
    expect(view.textContent).toContain(item.case.id);
  });

  it('validates policy thresholds and requires reloading after a conflicting publication', () => {
    const fixture = TestBed.createComponent(ModerationPolicyPage);
    const view = render(fixture);
    const url = `${environment.apiUrl}/admin/moderation/policy`;
    const data = {
      deploymentEnabled: true,
      current: {
        id: 1,
        createdAt: null,
        analysisEnabled: true,
        flaggedForReview: true,
        automaticHideEnabled: false,
        thresholds: [
          { category: 'harassment', reviewAt: 0.4, hideAt: 0.8 },
          { category: 'custom/category', reviewAt: 0, hideAt: null },
        ],
      },
    };
    http.expectOne(url).flush(data);
    render(fixture);
    const publishedThresholds = () =>
      new Map(
        Array.from(view.querySelectorAll('#published-thresholds ~ table tbody tr')).map((row) => [
          row.querySelector('th')?.textContent?.trim(),
          Array.from(row.querySelectorAll('td')).map((cell) => cell.textContent?.trim()),
        ]),
      );
    expect(publishedThresholds().size).toBe(14);
    expect(publishedThresholds().get('harassment')).toEqual(['0,4', '0,8']);
    expect(publishedThresholds().get('self-harm/intent')).toEqual(['Sin umbral', 'Sin umbral']);
    expect(publishedThresholds().get('custom/category')).toEqual(['0', 'Sin umbral']);
    const review = view.querySelector<HTMLInputElement>('[formControlName="reviewAt"]')!;
    review.value = '0.9';
    review.dispatchEvent(new Event('input', { bubbles: true }));
    button(view, 'Revisar cambios').click();
    render(fixture);
    expect(publishedThresholds().get('harassment')).toEqual(['0,4', '0,8']);
    expect(view.textContent).toContain('mayor o igual');
    http.expectNone((request) => request.method === 'PUT');
    review.value = '0.6';
    review.dispatchEvent(new Event('input', { bubbles: true }));
    button(view, 'Revisar cambios').click();
    render(fixture);
    http.expectNone((request) => request.method === 'PUT');
    button(view, 'Publicar nueva versión').click();
    const save = http.expectOne({ method: 'PUT', url });
    expect(save.request.body.expectedVersionId).toBe(1);
    expect(save.request.body.thresholds[0].reviewAt).toBe(0.6);
    save.flush({}, { status: 409, statusText: 'Conflict' });
    render(fixture);
    expect(view.querySelector('fieldset')?.disabled).toBe(true);
    button(view, 'Comparar con la versión vigente').click();
    http
      .expectOne({ method: 'GET', url })
      .flush({
        ...data,
        current: {
          ...data.current,
          id: 2,
          analysisEnabled: false,
          thresholds: [{ category: 'harassment', reviewAt: 0.5, hideAt: null }],
        },
      });
    render(fixture);
    expect(view.textContent).toContain('v2');
    expect(publishedThresholds().get('harassment')).toEqual(['0,5', 'Sin umbral']);
    expect(review.value).toBe('0.6');
    button(view, 'Conservar mi borrador').click();
    render(fixture);
    expect(review.value).toBe('0.6');
    expect(view.textContent).toContain('En pausa');
    expect(view.querySelector('fieldset')?.disabled).toBe(false);
  });

  it('loads missing categories into the draft and publishes only rows with thresholds', () => {
    const fixture = TestBed.createComponent(ModerationPolicyPage);
    const view = render(fixture);
    const url = `${environment.apiUrl}/admin/moderation/policy`;
    const existing = { category: 'harassment', reviewAt: 0.4, hideAt: 0.8 };
    const data = {
      deploymentEnabled: true,
      current: {
        id: 1,
        createdAt: null,
        analysisEnabled: true,
        flaggedForReview: true,
        automaticHideEnabled: true,
        thresholds: [existing],
      },
    };
    http.expectOne(url).flush(data);
    render(fixture);
    const loadAll = button(view, 'Cargar todas las categorías');
    loadAll.click();
    render(fixture);

    const categories = Array.from(view.querySelectorAll<HTMLInputElement>('[formControlName="category"]'));
    expect(categories).toHaveLength(13);
    expect(new Set(categories.map((input) => input.value)).size).toBe(13);
    expect(loadAll.disabled).toBe(true);
    expect(document.activeElement?.id).toBe('reviewAt-1');
    expect(view.querySelector<HTMLInputElement>('#reviewAt-0')?.value).toBe('0.4');

    button(view, 'Revisar cambios').click();
    render(fixture);
    expect(view.textContent).toContain('La política coincide con la versión vigente.');
    const violenceIndex = categories.findIndex((input) => input.value === 'violence');
    const review = view.querySelector<HTMLInputElement>(`#reviewAt-${violenceIndex}`)!;
    review.value = '0';
    review.dispatchEvent(new Event('input', { bubbles: true }));
    button(view, 'Revisar cambios').click();
    render(fixture);
    button(view, 'Publicar nueva versión').click();
    const save = http.expectOne({ method: 'PUT', url });
    const published = [existing, { category: 'violence', reviewAt: 0, hideAt: null }];
    expect(save.request.body.thresholds).toEqual(published);
    save.flush({ ...data, current: { ...data.current, id: 2, thresholds: published } });
    render(fixture);
    expect(view.querySelectorAll('[formControlName="category"]')).toHaveLength(2);
  });

  it('filters analyses and reloads the operational list after requeue', async () => {
    const fixture = TestBed.createComponent(ModerationAnalysesPage);
    const view = render(fixture);
    const url = `${environment.apiUrl}/admin/moderation/analyses`;
    const date = '2026-11-24T15:00:00Z';
    const page = { items: [], page: 1, pageSize: 20, hasMore: false };
    http.expectOne(`${url}?page=1`).flush(page);
    await fixture.whenStable();
    render(fixture);
    expect(view.textContent).toContain('No hay análisis');
    const select = view.querySelector('select')!;
    select.value = 'failed';
    select.dispatchEvent(new Event('change'));
    render(fixture);
    const job = {
      id: '9007199254740994',
      contentId: '10',
      contentType: 'review',
      status: 'failed',
      lastFailure: 'Timeout',
      policyVersion: 3,
      requestedModel: 'test',
      createdAt: date,
      finishedAt: date,
      attempts: 5,
      totalAttempts: 5,
    };
    const failed = `${url}?page=1&status=failed`;
    http.expectOne(failed).flush({ ...page, items: [job] });
    await fixture.whenStable();
    render(fixture);
    expect(view.textContent).toContain('Tiempo de espera agotado');
    expect(view.textContent).toContain('Política v3');
    button(view, 'Reencolar análisis').click();
    render(fixture);
    expect(button(view, 'Reencolando…').disabled).toBe(true);
    http
      .expectOne({ method: 'POST', url: `${url}/${job.id}/requeue` })
      .flush(null, { status: 204, statusText: 'No Content' });
    render(fixture);
    http.expectOne(failed).flush(page);
    await fixture.whenStable();
    render(fixture);
    expect(view.querySelector('[role="status"]')?.textContent).toContain(
      'El análisis volvió a la cola',
    );
    expect(button(view, 'Reencolar análisis')).toBeUndefined();
  });

  it('focuses the reason, dismisses with Escape and reloads the current case after conflict', async () => {
    const fixture = TestBed.createComponent(ModerationCasePage);
    const view = render(fixture);
    http.expectOne(`${root}/${item.case.id}?page=1`).flush(item);
    await fixture.whenStable();
    render(fixture);
    expect(view.textContent).toContain('<strong>Evidencia privada</strong>');
    expect(view.querySelector('article strong')).toBeNull();

    button(view, 'Ocultar').click();
    render(fixture);
    await fixture.whenStable();
    let dialog = document.querySelector<HTMLElement>('app-confirm-decision')!;
    expect(dialog).not.toBeNull();
    expect(document.activeElement).toBe(dialog.querySelector('textarea'));
    expect(button(dialog, 'Ocultar').disabled).toBe(true);
    const escape = new KeyboardEvent('keydown', { key: 'Escape', keyCode: 27, bubbles: true });
    dialog.querySelector('textarea')!.dispatchEvent(escape);
    render(fixture);
    expect(document.querySelector('app-confirm-decision')).toBeNull();
    http.expectNone((request) => request.method === 'POST');

    button(view, 'Ocultar').click();
    render(fixture);
    dialog = document.querySelector<HTMLElement>('app-confirm-decision')!;
    const reason = dialog.querySelector('textarea')!;
    reason.value = 'Motivo de prueba';
    reason.dispatchEvent(new Event('input', { bubbles: true }));
    render(fixture);
    button(dialog, 'Ocultar').click();
    render(fixture);
    expect(button(view, 'Ocultar').disabled).toBe(true);
    const decision = http.expectOne({ method: 'POST', url: `${root}/${item.case.id}/resolve` });
    expect(decision.request.body).toEqual({
      action: 'hide',
      reason: 'Motivo de prueba',
      concurrencyToken: 'revision-one',
    });
    decision.flush({ code: 'moderation_case_conflict' }, { status: 409, statusText: 'Conflict' });
    render(fixture);
    http.expectOne(`${root}/${item.case.id}?page=1`).flush({
      ...item,
      case: { ...item.case, status: 'resolved', assignedModeratorId: 10 },
    });
    await fixture.whenStable();
    render(fixture);
    expect(view.querySelector('[role="alert"]')?.textContent).toContain('El caso cambió');
    expect(view.textContent).toContain('Motivo de prueba');
    expect(button(view, 'Ocultar')).toBeUndefined();
  });

  it('shows classifier signals and the review actions for an automatic hide', async () => {
    const fixture = TestBed.createComponent(ModerationCasePage);
    const view = render(fixture);
    http.expectOne(`${root}/${item.case.id}?page=1`).flush({
      ...item,
      hasAutomaticHide: true,
      canRestore: true,
      analysis: {
        status: 'completed',
        model: 'fixture-model',
        policyVersion: 2,
        recommendation: 'hide',
        flagged: true,
        signals: [{ category: 'harassment', flagged: true, score: 0.8 }],
      },
    });
    await fixture.whenStable();
    render(fixture);
    expect(view.querySelector('#case-analysis-title')?.textContent).toContain('Análisis de IA');
    expect(view.textContent).toContain('Puntaje 0.8');
    expect(button(view, 'Mantener oculto')).toBeDefined();
    expect(button(view, 'Restaurar')).toBeDefined();
    expect(button(view, 'Descartar')).toBeUndefined();
  });

  it('sends the owner request and shows its status after refreshing the history', async () => {
    const fixture = TestBed.createComponent(AccountModerationPage);
    const view = render(fixture);
    const own = `${environment.apiUrl}/users/me/moderation`;
    const decision = {
      decisionId: '42',
      contentType: 'review',
      reason: 'Motivo general',
      canAppeal: true,
      restored: false,
      createdAt: '2026-11-24T15:00:00Z',
    };
    const page = { items: [decision], page: 1, pageSize: 20, hasMore: false };
    http.expectOne(`${own}?page=1`).flush(page);
    await fixture.whenStable();
    render(fixture);
    button(view, 'Solicitar revisión').click();
    render(fixture);
    const input = view.querySelector('textarea')!;
    input.value = 'Revisen el contexto de la reseña';
    input.dispatchEvent(new Event('input', { bubbles: true }));
    render(fixture);
    button(view, 'Enviar solicitud').click();
    const submit = http.expectOne({ method: 'POST', url: `${own}/42/appeal` });
    expect(submit.request.body).toEqual({ reason: input.value });
    const appeal = {
      status: 'pending',
      reason: input.value,
      createdAt: decision.createdAt,
      resolvedAt: null,
    };
    submit.flush(appeal, { status: 201, statusText: 'Created' });
    render(fixture);
    http
      .expectOne(`${own}?page=1`)
      .flush({ ...page, items: [{ ...decision, canAppeal: false, appeal }] });
    await fixture.whenStable();
    render(fixture);
    expect(view.textContent).toContain('Solicitud en revisión');
    expect(button(view, 'Solicitar revisión')).toBeUndefined();
  });

  it('shows a pending appeal on a closed case and confirms the moderator response', async () => {
    const fixture = TestBed.createComponent(ModerationCasePage);
    const view = render(fixture);
    const url = `${root}/${item.case.id}`;
    const pending = {
      ...item,
      case: { ...item.case, status: 'resolved', assignedModeratorId: 10 },
      appeal: {
        status: 'pending',
        reason: 'Revisen el contexto',
        createdAt: item.case.createdAt,
        resolvedAt: null,
      },
    };
    http.expectOne(`${url}?page=1`).flush(pending);
    await fixture.whenStable();
    render(fixture);
    button(view, 'Aceptar y restaurar').click();
    render(fixture);
    const dialog = document.querySelector<HTMLElement>('app-confirm-decision')!;
    const input = dialog.querySelector('textarea')!;
    input.value = 'El contexto permite restaurarla';
    input.dispatchEvent(new Event('input', { bubbles: true }));
    render(fixture);
    button(dialog, 'Aceptar y restaurar').click();
    const review = http.expectOne({ method: 'POST', url: `${url}/appeal/review` });
    expect(review.request.body).toEqual({
      accept: true,
      reason: input.value,
      concurrencyToken: item.case.concurrencyToken,
    });
    review.flush(null, { status: 204, statusText: 'No Content' });
    render(fixture);
    http
      .expectOne(`${url}?page=1`)
      .flush({ ...pending, appeal: { ...pending.appeal, status: 'accepted' } });
    await fixture.whenStable();
    render(fixture);
    expect(view.textContent).toContain('Solicitud aceptada');
    expect(button(view, 'Aceptar y restaurar')).toBeUndefined();
  });

  it('renders links only to cases the administrator can open', async () => {
    const fixture = TestBed.createComponent(ModerationAuditPage);
    const view = render(fixture);
    const url = `${environment.apiUrl}/admin/moderation/decisions?page=1`;
    const row = {
      id: '1',
      caseId: '11',
      canOpenCase: false,
      action: 'warn',
      contentType: 'review',
      contentId: '2',
      reason: 'Razón interna',
      actorId: 3,
      actorUsername: 'mod',
      source: 'human',
      previousStatus: 'inReview',
      resultingStatus: 'resolved',
      previousVisibility: 'visible',
      resultingVisibility: 'visible',
      contentVersion: 'v1',
      createdAt: '2026-11-24T15:00:00Z',
    };
    http.expectOne(url).flush({
      items: [row, { ...row, id: '2', caseId: '12', canOpenCase: true }],
      page: 1,
      pageSize: 20,
      hasMore: false,
    });
    await fixture.whenStable();
    render(fixture);
    expect(view.textContent).toContain('Razón interna');
    expect(view.querySelector('a[href="/moderation/cases/11"]')).toBeNull();
    expect(view.querySelector('a[href^="/moderation/cases/12?"]')).not.toBeNull();
  });
});
