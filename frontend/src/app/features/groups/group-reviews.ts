import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  afterNextRender,
  inject,
  input,
  OnInit,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { PremiumBadgeComponent } from '../../shared/components/premium-badge/premium-badge';
import { UserAvatarComponent } from '../../shared/components/user-avatar/user-avatar';
import { GameImageComponent } from '../games/game-image';
import { ReviewContentComponent } from '../reviews/review-content';
import { ReportContentComponent } from '../reports/report-content';
import { AuthService } from '../auth/services/auth';
import { GroupReview, GroupsApi } from './groups-api';

const REVIEWS_PER_PAGE = 6;

@Component({
  selector: 'app-group-reviews',
  imports: [
    RouterLink,
    GameImageComponent,
    UserAvatarComponent,
    ReviewContentComponent,
    ReportContentComponent,
    PremiumBadgeComponent,
  ],
  templateUrl: './group-reviews.html',
  styleUrl: '../../shared/components/premium-badge/premium-themes.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class GroupReviewsComponent implements OnInit {
  readonly groupId = input.required<number>();
  readonly accessLost = output<void>();
  private readonly api = inject(GroupsApi);
  protected readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly title = viewChild.required<ElementRef<HTMLHeadingElement>>('title');
  private pageCursors: (number | null)[] = [null];
  private requestedPage = 0;

  protected readonly items = signal<GroupReview[]>([]);
  protected readonly pageIndex = signal(0);
  protected readonly hasNextPage = signal(false);
  protected readonly loading = signal(false);
  protected readonly error = signal('');

  ngOnInit(): void {
    this.load();
  }

  protected changePage(offset: -1 | 1): void {
    this.load(this.pageIndex() + offset);
  }

  protected retry(): void {
    this.load(this.requestedPage);
  }

  private load(pageIndex = 0): void {
    const cursor = this.pageCursors[pageIndex];
    if (this.loading() || cursor === undefined) return;
    this.requestedPage = pageIndex;
    this.loading.set(true);
    this.error.set('');
    this.api
      .reviews(this.groupId(), cursor, REVIEWS_PER_PAGE)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (page) => {
          const pageChanged = this.pageIndex() !== pageIndex;
          this.pageCursors.length = pageIndex + 1;
          if (page.nextCursor !== null) this.pageCursors.push(page.nextCursor);
          this.items.set(page.items);
          this.pageIndex.set(pageIndex);
          this.hasNextPage.set(page.nextCursor !== null);
          this.loading.set(false);
          if (pageChanged) {
            afterNextRender(() => this.title().nativeElement.focus(), { injector: this.injector });
          }
        },
        error: (response: HttpErrorResponse) => {
          this.loading.set(false);
          if (response.status === 404) {
            this.items.set([]);
            this.pageCursors = [null];
            this.pageIndex.set(0);
            this.hasNextPage.set(false);
            this.error.set('Las reseñas ya no están disponibles.');
            this.accessLost.emit();
          } else {
            this.error.set('No pudimos cargar las reseñas.');
          }
        },
      });
  }
}
