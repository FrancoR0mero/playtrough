import { DOCUMENT } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { DestroyRef, Injectable, inject } from '@angular/core';
import { Observable, ReplaySubject } from 'rxjs';
import { environment } from '../../../../environments/environment';
import { RateLimitError } from '../../../core/http/rate-limit-error';

interface GameCover {
  gameId: number;
  coverUrl: string | null;
  checkAfterSeconds: number | null;
}

interface WatchedCover {
  updates: ReplaySubject<string | null>;
  viewers: number;
  due: number;
  brokenUrl?: string;
}

const BATCH_DELAY_MS = 60;
const BATCH_SIZE = 40;
const FAILED_CHECK_DELAY_MS = 30_000;

@Injectable({ providedIn: 'root' })
export class GameCoversService {
  private readonly http = inject(HttpClient);
  private readonly document = inject(DOCUMENT);
  private readonly watched = new Map<number, WatchedCover>();
  private timer?: ReturnType<typeof setTimeout>;
  private inFlight = false;
  private retryAt = 0;
  private readonly visibilityChanged = () => this.schedule();

  constructor() {
    this.document.addEventListener('visibilitychange', this.visibilityChanged);
    inject(DestroyRef).onDestroy(() => {
      clearTimeout(this.timer);
      this.document.removeEventListener('visibilitychange', this.visibilityChanged);
    });
  }

  watch(gameId: number): Observable<string | null> {
    return new Observable((subscriber) => {
      let cover = this.watched.get(gameId);
      if (!cover) {
        cover = { updates: new ReplaySubject(1), viewers: 0, due: Date.now() };
        this.watched.set(gameId, cover);
      }
      cover.viewers++;
      const subscription = cover.updates.subscribe(subscriber);
      this.schedule();
      return () => {
        subscription.unsubscribe();
        if (--cover.viewers === 0) this.watched.delete(gameId);
        this.schedule();
      };
    });
  }

  markBroken(gameId: number, url: string): void {
    const cover = this.watched.get(gameId);
    if (!cover || cover.brokenUrl === url) return;
    cover.brokenUrl = url;
    cover.due = Date.now();
    this.schedule();
  }

  markLoaded(gameId: number, url: string): void {
    const cover = this.watched.get(gameId);
    if (cover?.brokenUrl === url) cover.brokenUrl = undefined;
  }

  private schedule(): void {
    clearTimeout(this.timer);
    if (this.inFlight || this.document.hidden) return;
    let earliest = Infinity;
    for (const cover of this.watched.values()) earliest = Math.min(earliest, cover.due);
    if (Number.isFinite(earliest)) {
      const delay = Math.max(BATCH_DELAY_MS, earliest - Date.now(), this.retryAt - Date.now());
      this.timer = setTimeout(() => this.fetch(), delay);
    }
  }

  private fetch(): void {
    const now = Date.now();
    const batch = [...this.watched.entries()]
      .filter(([, cover]) => cover.due <= now)
      .sort(([, left], [, right]) => left.due - right.due)
      .slice(0, BATCH_SIZE);
    if (!batch.length) {
      this.schedule();
      return;
    }
    this.inFlight = true;
    const gameIds = batch.map(([id]) => id);
    const broken = new Map(batch.map(([id, cover]) => [id, cover.brokenUrl]));
    const brokenGameIds = gameIds.filter((id) => broken.get(id));
    this.http
      .post<GameCover[]>(`${environment.apiUrl}/games/covers`, { gameIds, brokenGameIds })
      .subscribe({
        next: (results) => {
          const byId = new Map(results.map((result) => [result.gameId, result]));
          for (const [id, cover] of batch) {
            const result = byId.get(id);
            if (this.watched.get(id) !== cover) continue;
            const newlyBroken = cover.brokenUrl && cover.brokenUrl !== broken.get(id);
            cover.due = newlyBroken
              ? Date.now()
              : result?.checkAfterSeconds == null
                ? Infinity
                : Date.now() + result.checkAfterSeconds * 1000;
            if (!result) continue;
            if (result.coverUrl && result.coverUrl !== cover.brokenUrl && !newlyBroken)
              cover.brokenUrl = undefined;
            cover.updates.next(result.coverUrl);
          }
          this.inFlight = false;
          this.schedule();
        },
        error: (error: unknown) => {
          const backoff =
            error instanceof RateLimitError
              ? error.retryAfterSeconds * 1000
              : FAILED_CHECK_DELAY_MS;
          this.retryAt = Date.now() + backoff;
          this.inFlight = false;
          this.schedule();
        },
      });
  }
}
