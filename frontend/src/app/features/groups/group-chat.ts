import { Dialog, DialogModule } from '@angular/cdk/dialog';
import { DatePipe, DOCUMENT } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  Injector,
  input,
  OnDestroy,
  OnInit,
  output,
  signal,
  viewChild,
  ElementRef,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { HubConnection } from '@microsoft/signalr';
import { filter, firstValueFrom, Subject, takeUntil } from 'rxjs';
import { normalizePlainText } from '../../shared/plain-text';
import { AuthService } from '../auth/services/auth';
import { ChatMessage, ChatParticipant, GroupChatConnection } from './group-chat-connection';
import { GroupConfirmation, GroupConfirmationComponent } from './group-confirmation';
import { ChatHistoryQuery, GroupsApi } from './groups-api';
import { ReportContentComponent } from '../reports/report-content';
import { PremiumBadgeComponent } from '../../shared/components/premium-badge/premium-badge';

@Component({
  selector: 'app-group-chat',
  imports: [
    DatePipe,
    DialogModule,
    ReactiveFormsModule,
    ReportContentComponent,
    PremiumBadgeComponent,
  ],
  templateUrl: './group-chat.html',
  styleUrls: ['./group-chat.css', '../../shared/components/premium-badge/premium-themes.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class GroupChatComponent implements OnInit, OnDestroy {
  readonly groupId = input.required<number>();
  readonly owner = input(false);
  readonly accessLost = output<void>();
  private readonly client = inject(GroupChatConnection);
  private readonly api = inject(GroupsApi);
  private readonly auth = inject(AuthService);
  private readonly dialog = inject(Dialog);
  private readonly injector = inject(Injector);
  private readonly browser = inject(DOCUMENT).defaultView;
  private readonly stopReads = new Subject<void>();
  private syncGeneration = 0;
  // Only the paginated HTTP response can confirm a continuous range of IDs.
  private checkpoint: string | null = null;
  private connection?: HubConnection;
  private draftAttempt?: { id: string; text: string };
  private stopping?: Promise<void>;
  private connecting = false;
  private reconnectRequested = false;
  private networkGeneration = 0;
  private receiptTimer?: ReturnType<typeof setTimeout>;
  private presenceTimer?: ReturnType<typeof setTimeout>;
  private presenceGeneration = 0;
  private typingStart?: ReturnType<typeof setTimeout>;
  private typingIdle?: ReturnType<typeof setTimeout>;
  private lastTyping = 0;
  private readonly receiptQueue = new Set<string>();
  private readonly acknowledged = new Set<string>();
  private readonly delivered = new Set<string>();
  private destroyed = false;
  private readonly log = viewChild<ElementRef<HTMLElement>>('messageLog');
  private readonly heading = viewChild<ElementRef<HTMLElement>>('chatHeading');
  private readonly latestButton = viewChild<ElementRef<HTMLButtonElement>>('latestButton');
  private readonly messageInput = viewChild<ElementRef<HTMLTextAreaElement>>('messageInput');

  protected readonly settings = { maxLength: 2000 };
  protected readonly draft = new FormControl('', { nonNullable: true });
  private readonly draftValue = toSignal(this.draft.valueChanges, { initialValue: '' });
  protected readonly clean = computed(() => normalizePlainText(this.draftValue()));
  protected readonly count = computed(() => Array.from(this.clean()).length);
  protected readonly rows = signal<ChatMessage[]>([]);
  protected readonly datedRows = computed(() => {
    let previousDay = '';
    return this.rows().map((message) => {
      const day = new Date(message.createdAt).toDateString();
      const startsDay = day !== previousDay;
      previousDay = day;
      return { message, startsDay };
    });
  });
  protected readonly unread = signal(0);
  protected readonly messageNotice = signal('');
  protected readonly historyNotice = signal('');
  protected readonly reachedStart = signal(false);
  protected readonly state = signal<
    'connecting' | 'ready' | 'reconnecting' | 'offline' | 'revoked'
  >('connecting');
  protected readonly error = signal('');
  protected readonly historyError = signal(false);
  protected readonly syncing = signal(false);
  protected readonly olderError = signal(false);
  protected readonly olderLoading = signal(false);
  protected readonly before = signal<string | null>(null);
  protected readonly sending = signal(false);
  protected readonly online = signal(this.browser?.navigator.onLine !== false);
  protected readonly pending = signal<{ id: string; text: string } | null>(null);
  protected readonly connectionLabel = computed(() => {
    switch (this.state()) {
      case 'connecting':
        return 'Conectando…';
      case 'reconnecting':
        return 'Reconectando…';
      case 'offline':
        return this.online() ? 'Chat desconectado' : 'Sin conexión';
      case 'revoked':
        return 'Ya no tenés acceso al chat';
      case 'ready':
        if (this.syncing()) return 'Recuperando mensajes…';
        return this.historyError() ? 'Conectado · historial incompleto' : 'Conectado';
    }
  });
  protected readonly pendingLabel = computed(() => {
    if (!this.online() || this.state() !== 'ready') return 'En espera de conexión';
    return this.syncing() && !this.sending() ? 'En espera del historial' : 'Enviando…';
  });
  protected readonly removing = signal<string | null>(null);
  protected readonly removalError = signal('');
  protected readonly userId = computed(() => this.auth.currentUser()?.id);
  protected readonly participants = signal<ChatParticipant[]>([]);
  protected readonly typingLabel = computed(() => {
    const names = this.participants().filter(
      (person) => person.isTyping && person.userId !== this.userId(),
    );
    if (!names.length) return '';
    if (names.length === 1) return `${names[0].username} está escribiendo…`;
    if (names.length === 2) return `${names[0].username} y ${names[1].username} están escribiendo…`;
    return `${names[0].username} y ${names.length - 1} personas más están escribiendo…`;
  });

  ngOnInit(): void {
    afterNextRender(
      () => {
        const heading = this.heading()?.nativeElement;
        heading?.scrollIntoView?.({ block: 'start' });
        heading?.focus({ preventScroll: true });
      },
      { injector: this.injector },
    );
    const connection = this.client.create();
    this.connection = connection;
    connection.on('MessageCreated', (message: ChatMessage) => this.receive(message));
    connection.on('MessageRemoved', (message: ChatMessage) => this.receive(message));
    connection.on('MessagesDelivered', (ids: string[]) => {
      if (!this.active() || !this.isOnline()) return;
      for (const id of ids) this.delivered.add(id);
      this.rows.update((rows) =>
        rows.map((row) => (this.delivered.has(row.id) ? { ...row, delivered: true } : row)),
      );
    });
    connection.on('ChatAccessRevoked', (groupId: number) => {
      if (groupId === this.groupId()) this.revoke();
    });
    connection.onreconnecting(() => {
      if (this.active() && this.isOnline()) {
        this.state.set('reconnecting');
        this.clearPresence();
      }
    });
    connection.onreconnected(() => this.subscribe(connection));
    connection.onclose(() => {
      if (this.active()) {
        this.state.set('offline');
        this.clearPresence();
      }
    });
    this.browser?.addEventListener('offline', this.goOffline);
    this.browser?.addEventListener('online', this.goOnline);
    void this.connect();
  }

  ngOnDestroy(): void {
    this.destroyed = true;
    this.clearPresence();
    this.browser?.removeEventListener('offline', this.goOffline);
    this.browser?.removeEventListener('online', this.goOnline);
    clearTimeout(this.receiptTimer);
    this.stopReads.next();
    this.stopReads.complete();
    void this.connection?.stop();
  }

  protected async connect(): Promise<void> {
    const connection = this.connection;
    if (!connection || !this.active() || this.connecting) return;
    if (!this.isOnline()) {
      this.state.set('offline');
      return;
    }
    this.connecting = true;
    const generation = this.networkGeneration;
    try {
      if (this.stopping) await this.stopping;
      if (!this.active() || !this.isOnline() || generation !== this.networkGeneration) return;
      this.state.set('connecting');
      await connection.start();
      if (generation === this.networkGeneration) await this.subscribe(connection);
    } catch {
      if (this.active()) this.state.set('offline');
    } finally {
      this.connecting = false;
      if (this.reconnectRequested) {
        this.reconnectRequested = false;
        if (this.state() === 'offline') void this.connect();
      }
    }
  }

  protected send(trigger: HTMLButtonElement): void {
    if (
      !this.active() ||
      this.pending() ||
      this.count() < 1 ||
      this.count() > this.settings.maxLength
    )
      return;
    if (trigger.ownerDocument.activeElement === trigger)
      this.messageInput()?.nativeElement.focus({ preventScroll: true });
    const text = this.clean();
    const attempt =
      this.draftAttempt?.text === text ? this.draftAttempt : { id: crypto.randomUUID(), text };
    this.draftAttempt = attempt;
    this.pending.set(attempt);
    this.stopTyping();
    this.draft.reset();
    this.error.set('');
    if (!this.isOnline()) this.goOffline();
    void this.flushPending();
  }

  private async flushPending(): Promise<void> {
    const connection = this.connection;
    const attempt = this.pending();
    if (
      !connection ||
      !attempt ||
      this.sending() ||
      this.syncing() ||
      this.state() !== 'ready' ||
      !this.isOnline()
    )
      return;
    this.sending.set(true);
    try {
      const message = await connection.invoke<ChatMessage>(
        'SendMessage',
        this.groupId(),
        attempt.id,
        attempt.text,
      );
      if (!this.active()) return;
      this.merge([message]);
      this.completeAttempt(attempt.id);
    } catch (error) {
      if (!this.active() || this.pending()?.id !== attempt.id) return;
      if (this.hasCode(error, 'chat_not_available')) this.revoke();
      else if (!this.isOnline() || this.state() !== 'ready') {
        // A reconnect retries the same UUID, even if the first attempt reached the API.
      } else if (this.hasCode(error, 'chat_rate_limited')) {
        this.restoreDraft(attempt.text);
        this.error.set(
          'Enviaste muchos mensajes seguidos. Esperá unos segundos y volvé a intentar.',
        );
      } else if (this.hasCode(error, 'chat_invalid_message')) {
        this.restoreDraft(attempt.text);
        this.error.set('Revisá que el mensaje tenga entre 1 y 2.000 caracteres.');
      } else {
        this.restoreDraft(attempt.text);
        this.error.set('No se confirmó el envío. Podés volver a intentarlo.');
      }
    } finally {
      this.sending.set(false);
      if (this.active() && this.pending() && this.state() === 'ready') void this.flushPending();
    }
  }

  private restoreDraft(text: string): void {
    this.pending.set(null);
    this.draft.setValue(text);
  }

  private completeAttempt(id: string): void {
    if (this.pending()?.id === id) this.pending.set(null);
    if (this.draftAttempt?.id !== id) return;
    if (this.error()) {
      if (this.draft.value === this.draftAttempt.text) this.draft.reset();
      this.error.set('');
    }
    this.draftAttempt = undefined;
  }

  private isOnline(): boolean {
    return this.online() && this.browser?.navigator.onLine !== false;
  }

  private readonly goOffline = () => {
    if (!this.active() || (!this.online() && this.state() === 'offline')) return;
    this.online.set(false);
    this.state.set('offline');
    this.clearPresence();
    this.networkGeneration++;
    this.syncGeneration++;
    this.syncing.set(false);
    clearTimeout(this.receiptTimer);
    this.receiptTimer = undefined;
    this.stopping = this.connection?.stop().catch(() => undefined);
  };

  private readonly goOnline = () => {
    if (!this.active()) return;
    this.online.set(true);
    if (this.state() !== 'offline') return;
    if (this.connecting) this.reconnectRequested = true;
    else void this.connect();
  };

  protected canRemove(message: ChatMessage): boolean {
    return !message.removedAt && (this.owner() || message.authorId === this.userId());
  }

  protected confirmRemoval(message: ChatMessage): void {
    if (!this.canRemove(message) || !this.active() || this.removing() !== null) return;
    this.dialog
      .open<boolean, GroupConfirmation>(GroupConfirmationComponent, {
        data: {
          title: 'Retirar mensaje',
          message: 'El texto se reemplazará por un aviso de retirada para los miembros del grupo.',
          label: 'Retirar mensaje',
        },
        ariaLabelledBy: 'group-confirmation-title',
        ariaDescribedBy: 'group-confirmation-description',
      })
      .closed.pipe(filter(Boolean), takeUntil(this.stopReads))
      .subscribe(() => void this.removeMessage(message));
  }

  private async removeMessage(message: ChatMessage): Promise<void> {
    if (!this.active() || this.removing() !== null || !this.canRemove(message)) return;
    this.removing.set(message.id);
    this.removalError.set('');
    try {
      const state = await firstValueFrom(
        this.api.removeChatMessage(this.groupId(), message.id).pipe(takeUntil(this.stopReads)),
        { defaultValue: null },
      );
      if (state?.removedAt && this.active() && this.rows().some((row) => row.id === state.id))
        this.receive({ ...message, text: null, removedAt: state.removedAt });
    } catch (error) {
      if (!this.active()) return;
      this.removalError.set('No pudimos retirar el mensaje. Volvé a intentarlo.');
      if (error instanceof HttpErrorResponse && error.status === 404) await this.syncHistory();
    } finally {
      this.removing.set(null);
    }
  }

  private async subscribe(connection: HubConnection): Promise<void> {
    if (!this.active() || !this.isOnline()) return;
    const generation = this.networkGeneration;
    try {
      const people = await connection.invoke<ChatParticipant[]>('JoinGroup', this.groupId());
      if (!this.active() || !this.isOnline() || generation !== this.networkGeneration) return;
      this.state.set('ready');
      this.participants.set(people ?? []);
      this.schedulePresence();
      await this.syncHistory();
      this.scheduleReceipts();
    } catch (error) {
      if (!this.active() || generation !== this.networkGeneration) return;
      if (this.hasCode(error, 'chat_not_available')) this.revoke();
      else {
        await connection.stop();
        if (this.active()) this.state.set('offline');
      }
    }
  }

  protected noteTyping(text: string): void {
    if (this.error() && normalizePlainText(text) !== this.draftAttempt?.text) this.error.set('');
    if (!text.trim()) {
      this.stopTyping();
      return;
    }
    if (this.state() !== 'ready' || !this.isOnline()) return;
    clearTimeout(this.typingIdle);
    this.typingIdle = setTimeout(() => this.stopTyping(), 3000);
    if (this.typingStart !== undefined || Date.now() - this.lastTyping < 1000) return;
    this.typingStart = setTimeout(() => {
      this.typingStart = undefined;
      this.lastTyping = Date.now();
      this.publishTyping(true);
    }, 250);
  }

  protected stopTyping(send = true): void {
    clearTimeout(this.typingStart);
    clearTimeout(this.typingIdle);
    this.typingStart = undefined;
    this.typingIdle = undefined;
    if (send && this.lastTyping) this.publishTyping(false);
    this.lastTyping = 0;
  }

  private publishTyping(typing: boolean): void {
    if (this.state() === 'ready' && this.isOnline())
      void this.connection?.invoke('SetTyping', this.groupId(), typing).catch(() => undefined);
  }

  private clearPresence(): void {
    this.presenceGeneration++;
    clearTimeout(this.presenceTimer);
    this.presenceTimer = undefined;
    this.participants.set([]);
    this.stopTyping(false);
  }

  private schedulePresence(): void {
    const connection = this.connection;
    if (
      !connection ||
      this.presenceTimer !== undefined ||
      !this.active() ||
      this.state() !== 'ready'
    )
      return;
    const generation = this.presenceGeneration;
    this.presenceTimer = setTimeout(async () => {
      try {
        const people = await connection.invoke<ChatParticipant[] | null>(
          'GetPresence',
          this.groupId(),
        );
        if (generation === this.presenceGeneration && this.state() === 'ready' && people)
          this.participants.set(people);
      } catch (error) {
        if (generation === this.presenceGeneration && this.state() === 'ready') {
          this.participants.set([]);
          if (this.hasCode(error, 'chat_not_available')) this.revoke();
        }
      } finally {
        if (generation === this.presenceGeneration && this.presenceTimer !== undefined) {
          this.presenceTimer = undefined;
          this.schedulePresence();
        }
      }
    }, 2000);
  }

  protected async syncHistory(): Promise<void> {
    if (!this.active()) return;
    const generation = ++this.syncGeneration;
    const current = () => this.active() && this.syncGeneration === generation;
    this.syncing.set(true);
    this.historyError.set(false);
    try {
      if (this.checkpoint === null) {
        const page = await this.readHistory();
        if (!page || !current()) return;
        if (page.through === null) throw new Error('Missing chat checkpoint');
        this.merge(page.items);
        this.before.set(page.nextCursor);
        this.checkpoint = page.through;
        return;
      }
      let through: string | undefined;
      let after = this.checkpoint;
      for (;;) {
        const page = await this.readHistory({ after, through });
        if (!page || !current()) return;
        if (page.through === null || page.nextCursor === after)
          throw new Error('Invalid chat recovery page');
        this.merge(page.items, 'incoming');
        through = page.through;
        if (page.nextCursor === null) {
          this.checkpoint = through;
          await this.reconcileMessages(current);
          return;
        }
        after = page.nextCursor;
        this.checkpoint = after;
      }
    } catch (error) {
      if (current()) {
        if (error instanceof HttpErrorResponse && error.status === 404) this.revoke();
        else this.historyError.set(true);
      }
    } finally {
      if (current()) {
        this.syncing.set(false);
        void this.flushPending();
      }
    }
  }

  protected async loadOlder(trigger: HTMLButtonElement): Promise<void> {
    const before = this.before();
    if (!before || this.olderLoading() || this.syncing() || this.state() !== 'ready') return;
    const generation = this.syncGeneration;
    const focused = trigger.ownerDocument.activeElement === trigger;
    this.olderLoading.set(true);
    this.olderError.set(false);
    this.historyNotice.set('');
    try {
      const page = await this.readHistory({ before });
      if (!page || !this.active() || generation !== this.syncGeneration) return;
      const added = this.merge(page.items, 'older');
      this.before.set(page.nextCursor);
      this.reachedStart.set(page.nextCursor === null);
      this.historyNotice.set(
        added ? `Mensajes anteriores cargados: ${added}.` : 'Llegaste al inicio del historial.',
      );
      if (focused && page.nextCursor === null) {
        afterNextRender(
          () => {
            const { activeElement, body } = trigger.ownerDocument;
            if (activeElement === trigger || activeElement === body)
              this.log()?.nativeElement.focus({ preventScroll: true });
          },
          { injector: this.injector },
        );
      }
    } catch (error) {
      if (this.active() && generation === this.syncGeneration) {
        if (error instanceof HttpErrorResponse && error.status === 404) this.revoke();
        else {
          this.olderError.set(true);
          this.historyNotice.set('No pudimos cargar los mensajes anteriores. Podés reintentar.');
        }
      }
    } finally {
      this.olderLoading.set(false);
    }
  }

  protected goToLatest(): void {
    const log = this.log()?.nativeElement;
    if (!log) return;
    log.scrollTop = log.scrollHeight;
    this.clearUnread(log);
  }

  protected updateReadingPosition(): void {
    const log = this.log()?.nativeElement;
    if (log && this.isNearEnd(log)) this.clearUnread(log);
  }

  private clearUnread(log: HTMLElement): void {
    if (this.latestButton()?.nativeElement === log.ownerDocument.activeElement)
      log.focus({ preventScroll: true });
    this.unread.set(0);
  }

  private isNearEnd(log: HTMLElement): boolean {
    return log.scrollHeight - log.scrollTop - log.clientHeight < 80;
  }

  private readHistory(query?: ChatHistoryQuery) {
    return firstValueFrom(
      this.api.chatHistory(this.groupId(), query).pipe(takeUntil(this.stopReads)),
      { defaultValue: null },
    );
  }

  private receive(message: ChatMessage): void {
    if (this.active() && this.isOnline()) this.merge([message], 'incoming');
  }

  private scheduleReceipts(delay = 50): void {
    if (
      this.receiptTimer !== undefined ||
      !this.receiptQueue.size ||
      this.state() !== 'ready' ||
      !this.isOnline()
    )
      return;
    this.receiptTimer = setTimeout(() => {
      this.receiptTimer = undefined;
      void this.flushReceipts();
    }, delay);
  }

  private async flushReceipts(): Promise<void> {
    if (!this.connection || !this.active() || this.state() !== 'ready' || !this.isOnline()) return;
    const ids = [...this.receiptQueue].slice(0, 100);
    if (!ids.length) return;
    for (const id of ids) {
      this.receiptQueue.delete(id);
      this.acknowledged.add(id);
    }
    let delay = 50;
    try {
      await this.connection.invoke('AcknowledgeMessages', this.groupId(), ids);
    } catch {
      for (const id of ids) {
        this.acknowledged.delete(id);
        this.receiptQueue.add(id);
      }
      delay = 1000;
    }
    if (this.active()) this.scheduleReceipts(delay);
  }

  private async reconcileMessages(current: () => boolean): Promise<void> {
    const ids = this.rows().map((message) => message.id);
    for (let offset = 0; offset < ids.length; offset += 100) {
      const batch = ids.slice(offset, offset + 100);
      const states = await firstValueFrom(
        this.api.chatMessageStates(this.groupId(), batch).pipe(takeUntil(this.stopReads)),
        { defaultValue: null },
      );
      if (!states || !current()) return;
      const checked = new Set(batch);
      const visible = new Map(states.map((state) => [state.id, state]));
      this.rows.update((rows) =>
        rows
          .filter((row) => !checked.has(row.id) || visible.has(row.id))
          .map((row) => {
            const state = visible.get(row.id);
            if (!state) return row;
            const removedAt = row.removedAt ?? state.removedAt;
            const delivered = row.delivered || state.delivered;
            if (delivered) this.delivered.add(row.id);
            return {
              ...row,
              removedAt,
              delivered,
              text: removedAt ? null : row.text,
              premiumTheme: removedAt ? null : (state.premiumTheme ?? null),
            };
          }),
      );
    }
  }

  private merge(
    messages: ChatMessage[],
    direction: 'initial' | 'older' | 'incoming' = 'initial',
  ): number {
    const stored = new Map(this.rows().map((item) => [item.id, item]));
    let added = 0;
    let newIncoming = 0;
    let latestIncoming: ChatMessage | undefined;
    let changed = false;
    for (const message of messages) {
      if (message.groupId !== this.groupId()) continue;
      if (message.authorId === this.userId() && message.clientMessageId)
        this.completeAttempt(message.clientMessageId);
      if (
        message.authorId !== this.userId() &&
        !message.removedAt &&
        !this.acknowledged.has(message.id)
      )
        this.receiptQueue.add(message.id);
      if (message.delivered) this.delivered.add(message.id);
      const existing = stored.get(message.id);
      if (!existing) {
        added++;
        if (!message.removedAt && message.authorId !== this.userId()) {
          newIncoming++;
          latestIncoming = message;
        }
      }
      if (
        !existing ||
        (message.removedAt && !existing.removedAt) ||
        (!existing.removedAt &&
          (message.premiumTheme ?? null) !== (existing.premiumTheme ?? null)) ||
        (this.delivered.has(message.id) && !existing.delivered)
      ) {
        const newest = existing?.removedAt ? existing : message;
        stored.set(message.id, {
          ...newest,
          delivered: this.delivered.has(message.id),
          premiumTheme: newest.removedAt ? null : (newest.premiumTheme ?? null),
        });
        changed = true;
      }
    }
    this.scheduleReceipts();
    if (!changed) return 0;
    const log = this.log()?.nativeElement;
    const prepend = direction === 'older';
    const anchor =
      prepend && log
        ? Array.from(log.querySelectorAll<HTMLElement>('[data-history-anchor]')).find(
            (item) => item.getBoundingClientRect().bottom > log.getBoundingClientRect().top,
          )
        : undefined;
    const anchorOffset =
      anchor && log ? anchor.getBoundingClientRect().top - log.getBoundingClientRect().top : 0;
    const nearEnd = log && this.isNearEnd(log);
    if (log && direction === 'incoming' && latestIncoming) {
      if (!nearEnd) this.unread.update((count) => count + newIncoming);
      this.messageNotice.set(
        nearEnd && newIncoming === 1
          ? `${latestIncoming.username}: ${latestIncoming.text}`
          : `Mensajes nuevos: ${nearEnd ? newIncoming : this.unread()}.`,
      );
    }
    this.rows.set(
      [...stored.values()].sort((a, b) => a.id.length - b.id.length || a.id.localeCompare(b.id)),
    );
    if (log && (anchor || (!prepend && nearEnd))) {
      afterNextRender(
        () => {
          if (!this.active()) return;
          if (anchor) {
            const offset = anchor.getBoundingClientRect().top - log.getBoundingClientRect().top;
            log.scrollTop += offset - anchorOffset;
          } else log.scrollTop = log.scrollHeight;
        },
        { injector: this.injector },
      );
    }
    return added;
  }

  private revoke(): void {
    if (!this.active()) return;
    this.state.set('revoked');
    this.clearPresence();
    this.stopReads.next();
    this.syncing.set(false);
    this.historyError.set(false);
    this.removalError.set('');
    this.olderError.set(false);
    this.before.set(null);
    this.rows.set([]);
    this.unread.set(0);
    this.reachedStart.set(false);
    this.historyNotice.set('');
    this.messageNotice.set('');
    this.pending.set(null);
    this.receiptQueue.clear();
    this.acknowledged.clear();
    this.delivered.clear();
    clearTimeout(this.receiptTimer);
    this.draft.reset();
    this.draftAttempt = undefined;
    void this.connection?.stop();
    this.accessLost.emit();
  }

  private active(): boolean {
    return !this.destroyed && this.state() !== 'revoked';
  }

  private hasCode(error: unknown, code: string): boolean {
    return error instanceof Error && error.message.includes(code);
  }
}
