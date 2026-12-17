import { Dialog, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, input, signal } from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { merge } from 'rxjs';
import { UserAvatarComponent } from '../../shared/components/user-avatar/user-avatar';
import { FriendsService } from '../friends/services/friends';
import { GameDetailComponent } from '../games/game-detail';
import { GameImageComponent } from '../games/game-image';
import { GameSummary } from '../games/models/game';
import { LibraryService } from '../library/services/library';
import { TimelineEntryDto } from '../timeline/models/timeline';
import { TimelineService } from '../timeline/services/timeline';

@Component({
  selector: 'app-feed-playing',
  imports: [RouterLink, GameImageComponent, UserAvatarComponent],
  templateUrl: './feed-playing.html',
  host: { class: 'block min-w-0' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FeedPlayingComponent {
  readonly refreshKey = input(0);
  private readonly revision = signal(0);
  private readonly timeline = inject(TimelineService);
  private readonly dialogs = inject(Dialog);
  private readonly destroy = inject(DestroyRef);
  private preview?: DialogRef<void, GameDetailComponent>;

  protected readonly playing = rxResource({
    params: () => ({ revision: this.revision(), refreshKey: this.refreshKey() }),
    stream: () => this.timeline.getFeedPlaying(),
  });

  constructor() {
    merge(inject(FriendsService).changes$, inject(LibraryService).changes$)
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.revision.update((revision) => revision + 1));
    this.destroy.onDestroy(() => this.preview?.close());
  }

  protected openGame(game: TimelineEntryDto['game'], origin: HTMLButtonElement): void {
    if (this.preview) return;
    this.preview = this.dialogs.open<void, GameSummary, GameDetailComponent>(GameDetailComponent, {
      data: { ...game, platforms: [] },
      ariaModal: true,
      ariaLabelledBy: 'game-detail-title',
      autoFocus: '[data-action="close"]',
      restoreFocus: origin,
      width: '100vw',
      maxWidth: '64rem',
    });
    this.preview.closed.pipe(takeUntilDestroyed(this.destroy)).subscribe(() => {
      this.preview = undefined;
    });
  }
}
