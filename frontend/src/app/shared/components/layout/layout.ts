import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet, isActive } from '@angular/router';
import { finalize } from 'rxjs';
import { AuthService } from '../../../features/auth/services/auth';
import { HasRoleDirective } from '../../directives/has-role';
import { MOBILE_MORE_ITEMS, NAVIGATION_ITEMS } from './layout-navigation';
import { RateLimitNoticeService } from '../../services/rate-limit-notice';
import { SiteFooterComponent } from './site-footer';
import { UserAvatarComponent } from '../user-avatar/user-avatar';
import { PeopleSearchComponent } from '../people-search/people-search';
import { FriendsState } from '../../../features/friends/services/friends-state';
import { NotificationsBellComponent } from '../../../features/notifications/notifications-bell';
import { RecommendationButton } from '../../../features/recommendations/recommendation-button';

@Component({
  selector: 'app-layout',
  host: {
    '(keydown.escape)': 'closeMenu(true)',
    '(document:click)': 'closeOutside($event)',
    '(document:focusin)': 'closeOutside($event)',
  },
  imports: [
    RouterOutlet,
    RouterLink,
    RouterLinkActive,
    HasRoleDirective,
    SiteFooterComponent,
    UserAvatarComponent,
    PeopleSearchComponent,
    NotificationsBellComponent,
    RecommendationButton,
  ],
  templateUrl: './layout.html',
  styleUrl: './layout.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LayoutComponent {
  protected readonly auth = inject(AuthService);
  protected readonly friends = inject(FriendsState);
  protected readonly rateLimitNotice = inject(RateLimitNoticeService);
  protected readonly loggingOut = signal(false);
  protected readonly openMenu = signal<'guest' | 'account' | 'more' | null>(null);
  protected readonly navigationItems = NAVIGATION_ITEMS.filter((item) => item.path !== '/profile');
  protected readonly moreItems = MOBILE_MORE_ITEMS;
  private readonly menuToggle = viewChild<ElementRef<HTMLButtonElement>>('menuToggle');
  private readonly accountToggle = viewChild<ElementRef<HTMLButtonElement>>('accountToggle');
  private readonly moreToggle = viewChild<ElementRef<HTMLButtonElement>>('moreToggle');
  private readonly main = viewChild<ElementRef<HTMLElement>>('main');
  private readonly router = inject(Router);
  protected readonly peopleDirectory = isActive('/people', this.router, {
    paths: 'exact',
    queryParams: 'ignored',
  });

  protected toggleMenu(menu: 'guest' | 'account' | 'more'): void {
    this.openMenu.update((open) => (open === menu ? null : menu));
  }

  protected closeMenu(restoreFocus = false): void {
    const wasOpen = this.openMenu();
    this.openMenu.set(null);
    if (!restoreFocus) return;
    const control =
      wasOpen === 'account'
        ? this.accountToggle()
        : wasOpen === 'more'
          ? this.moreToggle()
          : wasOpen === 'guest'
            ? this.menuToggle()
            : undefined;
    control?.nativeElement.focus();
  }

  protected closeOutside(event: Event): void {
    if (!this.openMenu()) return;
    const disclosure =
      event.target instanceof Element ? event.target.closest('[data-shell-disclosure]') : null;
    if (disclosure?.getAttribute('data-shell-disclosure') !== this.openMenu()) this.closeMenu();
  }

  protected skipToContent(event: MouseEvent): void {
    event.preventDefault();
    this.closeMenu();
    this.main()?.nativeElement.focus();
  }

  protected logout(): void {
    if (this.loggingOut()) return;
    this.loggingOut.set(true);
    this.auth
      .logout()
      .pipe(
        finalize(() => {
          this.closeMenu();
          this.loggingOut.set(false);
          // AuthService has already cleared the session. Start a fresh login without returnUrl.
          void this.router.navigateByUrl('/auth/login', { replaceUrl: true });
        }),
      )
      .subscribe();
  }
}
