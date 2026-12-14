import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../../environments/environment';
import { GameCoversService } from './game-covers';

describe('GameCoversService', () => {
  const url = `${environment.apiUrl}/games/covers`;
  let http: HttpTestingController;
  let service: GameCoversService;

  beforeEach(() => {
    vi.useFakeTimers();
    vi.spyOn(document, 'hidden', 'get').mockReturnValue(false);
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    service = TestBed.inject(GameCoversService);
  });

  afterEach(() => {
    http.verify();
    TestBed.resetTestingModule();
    vi.restoreAllMocks();
    vi.useRealTimers();
  });

  it('batches visible games, shares a lookup and emits a recovered cover to each subscriber', () => {
    const first = vi.fn();
    const duplicate = vi.fn();
    const other = vi.fn();
    const watchers = [
      service.watch(8).subscribe(first),
      service.watch(8).subscribe(duplicate),
      service.watch(9).subscribe(other),
    ];
    vi.advanceTimersByTime(60);
    const initial = http.expectOne({ method: 'POST', url });
    expect(initial.request.body).toEqual({ gameIds: [8, 9], brokenGameIds: [] });
    initial.flush([
      { gameId: 8, coverUrl: null, checkAfterSeconds: 10 },
      { gameId: 9, coverUrl: '/covers/9.webp', checkAfterSeconds: 90 },
    ]);
    expect(first).toHaveBeenLastCalledWith(null);
    vi.advanceTimersByTime(10_000);
    const retry = http.expectOne(url);
    expect(retry.request.body.gameIds).toEqual([8]);
    retry.flush([{ gameId: 8, coverUrl: '/covers/8.webp', checkAfterSeconds: 180 }]);
    expect(first).toHaveBeenLastCalledWith('/covers/8.webp');
    expect(duplicate).toHaveBeenLastCalledWith('/covers/8.webp');
    expect(other).toHaveBeenCalledExactlyOnceWith('/covers/9.webp');
    watchers.forEach((watcher) => watcher.unsubscribe());
    vi.advanceTimersByTime(200_000);
    http.expectNone(url);
  });

  it('checks an expired cover and prioritizes a failed image before the next scheduled check', () => {
    const values = vi.fn();
    const watcher = service.watch(8).subscribe(values);
    vi.advanceTimersByTime(60);
    http.expectOne(url).flush([{ gameId: 8, coverUrl: '/old.webp', checkAfterSeconds: 10 }]);
    vi.advanceTimersByTime(10_000);
    http.expectOne(url).flush([{ gameId: 8, coverUrl: '/renewed.webp', checkAfterSeconds: 100 }]);
    expect(values).toHaveBeenLastCalledWith('/renewed.webp');
    service.markBroken(8, '/renewed.webp');
    vi.advanceTimersByTime(60);
    const retry = http.expectOne(url);
    expect(retry.request.body.brokenGameIds).toEqual([8]);
    retry.flush([{ gameId: 8, coverUrl: '/working.webp', checkAfterSeconds: 100 }]);
    expect(values).toHaveBeenLastCalledWith('/working.webp');
    watcher.unsubscribe();
  });
});
