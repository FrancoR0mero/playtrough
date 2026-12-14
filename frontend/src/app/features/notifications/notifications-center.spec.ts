import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import { NotificationItem, NotificationPage, NotificationsApi } from './notifications-api';
import { NotificationsCenterComponent } from './notifications-center';
import { NotificationsState } from './notifications-state';

describe('NotificationsCenterComponent', () => {
  const item: NotificationItem = {
    id: '42',
    createdAt: '2026-11-20T00:00:00Z',
    readAt: null,
    message: 'Hay actividad en un grupo.',
    destination: '/groups/2',
  };
  const page: NotificationPage = { items: [item], nextCursor: 'older', readCutoff: 'cutoff' };
  const empty: NotificationPage = { items: [], nextCursor: null, readCutoff: null };

  function setup(initial = of(page)) {
    const list = vi.fn().mockReturnValue(initial);
    const read = vi.fn().mockReturnValue(of(undefined));
    const readAll = vi.fn().mockReturnValue(of({ unreadCount: 0 }));
    const changes = new Subject<number>();
    const refresh = vi.fn(() => changes.next(1));
    const markOpened = vi.fn();
    TestBed.configureTestingModule({
      imports: [NotificationsCenterComponent],
      providers: [
        provideRouter([]),
        { provide: NotificationsApi, useValue: { list, read, readAll } },
        {
          provide: NotificationsState,
          useValue: { account: signal(1), unreadCount: signal(2), changes, refresh, markOpened },
        },
      ],
    });
    const fixture = TestBed.createComponent(NotificationsCenterComponent);
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    const button = (label: string) =>
      [...root.querySelectorAll('button')].find((element) => element.textContent.trim() === label)!;
    return { fixture, root, button, list, read, readAll, refresh, markOpened };
  }

  beforeEach(() => vi.useFakeTimers());
  afterEach(() => {
    TestBed.resetTestingModule();
    vi.useRealTimers();
  });

  it('preserves the received requests tab in a notification link', () => {
    const { root, markOpened } = setup(
      of({
        ...page,
        items: [{ ...item, destination: '/friends?tab=received' }],
      }),
    );
    expect(root.querySelector('li a')?.getAttribute('href')).toBe('/friends?tab=received');
    const link = root.querySelector<HTMLAnchorElement>('li a')!;
    vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    link.click();
    expect(markOpened).toHaveBeenCalledWith('42');
  });

  it('shows essential notices without a destination and lets the holder mark them as read', () => {
    const { root, button, read } = setup(
      of({
        ...empty,
        items: [
          { ...item, message: 'Tu suscripción venció.', destination: null },
          {
            ...item,
            id: '43',
            message: 'Se resolvió tu apelación de moderación.',
            destination: null,
          },
        ],
      }),
    );
    expect(root.querySelectorAll('li a')).toHaveLength(0);
    expect(root.textContent).toContain('Tu suscripción venció.');
    expect(root.textContent).toContain('Se resolvió tu apelación de moderación.');
    button('Marcar como leída').click();
    expect(read).toHaveBeenCalledWith('42');
  });

  it('appends older rows, links accessible resources and keeps the first page cutoff for bulk read', async () => {
    const { fixture, root, button, list, readAll, refresh } = setup();
    expect(root.querySelector('li a')?.getAttribute('href')).toBe('/groups/2');
    expect(root.querySelector('a[href="/notifications/preferences"]')?.textContent).toContain(
      'Preferencias',
    );
    const older = {
      ...empty,
      items: [{ ...item, id: '41', destination: null, message: 'Aviso sin detalles' }],
    };
    list.mockReturnValueOnce(of(older));
    const more = button('Cargar anteriores');
    more.focus();
    more.click();
    fixture.detectChanges();
    expect(list).toHaveBeenLastCalledWith('older');
    expect(root.querySelectorAll('li')).toHaveLength(2);
    expect(root.querySelectorAll('li a')).toHaveLength(1);
    expect((document.activeElement as HTMLElement).dataset['notificationId']).toBe('41');

    list.mockReturnValueOnce(of(page)).mockReturnValueOnce(of(older));
    button('Marcar todas como leídas').click();
    expect(readAll).toHaveBeenCalledWith('cutoff');
    expect(refresh).toHaveBeenCalledOnce();
    await vi.advanceTimersByTimeAsync(60);
    fixture.detectChanges();
    expect(list).toHaveBeenLastCalledWith('older');
    expect(root.querySelectorAll('li')).toHaveLength(2);
    expect(button('Marcar como leída')).toBeUndefined();
  });

  it('keeps the rendered rows when a background refresh fails', async () => {
    const { fixture, root, list, refresh } = setup();
    list.mockReturnValueOnce(throwError(() => new Error('offline')));
    refresh();
    await vi.advanceTimersByTimeAsync(60);
    fixture.detectChanges();
    expect(root.querySelector('li')?.textContent).toContain(item.message);
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('No pudimos actualizar');
  });

  it('shows a load failure, retries, and uses the refreshed page after an individual read', async () => {
    const { fixture, root, button, list, read } = setup(throwError(() => new Error('offline')));
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('No pudimos cargar');
    list.mockReturnValueOnce(of(page));
    button('Reintentar').click();
    await vi.advanceTimersByTimeAsync(60);
    fixture.detectChanges();
    expect(root.querySelector('[role="alert"]')).toBeNull();

    list.mockReturnValueOnce(of({ ...page, items: [{ ...item, readAt: item.createdAt }] }));
    button('Marcar como leída').click();
    expect(read).toHaveBeenCalledWith('42');
    await vi.advanceTimersByTimeAsync(60);
    fixture.detectChanges();
    expect(button('Marcar como leída')).toBeUndefined();
  });
});
