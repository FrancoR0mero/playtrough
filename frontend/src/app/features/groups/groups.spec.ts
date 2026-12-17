import { provideHttpClient } from '@angular/common/http';
import { Clipboard } from '@angular/cdk/clipboard';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { NavigationEnd, provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { filter, firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { routes } from '../../app.routes';
import { authGuard } from '../../core/guards/auth-guard';
import { GroupDetailComponent } from './group-detail';
import { GroupFormComponent } from './group-form';
import { GroupsComponent } from './groups';

const url = `${environment.apiUrl}/groups`;
const version = '"36aba57c-1189-4e9f-a3ff-c3835b5b5435"';
const updatedVersion = '"36aba57c-1189-4e9f-a3ff-c3835b5b5436"';
const rpg = { id: 'rpg', name: 'RPG' };
const shooter = { id: 'disparos', name: 'Disparos' };
const other = { id: 'otros', name: 'Otros' };
const jrpg = { id: 'jrpg', genreId: 'rpg', name: 'JRPG', alias: null };
const soulslike = { id: 'soulslike', genreId: 'rpg', name: 'Soulslike', alias: null };
const fps = { id: 'fps', genreId: 'disparos', name: 'FPS', alias: null };
const retro = { id: 'retro', category: 'estilo', name: 'Retro' };
const pc = { id: 'pc', category: 'plataforma', name: 'PC' };
const catalog = {
  genres: [rpg, shooter, other],
  subgenres: [jrpg, soulslike, fps],
  tags: [retro, pc],
};
const group = {
  id: 42,
  name: 'Club Retro',
  description: 'Juegos clásicos',
  genre: rpg,
  subgenres: [jrpg, soulslike],
  tags: [retro, pc],
  privacy: 'private',
};
const ownerMember = {
  userId: 1,
  username: 'propietaria',
  avatarUrl: null,
  joinedAt: '2026-11-19T12:00:00Z',
  isOwner: true,
};
const review = {
  id: 15,
  gameId: 9,
  gameName: 'Portal',
  username: 'lectora',
  rating: 4.5,
  text: 'Me gustó el diseño de los niveles.',
  createdAt: '2026-11-19T12:00:00Z',
  editedAt: null,
};

describe('Groups', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([
          { path: 'groups', component: GroupsComponent },
          { path: 'groups/new', component: GroupFormComponent },
          { path: 'groups/:id/edit', component: GroupFormComponent },
          { path: 'groups/:id', component: GroupDetailComponent },
        ]),
      ],
    });
  });

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('protects group routes, filters discovery and appends results using the same filters', async () => {
    for (const path of ['groups', 'groups/new', 'groups/:id', 'groups/:id/edit']) {
      expect(routes.find((route) => route.path === path)?.canActivate).toEqual([authGuard]);
    }
    const harness = await RouterTestingHarness.create('/groups');
    const http = TestBed.inject(HttpTestingController);
    const root = harness.routeNativeElement!;
    http.expectOne(url + '/classification').flush(catalog);
    http.expectOne(url).flush({ items: [], nextCursor: null });
    harness.detectChanges();
    expect(root.textContent).toContain('No encontramos grupos');

    changeField(root, 'q', ' club ', 'input');
    changeField(root, 'genreId', 'rpg', 'change');
    harness.detectChanges();
    expect(root.querySelector('option[value="fps"]')).toBeNull();
    changeField(root, 'subgenreId', 'jrpg', 'change');
    root.querySelector('summary')!.click();
    checkbox(root, 'retro').click();
    checkbox(root, 'pc').click();
    const searched = nextNavigation();
    submit(root);
    await searched;
    const filterUrl = url + '?q=club&genreId=rpg&subgenreIds=jrpg&tagIds=retro&tagIds=pc';
    http.expectOne(filterUrl).flush({ items: [group], nextCursor: 42 });
    harness.detectChanges();
    const card = root.querySelector('a[href^="/groups/42?"]');
    for (const value of ['Privado', 'RPG', 'JRPG', 'Soulslike', 'Retro', 'PC']) {
      expect(card?.textContent).toContain(value);
    }
    // Changing the draft does not change any already-applied filters.
    changeField(root, 'genreId', 'disparos', 'change');
    harness.detectChanges();
    expect(root.querySelector<HTMLSelectElement>('[formcontrolname="subgenreId"]')?.value).toBe('');
    const more = Array.from(root.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Cargar más',
    )!;
    more.focus();
    more.click();
    http.expectOne(filterUrl + '&cursor=42').flush({
      items: [{ ...group, id: 41, name: 'Otro club' }],
      nextCursor: null,
    });
    harness.detectChanges();
    expect(
      Array.from(root.querySelectorAll<HTMLAnchorElement>('li a')).map((link) => link.pathname),
    ).toEqual(['/groups/42', '/groups/41']);
    expect(document.activeElement?.getAttribute('href')).toContain('/groups/41?q=club');
    const filteredAgain = nextNavigation();
    submit(root);
    await filteredAgain;
    http
      .expectOne(url + '?q=club&genreId=disparos&tagIds=retro&tagIds=pc')
      .flush({ items: [], nextCursor: null });
  });

  it('restores the applied filters when returning from a group', async () => {
    const selected = '?q=club&genreId=rpg&subgenreIds=jrpg&tagIds=retro';
    const harness = await RouterTestingHarness.create('/groups/42' + selected);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(url + '/42').flush({ ...group, membership: 'none' });
    harness.detectChanges();
    const back = harness.routeNativeElement!.querySelector<HTMLAnchorElement>('a')!;
    expect(back.getAttribute('href')).toBe('/groups' + selected);
    await harness.navigateByUrl(back.getAttribute('href')!);
    http.expectOne(url + '/classification').flush(catalog);
    http.expectOne(url + selected).flush({ items: [group], nextCursor: null });
    harness.detectChanges();
    expect(harness.routeNativeElement!.querySelector('input')!.value).toBe('club');
    expect(harness.routeNativeElement!.textContent).toContain('3 activos');
  });

  it('validates a group, sends the normalized draft and opens the created group', async () => {
    const harness = await RouterTestingHarness.create('/groups/new');
    const http = TestBed.inject(HttpTestingController);
    const root = harness.routeNativeElement!;
    http.expectOne(url + '/classification').flush(catalog);
    harness.detectChanges();
    submit(root);
    harness.detectChanges();
    expect(root.textContent).toContain('Ingresá un nombre');
    expect(document.activeElement?.id).toBe('group-name');
    http.expectNone(url);

    changeField(root, 'name', ' Club Retro ', 'input');
    changeField(root, 'description', ' Juegos clásicos ', 'input');
    changeField(root, 'genreId', 'rpg', 'change');
    harness.detectChanges();
    expect(root.querySelector('input[value="fps"]')).toBeNull();
    submit(root);
    harness.detectChanges();
    expect(root.querySelector('[role="alert"]')?.textContent).toContain(
      'Elegí al menos un subgénero',
    );
    expect(document.activeElement).toBe(checkbox(root, 'jrpg'));
    checkbox(root, 'jrpg').click();
    checkbox(root, 'soulslike').click();
    checkbox(root, 'retro').click();
    checkbox(root, 'pc').click();
    changeField(root, 'privacy', 'private', 'change');
    submit(root);
    const request = http.expectOne({ method: 'POST', url });
    expect(request.request.body).toEqual({
      name: 'Club Retro',
      description: 'Juegos clásicos',
      privacy: 'private',
      genreId: 'rpg',
      subgenreIds: ['jrpg', 'soulslike'],
      tagIds: ['retro', 'pc'],
    });
    const finished = firstValueFrom(
      TestBed.inject(Router).events.pipe(filter((event) => event instanceof NavigationEnd)),
    );
    request.flush(group, { status: 201, statusText: 'Created' });
    await finished;
    http.expectOne(url + '/42').flush({ ...group, membership: 'owner' });
    harness.detectChanges();
    http.expectOne(url + '/42/members').flush({ items: [ownerMember], nextCursor: null });
    http.expectOne(url + '/42/join-requests').flush({ items: [], nextCursor: null });
    expect(harness.routeNativeElement?.querySelector('h1')?.textContent).toContain('Club Retro');
  });

  it('clears subgenres when changing genre and keeps independent tags', async () => {
    const harness = await RouterTestingHarness.create('/groups/new');
    const http = TestBed.inject(HttpTestingController);
    const root = harness.routeNativeElement!;
    http.expectOne(url + '/classification').flush(catalog);
    harness.detectChanges();
    changeField(root, 'name', 'Club', 'input');
    changeField(root, 'description', 'Descripción', 'input');
    changeField(root, 'genreId', 'rpg', 'change');
    harness.detectChanges();
    checkbox(root, 'jrpg').click();
    checkbox(root, 'retro').click();
    changeField(root, 'genreId', 'disparos', 'change');
    harness.detectChanges();
    expect(root.querySelector('input[value="jrpg"]')).toBeNull();
    expect(checkbox(root, 'retro').checked).toBe(true);
    checkbox(root, 'fps').click();
    submit(root);
    const request = http.expectOne({ method: 'POST', url });
    expect(request.request.body).toMatchObject({
      genreId: 'disparos',
      subgenreIds: ['fps'],
      tagIds: ['retro'],
    });
    request.flush(null, { status: 400, statusText: 'Bad Request' });
  });

  it('lets a private visitor request and cancel access while keeping the member list hidden', async () => {
    const harness = await RouterTestingHarness.create('/groups/42');
    const http = TestBed.inject(HttpTestingController);
    const root = harness.routeNativeElement!;
    http.expectOne(url + '/42').flush({ ...group, membership: 'none' });
    harness.detectChanges();
    const summary = root.querySelector('app-group-classification-summary')?.textContent;
    for (const value of ['RPG', 'JRPG', 'Soulslike', 'Retro', 'PC']) {
      expect(summary).toContain(value);
    }
    http.expectNone(url + '/42/members');
    expect(root.textContent).toContain('El propietario del grupo revisa las solicitudes');
    button(root, 'Solicitar acceso').focus();
    button(root, 'Solicitar acceso').click();
    http.expectOne({ method: 'PUT', url: url + '/42/membership' }).flush({ status: 'pending' });
    harness.detectChanges();
    expect(root.textContent).toContain('Solicitud pendiente');
    expect(document.activeElement?.textContent?.trim()).toBe('Solicitud enviada.');
    http.expectNone(url + '/42/members');

    button(root, 'Cancelar solicitud').click();
    harness.detectChanges();
    confirmDialog().click();
    http.expectOne({ method: 'DELETE', url: url + '/42/membership' }).flush(null, {
      status: 204,
      statusText: 'No Content',
    });
    http.expectOne(url + '/42').flush({ ...group, membership: 'none' });
    harness.detectChanges();
    expect(button(root, 'Solicitar acceso')).toBeTruthy();
  });

  it('shows owner requests, approves after confirmation and refreshes the members', async () => {
    const harness = await RouterTestingHarness.create('/groups/42');
    const http = TestBed.inject(HttpTestingController);
    const root = harness.routeNativeElement!;
    http.expectOne(url + '/42').flush({ ...group, membership: 'owner' });
    harness.detectChanges();
    http.expectOne(url + '/42/members').flush({ items: [ownerMember], nextCursor: null });
    http.expectOne(url + '/42/join-requests').flush({
      items: [
        {
          id: 3,
          userId: 2,
          username: 'solicitante',
          avatarUrl: null,
          createdAt: ownerMember.joinedAt,
        },
      ],
      nextCursor: null,
    });
    harness.detectChanges();
    button(root, 'Aprobar').click();
    harness.detectChanges();
    const decisionUrl = url + '/42/join-requests/3/decision';
    http.expectNone(decisionUrl);
    confirmDialog().click();
    const decision = http.expectOne({ method: 'POST', url: decisionUrl });
    expect(decision.request.body).toEqual({ decision: 'approve' });
    decision.flush(null, { status: 204, statusText: 'No Content' });
    http.expectOne(url + '/42/members').flush({
      items: [ownerMember, { ...ownerMember, userId: 2, username: 'solicitante', isOwner: false }],
      nextCursor: null,
    });
    http.expectOne(url + '/42/join-requests').flush({ items: [], nextCursor: null });
    harness.detectChanges();
    expect(root.querySelector('[aria-label="Expulsar a solicitante"]')).not.toBeNull();
    expect(root.textContent).toContain('No hay solicitudes pendientes');
  });

  it('finishes leaving when a member list request loses access during the operation', async () => {
    const harness = await RouterTestingHarness.create('/groups/42');
    const http = TestBed.inject(HttpTestingController);
    const root = harness.routeNativeElement!;
    http.expectOne(url + '/42').flush({ ...group, membership: 'member' });
    harness.detectChanges();
    const members = http.expectOne(url + '/42/members');
    button(root, 'Salir del grupo').click();
    harness.detectChanges();
    confirmDialog().click();

    const leave = http.expectOne({ method: 'DELETE', url: url + '/42/membership' });
    members.flush(null, { status: 404, statusText: 'Not Found' });
    http.expectNone(url + '/42');
    leave.flush(null, { status: 204, statusText: 'No Content' });
    http.expectOne(url + '/42').flush({ ...group, membership: 'none' });
    harness.detectChanges();
    expect(button(root, 'Solicitar acceso').disabled).toBe(false);
    expect(root.querySelector('app-group-people')).toBeNull();
  });

  it('opens the reviews tab for a member and pages the original reviews', async () => {
    const harness = await RouterTestingHarness.create('/groups/42');
    const http = TestBed.inject(HttpTestingController);
    const root = harness.routeNativeElement!;
    http.expectOne(url + '/42').flush({ ...group, membership: 'member' });
    harness.detectChanges();
    http.expectOne(url + '/42/members').flush({ items: [ownerMember], nextCursor: null });
    harness.detectChanges();
    http.expectNone(url + '/42/reviews?limit=6');
    const tab = root.querySelector<HTMLAnchorElement>('a[href="/groups/42?tab=reviews"]')!;
    const finished = firstValueFrom(
      TestBed.inject(Router).events.pipe(filter((event) => event instanceof NavigationEnd)),
    );
    tab.click();
    await finished;
    harness.detectChanges();
    expect(tab.getAttribute('aria-current')).toBe('page');
    const coverUrl = 'https://example.test/portal.webp';
    const avatarUrl = '/api/avatars/52497bc7477743b99a5762ddff315d4f.webp';
    http.expectOne(url + '/42/reviews?limit=6').flush({
      items: [{ ...review, coverUrl, avatarUrl }],
      nextCursor: 15,
    });
    harness.detectChanges();
    expect(root.querySelector('a[href="/games/local/9/reviews"]')?.textContent).toContain('Portal');
    expect(root.querySelector('#group-review-15')?.textContent).toContain(review.text);
    expect(root.querySelector('app-group-reviews app-game-image img')?.getAttribute('src')).toBe(
      coverUrl,
    );
    expect(root.querySelector('app-group-reviews app-user-avatar img')?.getAttribute('src')).toContain(
      avatarUrl,
    );

    expect(button(root, 'Anterior').disabled).toBe(true);
    button(root, 'Siguiente').click();
    http.expectOne(url + '/42/reviews?limit=6&cursor=15').flush(null, {
      status: 503,
      statusText: 'Unavailable',
    });
    harness.detectChanges();
    expect(root.querySelector('#group-review-15')).not.toBeNull();
    expect(root.textContent).toContain('Página 1');

    button(root, 'Reintentar').click();
    http.expectOne(url + '/42/reviews?limit=6&cursor=15').flush({
      items: [{ ...review, id: 12, username: 'otro', text: null }],
      nextCursor: null,
    });
    harness.detectChanges();
    expect(root.querySelectorAll('app-review-content')).toHaveLength(1);
    expect(root.querySelector('#group-review-15')).toBeNull();
    expect(root.textContent).toContain('Página 2');
    expect(button(root, 'Siguiente').disabled).toBe(true);
    expect(root.querySelector('app-group-reviews [data-placeholder]')).not.toBeNull();
    expect(
      root.querySelector('app-group-reviews app-user-avatar [role="img"]')?.textContent?.trim(),
    ).toBe('OT');

    button(root, 'Anterior').click();
    http.expectOne(url + '/42/reviews?limit=6').flush({ items: [review], nextCursor: 15 });
    harness.detectChanges();
    expect(root.querySelector('#group-review-15')).not.toBeNull();
    expect(root.textContent).toContain('Página 1');
  });

  it('shows an empty page and hides the reviews tab if membership is lost', async () => {
    const harness = await RouterTestingHarness.create('/groups/42?tab=reviews');
    const http = TestBed.inject(HttpTestingController);
    const root = harness.routeNativeElement!;
    http.expectOne(url + '/42').flush({ ...group, membership: 'member' });
    harness.detectChanges();
    http.expectOne(url + '/42/reviews?limit=6').flush(null, { status: 503, statusText: 'Unavailable' });
    harness.detectChanges();
    expect(root.textContent).toContain('No pudimos cargar las reseñas');
    button(root, 'Reintentar').click();
    http.expectOne(url + '/42/reviews?limit=6').flush({ items: [], nextCursor: null });
    harness.detectChanges();
    expect(root.textContent).toContain('Todavía no hay reseñas');

    await harness.navigateByUrl('/groups/42');
    http.expectOne(url + '/42/members').flush({ items: [], nextCursor: null });
    await harness.navigateByUrl('/groups/42?tab=reviews');
    http.expectOne(url + '/42/reviews?limit=6').flush(null, { status: 404, statusText: 'Not Found' });
    http.expectOne(url + '/42').flush({ ...group, membership: 'removed' });
    harness.detectChanges();
    http.expectNone(url + '/42/reviews?limit=6');
    expect(root.querySelector('app-group-reviews')).toBeNull();
    expect(root.textContent).toContain('El propietario te retiró del grupo');
  });

  it('lets the owner edit with the current version and preserves their draft on a conflict', async () => {
    const harness = await RouterTestingHarness.create('/groups/42/edit');
    const http = TestBed.inject(HttpTestingController);
    const root = harness.routeNativeElement!;
    const profile = { ...group, membership: 'owner' };
    http.expectOne(url + '/42').flush(profile, { headers: { ETag: version } });
    http.expectOne(url + '/classification').flush(catalog);
    harness.detectChanges();
    const name = root.querySelector<HTMLInputElement>('#group-name')!;
    expect(name.value).toBe(group.name);
    expect(root.querySelector<HTMLSelectElement>('#group-genre')?.value).toBe('rpg');
    expect(checkbox(root, 'jrpg').checked).toBe(true);
    expect(checkbox(root, 'retro').checked).toBe(true);
    changeField(root, 'name', ' Mi borrador ', 'input');
    submit(root);
    const stale = http.expectOne({ method: 'PUT', url: url + '/42' });
    expect(stale.request.headers.get('If-Match')).toBe(version);
    expect(stale.request.body.name).toBe('Mi borrador');
    stale.flush(null, { status: 412, statusText: 'Precondition Failed' });
    harness.detectChanges();
    expect(name.value).toBe('Mi borrador');
    expect(button(root, 'Guardar cambios').disabled).toBe(true);
    expect(document.activeElement?.id).toBe('group-save-error');
    const copy = vi.spyOn(TestBed.inject(Clipboard), 'copy').mockReturnValue(false);
    button(root, 'Copiar borrador').click();
    harness.detectChanges();
    expect(copy).toHaveBeenCalledWith(expect.stringContaining('Nombre: Mi borrador'));
    expect(root.querySelector<HTMLTextAreaElement>('#group-draft-copy')?.value).toContain('Retro');

    button(root, 'Cargar versión actual').click();
    harness.detectChanges();
    http.expectNone(url + '/42');
    document
      .querySelector<HTMLButtonElement>('app-group-confirmation [data-action="cancel"]')!
      .click();
    harness.detectChanges();
    expect(name.value).toBe('Mi borrador');

    button(root, 'Cargar versión actual').click();
    harness.detectChanges();
    confirmDialog().click();
    http.expectOne(url + '/42').flush(null, { status: 503, statusText: 'Unavailable' });
    harness.detectChanges();
    expect(name.value).toBe('Mi borrador');
    expect(root.textContent).toContain('Tu borrador sigue disponible');

    button(root, 'Cargar versión actual').click();
    harness.detectChanges();
    confirmDialog().click();
    http
      .expectOne(url + '/42')
      .flush({ ...profile, name: 'Versión actual' }, { headers: { ETag: updatedVersion } });
    harness.detectChanges();
    expect(root.querySelector<HTMLInputElement>('#group-name')?.value).toBe('Versión actual');
    expect(document.activeElement?.id).toBe('group-name');
    changeField(root, 'name', 'Grupo editado', 'input');
    submit(root);
    const ready = http.expectOne({ method: 'PUT', url: url + '/42' });
    expect(ready.request.headers.get('If-Match')).toBe(updatedVersion);
    const finished = nextNavigation();
    ready.flush(null, { status: 204, statusText: 'No Content' });
    await finished;
    http.expectOne(url + '/42').flush({ ...profile, name: 'Grupo editado' });
    harness.detectChanges();
    http.expectOne(url + '/42/members').flush({ items: [ownerMember], nextCursor: null });
    http.expectOne(url + '/42/join-requests').flush({ items: [], nextCursor: null });
    expect(harness.routeNativeElement?.querySelector('h1')?.textContent).toContain('Grupo editado');
  });

  it('prevents editing from a direct link when the viewer is a regular member', async () => {
    const harness = await RouterTestingHarness.create('/groups/42/edit');
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(url + '/42').flush({ ...group, membership: 'member' });
    http.expectOne(url + '/classification').flush(catalog);
    harness.detectChanges();
    expect(harness.routeNativeElement?.querySelector('form')).toBeNull();
    expect(harness.routeNativeElement?.textContent).toContain('Solo el propietario puede editar');
  });

  it('deletes only after confirmation and returns to discovery', async () => {
    const harness = await RouterTestingHarness.create('/groups/42');
    const http = TestBed.inject(HttpTestingController);
    const root = harness.routeNativeElement!;
    http
      .expectOne(url + '/42')
      .flush({ ...group, membership: 'owner' }, { headers: { ETag: version } });
    harness.detectChanges();
    http.expectOne(url + '/42/members').flush({ items: [ownerMember], nextCursor: null });
    http.expectOne(url + '/42/join-requests').flush({ items: [], nextCursor: null });
    expect(root.querySelector('a[href="/groups/42/edit"]')).not.toBeNull();
    expect(button(root, 'Eliminar grupo').closest('details')?.open).toBe(false);
    button(root, 'Eliminar grupo').closest('details')!.open = true;
    button(root, 'Eliminar grupo').click();
    harness.detectChanges();
    http.expectNone({ method: 'DELETE', url: url + '/42' });
    const finished = nextNavigation();
    confirmDialog().click();
    const removal = http.expectOne({ method: 'DELETE', url: url + '/42' });
    expect(removal.request.headers.get('If-Match')).toBe(version);
    removal.flush(null, { status: 204, statusText: 'No Content' });
    await finished;
    harness.detectChanges();
    http.expectOne(url + '/classification').flush(catalog);
    http.expectOne(url).flush({ items: [], nextCursor: null });
    harness.detectChanges();
    expect(harness.routeNativeElement?.querySelector('h1')?.textContent).toBe('Grupos');
  });
});

function nextNavigation(): Promise<NavigationEnd> {
  return firstValueFrom(
    TestBed.inject(Router).events.pipe(filter((event) => event instanceof NavigationEnd)),
  );
}

function button(root: HTMLElement, title: string): HTMLButtonElement {
  return Array.from(root.querySelectorAll('button')).find(
    (item) => item.textContent?.trim() === title,
  )!;
}

function confirmDialog(): HTMLButtonElement {
  return document.querySelector<HTMLButtonElement>(
    'app-group-confirmation [data-action="confirm"]',
  )!;
}

function changeField(root: HTMLElement, name: string, value: string, event: string): void {
  const field = root.querySelector<HTMLInputElement>(`[formcontrolname="${name}"]`)!;
  field.value = value;
  field.dispatchEvent(new Event(event, { bubbles: true }));
}

function checkbox(root: HTMLElement, value: string): HTMLInputElement {
  return root.querySelector<HTMLInputElement>(`input[type="checkbox"][value="${value}"]`)!;
}

function submit(root: HTMLElement): void {
  root
    .querySelector('form')!
    .dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
}
