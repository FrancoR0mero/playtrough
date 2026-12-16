import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { Observable, of, Subject, throwError } from 'rxjs';
import { AuthService } from '../auth/services/auth';
import { ChatMessage, GroupChatConnection } from './group-chat-connection';
import { GroupChatComponent } from './group-chat';
import { ChatHistoryPage, ChatHistoryQuery, GroupsApi } from './groups-api';

const message: ChatMessage = {
  id: '47',
  groupId: 42,
  authorId: 7,
  username: 'julieta',
  text: 'Hola 🎮',
  createdAt: '2026-11-19T12:00:00Z',
};
const removedAt = '2026-11-19T12:01:00Z';

describe('Group live chat', () => {
  async function setup(
    initial: Observable<ChatHistoryPage> = of({ items: [], nextCursor: null, through: '0' }),
  ) {
    const events = new Map<string, (value: ChatMessage | number | string[]) => void>();
    const connection = {
      on: vi.fn((name: string, callback: (value: ChatMessage | number | string[]) => void) =>
        events.set(name, callback),
      ),
      onclose: vi.fn(),
      onreconnecting: vi.fn(),
      onreconnected: vi.fn(),
      start: vi.fn().mockResolvedValue(undefined),
      stop: vi.fn().mockResolvedValue(undefined),
      invoke: vi.fn().mockResolvedValue(undefined),
    };
    const history = vi
      .fn((_group: number, query?: ChatHistoryQuery): Observable<ChatHistoryPage> =>
        of({
          items: [],
          nextCursor: null,
          through: query && 'after' in query ? query.after : null,
        }),
      )
      .mockReturnValueOnce(initial);
    const states = vi.fn((_group: number, ids: string[]) =>
      of(ids.map((id) => ({ id, removedAt: null as string | null }))),
    );
    const remove = vi.fn((_group: number, id: string) => of({ id, removedAt }));
    TestBed.configureTestingModule({
      providers: [
        { provide: GroupChatConnection, useValue: { create: () => connection } },
        { provide: AuthService, useValue: { currentUser: () => ({ id: 7 }) } },
        {
          provide: GroupsApi,
          useValue: { chatHistory: history, chatMessageStates: states, removeChatMessage: remove },
        },
      ],
    });
    const fixture = TestBed.createComponent(GroupChatComponent);
    const root = fixture.nativeElement as HTMLElement;
    const accessLost = vi.fn();
    fixture.componentInstance.accessLost.subscribe(accessLost);
    fixture.componentRef.setInput('groupId', 42);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const textarea = root.querySelector('textarea')!;
    const button = () => root.querySelector<HTMLButtonElement>('button[type="submit"]')!;
    const submit = () =>
      root.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    return {
      fixture,
      root,
      textarea,
      button,
      submit,
      connection,
      events,
      accessLost,
      history,
      states,
      remove,
    };
  }

  it('preserves the draft and reuses the same send ID when delivery is uncertain', async () => {
    const { fixture, root, textarea, button, submit, connection, events } = await setup();
    expect(connection.invoke).toHaveBeenCalledWith('JoinGroup', 42);
    expect(button().disabled).toBe(true);
    textarea.value = '  Hola 🎮 ';
    textarea.dispatchEvent(new Event('input', { bubbles: true }));
    fixture.detectChanges();

    connection.invoke.mockRejectedValueOnce(new Error('chat_rate_limited'));
    button().focus();
    submit();
    await fixture.whenStable();
    fixture.detectChanges();
    const first = connection.invoke.mock.calls[1];
    expect(first[0]).toBe('SendMessage');
    expect(first[3]).toBe('Hola 🎮');
    expect(root.textContent).toContain('Esperá unos segundos');
    expect(textarea.value).toContain('Hola 🎮');
    expect(button().textContent).toContain('Reintentar envío');
    expect(document.activeElement).toBe(textarea);

    connection.invoke.mockResolvedValueOnce(message);
    submit();
    await fixture.whenStable();
    events.get('MessageCreated')!(message);
    fixture.detectChanges();
    expect(connection.invoke.mock.calls[2]).toEqual(first);
    expect(root.querySelectorAll('[role="log"] li')).toHaveLength(1);
    expect(textarea.value).toBe('');
  });

  it('clears the retry if a late confirmation arrives for the restored draft', async () => {
    const { fixture, root, textarea, submit, connection, events } = await setup();
    textarea.value = 'Hola 🎮';
    textarea.dispatchEvent(new Event('input', { bubbles: true }));
    connection.invoke.mockRejectedValueOnce(new Error('Envío sin confirmar'));
    submit();
    await fixture.whenStable();
    fixture.detectChanges();
    const [, , id] = connection.invoke.mock.calls[1];
    expect(textarea.value).toBe('Hola 🎮');
    events.get('MessageCreated')!({ ...message, clientMessageId: id });
    fixture.detectChanges();
    expect(textarea.value).toBe('');
    expect(root.querySelector('#group-chat-send-error')).toBeNull();
  });

  it('renders Premium in history and live messages and clears it when recovery returns no theme', async () => {
    const { fixture, root, history, events, connection } = await setup(
      of({
        items: [{ ...message, premiumTheme: 'nebula' }],
        nextCursor: null,
        through: message.id,
      }),
    );
    const row = (id: string) => root.querySelector(`[data-message-id="${id}"]`)!;
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(
        row(message.id)?.querySelector('[data-premium-theme="nebula"] app-premium-badge'),
      ).toBeTruthy();
    });

    events.get('MessageCreated')!({ ...message, id: '48', premiumTheme: 'solar' });
    fixture.detectChanges();
    expect(
      row('48').querySelector('[data-premium-theme="solar"] app-premium-badge'),
    ).not.toBeNull();

    connection.onreconnecting.mock.calls[0][0]();
    history.mockReturnValueOnce(of({ items: [], nextCursor: null, through: '48' }));
    await connection.onreconnected.mock.calls[0][0]();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(row(message.id).querySelector('app-premium-badge')).toBeNull();
    expect(row('48').querySelector('app-premium-badge')).toBeNull();
  });

  it('shows the connected members and reports drafting without sending the text', async () => {
    const { fixture, root, textarea, connection } = await setup();
    connection.invoke.mockImplementation(async (method) =>
      method === 'GetPresence'
        ? [
            { userId: 7, username: 'julieta', isTyping: false },
            { userId: 8, username: 'ana', isTyping: true },
          ]
        : undefined,
    );
    textarea.value = 'Borrador privado';
    textarea.dispatchEvent(new Event('input', { bubbles: true }));
    await vi.waitFor(() => expect(connection.invoke).toHaveBeenCalledWith('SetTyping', 42, true));
    textarea.dispatchEvent(new Event('blur'));
    expect(connection.invoke).toHaveBeenCalledWith('SetTyping', 42, false);
    expect(connection.invoke.mock.calls.flat()).not.toContain('Borrador privado');

    await vi.waitFor(() => expect(connection.invoke).toHaveBeenCalledWith('GetPresence', 42), {
      timeout: 3500,
    });
    fixture.detectChanges();
    expect(root.querySelector('summary')?.textContent).toContain('En el chat (2)');
    expect(root.querySelector('details')?.textContent).toContain('ana');
    expect(root.querySelector('[aria-live="polite"]')?.textContent).toContain(
      'ana está escribiendo',
    );
  });

  it('queues the message when the browser goes offline even if the hub was connected', async () => {
    const status = vi.spyOn(window.navigator, 'onLine', 'get').mockReturnValue(true);
    try {
      const { fixture, root, textarea, submit, connection, events } = await setup();
      status.mockReturnValue(false);
      window.dispatchEvent(new Event('offline'));
      textarea.value = 'Hola 🎮';
      textarea.dispatchEvent(new Event('input', { bubbles: true }));
      submit();
      fixture.detectChanges();
      expect(connection.stop).toHaveBeenCalledOnce();
      expect(connection.invoke.mock.calls.map(([method]) => method)).toEqual(['JoinGroup']);
      expect(root.querySelector('[data-delivery="pending"]')?.textContent).toContain(
        'En espera de conexión',
      );
      expect(root.querySelector('#group-chat-connection')?.textContent).toContain('Sin conexión');
      connection.invoke.mockImplementation(async (method) =>
        method === 'SendMessage' ? message : undefined,
      );
      status.mockReturnValue(true);
      window.dispatchEvent(new Event('online'));
      await vi.waitFor(() =>
        expect(connection.invoke).toHaveBeenCalledWith(
          'SendMessage',
          42,
          expect.any(String),
          'Hola 🎮',
        ),
      );
      fixture.detectChanges();
      expect(connection.invoke.mock.calls.map(([method]) => method)).toEqual([
        'JoinGroup',
        'JoinGroup',
        'SendMessage',
      ]);
      expect(root.querySelector('[data-delivery="pending"]')).toBeNull();
      expect(root.querySelector('[data-delivery="sent"]')?.textContent).toContain('✓');
      events.get('MessagesDelivered')!([message.id]);
      fixture.detectChanges();
      expect(root.querySelector('[data-delivery="delivered"]')?.textContent).toContain('✓✓');
    } finally {
      status.mockRestore();
    }
  });

  it('acknowledges incoming messages from both live delivery and history only once per tab', async () => {
    const incoming = { ...message, id: '46', authorId: 8 };
    const { connection, events } = await setup(
      of({ items: [incoming, message], nextCursor: null, through: '47' }),
    );
    events.get('MessageCreated')!(incoming);
    events.get('MessageCreated')!({ ...incoming, id: '48' });
    const acknowledged = () =>
      connection.invoke.mock.calls.flatMap(([method, , ids]) =>
        method === 'AcknowledgeMessages' ? (ids as string[]) : [],
      );
    await vi.waitFor(() => expect(acknowledged()).toEqual(['46', '48']));
    events.get('MessageCreated')!(incoming);
    await new Promise((resolve) => setTimeout(resolve, 75));
    expect(acknowledged()).toEqual(['46', '48']);
  });

  it('resubscribes after reconnect and clears displayed chat if access is revoked', async () => {
    const { fixture, root, connection, events, accessLost } = await setup();
    events.get('MessageCreated')!(message);
    fixture.detectChanges();
    expect(root.textContent).toContain('Hola 🎮');
    connection.onreconnecting.mock.calls[0][0]();
    fixture.detectChanges();
    expect(root.textContent).toContain('Reconectando');
    await connection.onreconnected.mock.calls[0][0]();
    fixture.detectChanges();
    expect(connection.invoke.mock.calls).toEqual([
      ['JoinGroup', 42],
      ['JoinGroup', 42],
    ]);

    events.get('ChatAccessRevoked')!(42);
    fixture.detectChanges();
    expect(root.textContent).toContain('Ya no tenés acceso');
    expect(root.textContent).not.toContain('Hola 🎮');
    expect(root.querySelector('textarea')).toBeNull();
    expect(connection.stop).toHaveBeenCalledOnce();
    expect(accessLost).toHaveBeenCalledOnce();
  });

  it('shows history recovery and flushes a queued message when synchronization finishes', async () => {
    const initial = new Subject<ChatHistoryPage>();
    const { fixture, root, textarea, submit, connection, history } = await setup(initial);
    await vi.waitFor(() => expect(history).toHaveBeenCalledWith(42, undefined));
    fixture.detectChanges();
    expect(root.querySelector('#group-chat-connection')?.textContent).toContain(
      'Recuperando mensajes',
    );
    textarea.value = 'Hola 🎮';
    textarea.dispatchEvent(new Event('input', { bubbles: true }));
    submit();
    fixture.detectChanges();
    expect(root.querySelector('[data-delivery="pending"]')?.textContent).toContain(
      'En espera del historial',
    );
    expect(connection.invoke).not.toHaveBeenCalledWith(
      'SendMessage',
      42,
      expect.any(String),
      'Hola 🎮',
    );
    connection.invoke.mockResolvedValueOnce(message);
    initial.next({ items: [], nextCursor: null, through: '0' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(connection.invoke).toHaveBeenCalledWith(
      'SendMessage',
      42,
      expect.any(String),
      'Hola 🎮',
    );
    expect(root.querySelector('#group-chat-connection')?.textContent).toContain('Conectado');
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(root.querySelector('[data-delivery="pending"]')).toBeNull();
    });
  });

  it('joins before reading history and merges overlapping live messages with older pages', async () => {
    const initial = new Subject<ChatHistoryPage>();
    const { fixture, root, connection, history, events } = await setup(initial);
    expect(connection.invoke).toHaveBeenCalledWith('JoinGroup', 42);
    expect(history).toHaveBeenCalledWith(42, undefined);
    events.get('MessageCreated')!(message);
    initial.next({ items: [{ ...message, id: '46' }, message], nextCursor: '46', through: '47' });
    await fixture.whenStable();
    fixture.detectChanges();
    const list = root.querySelector<HTMLElement>('[role="log"]')!;
    const anchor = list.querySelector<HTMLElement>('[data-message-id="46"] [data-history-anchor]')!;
    list.scrollTop = 30;
    vi.spyOn(anchor, 'getBoundingClientRect').mockImplementation(
      () => new DOMRect(0, list.querySelector('[data-message-id="44"]') ? 220 : 100, 100, 30),
    );
    history.mockReturnValueOnce(
      of({
        items: [
          { ...message, id: '44' },
          { ...message, id: '45' },
        ],
        nextCursor: null,
        through: null,
      }),
    );
    const loadOlder = [...root.querySelectorAll('button')].find(
      (item) => item.textContent?.trim() === 'Cargar mensajes anteriores',
    )!;
    loadOlder.focus();
    loadOlder.click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(history).toHaveBeenLastCalledWith(42, { before: '46' });
    expect([...list.querySelectorAll('li')].map((row) => row.dataset['messageId'])).toEqual([
      '44',
      '45',
      '46',
      '47',
    ]);
    expect(list.scrollTop).toBe(150);
    expect(document.activeElement).toBe(list);
  });

  it('separates days and offers a keyboard action for new messages while reading', async () => {
    const { fixture, root, events } = await setup(
      of({
        items: [{ ...message, createdAt: '2026-11-18T12:00:00Z' }],
        nextCursor: null,
        through: '47',
      }),
    );
    const log = root.querySelector<HTMLElement>('[role="log"]')!;
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(log.querySelector('[data-message-id="47"]')).not.toBeNull();
    });
    Object.defineProperties(log, {
      scrollHeight: { value: 800 },
      clientHeight: { value: 200 },
    });
    log.scrollTop = 0;
    events.get('MessageCreated')!({ ...message, id: '48', authorId: 8 });
    fixture.detectChanges();
    expect(log.scrollTop).toBe(0);
    expect(log.textContent).toContain('18/11/2026');
    expect(log.textContent).toContain('19/11/2026');
    const latest = [...root.querySelectorAll('button')].find(
      (item) => item.textContent?.trim() === '1 mensaje nuevo',
    )!;
    latest.focus();
    latest.click();
    fixture.detectChanges();
    expect(document.activeElement).toBe(log);
    expect(root.textContent).not.toContain('1 mensaje nuevo');
    expect(log.scrollTop).toBe(800);
  });

  it('recovers every page from the confirmed checkpoint even if live delivery already reached a newer ID', async () => {
    const { fixture, root, connection, history, events } = await setup(
      of({ items: [message], nextCursor: null, through: '47' }),
    );
    connection.onreconnecting.mock.calls[0][0]();
    events.get('MessageCreated')!({ ...message, id: '50' });
    history
      .mockReturnValueOnce(
        of({ items: [{ ...message, id: '48' }], nextCursor: '48', through: '50' }),
      )
      .mockReturnValueOnce(
        of({
          items: [
            { ...message, id: '49' },
            { ...message, id: '50' },
          ],
          nextCursor: null,
          through: '50',
        }),
      );
    await connection.onreconnected.mock.calls[0][0]();
    fixture.detectChanges();
    expect(history.mock.calls.slice(1)).toEqual([
      [42, { after: '47', through: undefined }],
      [42, { after: '48', through: '50' }],
    ]);
    expect(
      [...root.querySelectorAll<HTMLElement>('[data-message-id]')].map(
        (row) => row.dataset['messageId'],
      ),
    ).toEqual(['47', '48', '49', '50']);

    await connection.onreconnected.mock.calls[0][0]();
    expect(history).toHaveBeenLastCalledWith(42, { after: '50', through: undefined });
  });

  it('clears buffered messages when the history request detects revoked access', async () => {
    const { fixture, root, connection, history, accessLost } = await setup(
      of({ items: [message], nextCursor: null, through: '47' }),
    );
    history.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 404 })));
    await connection.onreconnected.mock.calls[0][0]();
    fixture.detectChanges();
    expect(root.querySelectorAll('[data-message-id]')).toHaveLength(0);
    expect(accessLost).toHaveBeenCalledOnce();
  });

  it('shows removal for authorized rows and asks for confirmation before deleting', async () => {
    const other = { ...message, authorId: 8, username: 'otro' };
    const { fixture, root, remove } = await setup(
      of({ items: [other], nextCursor: null, through: '47' }),
    );
    const action = () =>
      root.querySelector<HTMLButtonElement>('[aria-label="Retirar mensaje de otro"]');
    expect(action()).toBeNull();
    fixture.componentRef.setInput('owner', true);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(action()).not.toBeNull();
    action()!.click();
    fixture.detectChanges();
    expect(remove).not.toHaveBeenCalled();
    document
      .querySelector<HTMLButtonElement>('app-group-confirmation [data-action="cancel"]')!
      .click();
    expect(remove).not.toHaveBeenCalled();
    action()!.click();
    fixture.detectChanges();
    document
      .querySelector<HTMLButtonElement>('app-group-confirmation [data-action="confirm"]')!
      .click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(remove).toHaveBeenCalledWith(42, '47');
    expect(root.textContent).toContain('Mensaje retirado');
    expect(root.textContent).not.toContain('Hola 🎮');
  });

  it('revalidates messages older than the catch-up cursor and discards newly hidden rows', async () => {
    const hidden = { ...message, id: '46', text: 'Solo visible antes del bloqueo' };
    const { fixture, root, states, history, connection, events } = await setup(
      of({ items: [hidden, message], nextCursor: null, through: '47' }),
    );
    states.mockReturnValueOnce(of([{ id: '47', removedAt }]));
    await connection.onreconnected.mock.calls[0][0]();
    events.get('MessageCreated')!(message);
    fixture.detectChanges();
    expect(history).toHaveBeenLastCalledWith(42, { after: '47', through: undefined });
    expect(states).toHaveBeenCalledWith(42, ['46', '47']);
    expect(root.querySelectorAll('[data-message-id]')).toHaveLength(1);
    expect(root.textContent).toContain('Mensaje retirado');
    expect(root.textContent).not.toContain('Hola 🎮');
    expect(root.textContent).not.toContain(hidden.text);
  });

  it('does not restore text when a delayed creation event follows a live removal', async () => {
    const { fixture, root, events } = await setup();
    events.get('MessageRemoved')!({ ...message, text: null, removedAt });
    events.get('MessageCreated')!(message);
    fixture.detectChanges();
    expect(root.querySelectorAll('[data-message-id]')).toHaveLength(1);
    expect(root.textContent).toContain('Mensaje retirado');
    expect(root.textContent).not.toContain('Hola 🎮');
  });
});
