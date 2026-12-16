import { Routes } from '@angular/router';
import { authGuard } from './core/guards/auth-guard';
import { guestGuard } from './core/guards/guest-guard';
import { roleGuard } from './core/guards/role-guard';

export const routes: Routes = [
  {
    path: 'preguntas-frecuentes',
    loadComponent: () => import('./features/help/faq').then((m) => m.FaqPage),
  },
  {
    path: 'terminos-y-condiciones',
    loadComponent: () => import('./features/auth/terms-page').then((m) => m.TermsPage),
  },
  {
    path: 'politica-de-privacidad',
    data: { privacy: true },
    loadComponent: () => import('./features/auth/terms-page').then((m) => m.TermsPage),
  },
  {
    path: 'account/terms',
    canActivate: [authGuard],
    data: { acceptance: true },
    loadComponent: () => import('./features/auth/terms-page').then((m) => m.TermsPage),
  },
  {
    path: 'account/close',
    canActivate: [authGuard],
    loadComponent: () => import('./features/profile/close-account').then((m) => m.CloseAccount),
  },
  {
    path: 'confirm-email',
    loadComponent: () =>
      import('./features/auth/confirm-email').then((m) => m.ConfirmEmailComponent),
  },
  {
    path: 'reset-password',
    loadComponent: () =>
      import('./features/auth/reset-password').then((m) => m.ResetPasswordComponent),
  },
  {
    path: 'auth/forgot-password',
    canActivate: [guestGuard],
    loadComponent: () =>
      import('./features/auth/forgot-password').then((m) => m.ForgotPasswordComponent),
  },
  // /feed could become the authenticated home; keep the existing default for now.
  { path: '', pathMatch: 'full', redirectTo: 'library' },
  {
    path: 'plans',
    loadComponent: () => import('./features/subscriptions/plans').then((m) => m.PlansPage),
  },
  {
    path: 'subscription',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/subscriptions/account-subscription').then(
        (m) => m.AccountSubscriptionPage,
      ),
  },
  {
    path: 'feed',
    canActivate: [authGuard],
    loadComponent: () => import('./features/feed/feed').then((m) => m.FeedComponent),
  },
  {
    path: 'entries/:id',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/timeline/entry-detail').then((m) => m.EntryDetailComponent),
  },
  {
    path: 'auth/login',
    canActivate: [guestGuard],
    runGuardsAndResolvers: 'always',
    data: { mode: 'login' },
    loadComponent: () => import('./features/auth/register').then((m) => m.RegisterComponent),
  },
  {
    path: 'auth/register',
    canActivate: [guestGuard],
    runGuardsAndResolvers: 'always',
    data: { mode: 'register' },
    loadComponent: () => import('./features/auth/register').then((m) => m.RegisterComponent),
  },
  {
    path: 'games/local/:gameId/reviews',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/reviews/game-reviews').then((m) => m.GameReviewsComponent),
  },
  {
    path: 'games/:externalId/reviews',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/reviews/game-reviews').then((m) => m.GameReviewsComponent),
  },
  {
    path: 'games',
    canActivate: [authGuard],
    loadComponent: () => import('./features/games/games').then((m) => m.GamesComponent),
  },
  {
    path: 'reports/games/trending',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/reports/game-trends-report').then((m) => m.GameTrendsReportPage),
  },
  {
    path: 'reports/reviews/ranking',
    canActivate: [authGuard],
    data: { global: true },
    loadComponent: () =>
      import('./features/reports/review-engagement-report').then(
        (m) => m.ReviewEngagementReportPage,
      ),
  },
  {
    path: 'reports/reviews',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/reports/review-engagement-report').then(
        (m) => m.ReviewEngagementReportPage,
      ),
  },
  {
    path: 'reports',
    canActivate: [authGuard],
    loadComponent: () => import('./features/reports/reports-home').then((m) => m.ReportsHome),
  },
  {
    path: 'library/statistics/progress',
    canActivate: [authGuard],
    data: { report: 'progress' },
    loadComponent: () =>
      import('./features/reports/outcome-report').then((m) => m.OutcomeReportPage),
  },
  {
    path: 'library/statistics/activity',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/reports/activity-report').then((m) => m.ActivityReportPage),
  },
  {
    path: 'library/statistics',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/reports/library-report').then((m) => m.LibraryReportPage),
  },
  {
    path: 'library',
    canActivate: [authGuard],
    loadComponent: () => import('./features/library/library').then((m) => m.LibraryComponent),
  },
  {
    path: 'profile',
    canActivate: [authGuard],
    loadComponent: () => import('./features/profile/profile').then((m) => m.ProfileComponent),
  },
  {
    path: 'people',
    canActivate: [authGuard],
    loadComponent: () => import('./features/people/people').then((m) => m.PeopleComponent),
  },
  {
    path: 'notifications',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/notifications/notifications-center').then(
        (m) => m.NotificationsCenterComponent,
      ),
  },
  {
    path: 'notifications/preferences',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/notifications/notification-preferences').then(
        (m) => m.NotificationPreferencesComponent,
      ),
  },
  {
    path: 'friends',
    canActivate: [authGuard],
    loadComponent: () => import('./features/friends/friends').then((m) => m.FriendsComponent),
  },
  {
    path: 'groups',
    canActivate: [authGuard],
    loadComponent: () => import('./features/groups/groups').then((m) => m.GroupsComponent),
  },
  {
    path: 'groups/new',
    canActivate: [authGuard],
    loadComponent: () => import('./features/groups/group-form').then((m) => m.GroupFormComponent),
  },
  {
    path: 'groups/:id/edit',
    canActivate: [authGuard],
    loadComponent: () => import('./features/groups/group-form').then((m) => m.GroupFormComponent),
  },
  {
    path: 'groups/:id',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/groups/group-detail').then((m) => m.GroupDetailComponent),
  },
  {
    path: 'profile/settings/privacy',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/profile/privacy-settings').then((m) => m.PrivacySettingsComponent),
  },
  {
    path: 'profile/settings/blocked',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/blocks/blocked-users').then((m) => m.BlockedUsersComponent),
  },
  {
    path: 'profile/:username/library',
    canActivate: [authGuard],
    loadComponent: () => import('./features/library/library').then((m) => m.LibraryComponent),
  },
  {
    path: 'profile/:username/friends',
    canActivate: [authGuard],
    loadComponent: () => import('./features/friends/friends').then((m) => m.FriendsComponent),
  },
  {
    path: 'profile/:username',
    canActivate: [authGuard],
    loadComponent: () => import('./features/profile/profile').then((m) => m.ProfileComponent),
  },
  {
    path: 'account/sanctions',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/moderation/account-sanctions').then((m) => m.AccountSanctionsPage),
  },
  {
    path: 'account/moderation',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/moderation/account-moderation').then((m) => m.AccountModerationPage),
  },
  {
    path: 'admin/moderation/sanctions',
    canActivate: [authGuard, roleGuard],
    data: { minRole: 'Admin' },
    loadComponent: () =>
      import('./features/moderation/manage-sanctions').then((m) => m.ManageSanctionsPage),
  },
  {
    path: 'moderation',
    canActivate: [authGuard, roleGuard],
    data: { minRole: 'Moderator' },
    loadComponent: () =>
      import('./features/moderation/moderation-queue').then((m) => m.ModerationQueuePage),
  },
  {
    path: 'moderation/cases/:id',
    canActivate: [authGuard, roleGuard],
    data: { minRole: 'Moderator' },
    loadComponent: () =>
      import('./features/moderation/moderation-case').then((m) => m.ModerationCasePage),
  },
  {
    path: 'admin/moderation/analyses',
    canActivate: [authGuard, roleGuard],
    data: { minRole: 'Admin' },
    loadComponent: () =>
      import('./features/moderation/moderation-analyses').then((m) => m.ModerationAnalysesPage),
  },
  {
    path: 'admin/moderation/policy',
    canActivate: [authGuard, roleGuard],
    data: { minRole: 'Admin' },
    loadComponent: () =>
      import('./features/moderation/moderation-policy').then((m) => m.ModerationPolicyPage),
  },
  {
    path: 'admin/moderation/decisions',
    canActivate: [authGuard, roleGuard],
    data: { minRole: 'Admin' },
    loadComponent: () =>
      import('./features/moderation/moderation-audit').then((m) => m.ModerationAuditPage),
  },
  {
    path: 'admin/reports/reviews',
    pathMatch: 'full',
    redirectTo: '/reports/reviews/ranking',
  },
  {
    path: 'admin/reports/premium-funnel',
    canActivate: [authGuard, roleGuard],
    data: { minRole: 'Admin', report: 'premium' },
    loadComponent: () =>
      import('./features/reports/outcome-report').then((m) => m.OutcomeReportPage),
  },
  {
    path: 'admin/reports/recommendations',
    canActivate: [authGuard, roleGuard],
    data: { minRole: 'Admin', report: 'recommendations' },
    loadComponent: () =>
      import('./features/reports/outcome-report').then((m) => m.OutcomeReportPage),
  },
  {
    path: 'admin/reports/moderation',
    canActivate: [authGuard, roleGuard],
    data: { minRole: 'Admin' },
    loadComponent: () =>
      import('./features/reports/moderation-metrics-report').then(
        (m) => m.ModerationMetricsReportPage,
      ),
  },
  {
    path: 'admin/reports/subscriptions',
    canActivate: [authGuard, roleGuard],
    data: { minRole: 'Admin' },
    loadComponent: () =>
      import('./features/reports/subscription-metrics-report').then(
        (m) => m.SubscriptionMetricsReportPage,
      ),
  },
  {
    path: 'admin/reports/users',
    canActivate: [authGuard, roleGuard],
    data: { minRole: 'Admin' },
    loadComponent: () =>
      import('./features/reports/user-activity-report').then((m) => m.UserActivityReportPage),
  },
  {
    path: 'admin/roles',
    canActivate: [authGuard, roleGuard],
    data: { minRole: 'Admin' },
    loadComponent: () => import('./features/admin/roles').then((m) => m.AdminRolesComponent),
  },
  {
    path: 'access-denied',
    loadComponent: () =>
      import('./shared/components/access-denied/access-denied').then(
        (m) => m.AccessDeniedComponent,
      ),
  },
  {
    path: '**',
    loadComponent: () =>
      import('./shared/components/not-found/not-found').then((m) => m.NotFoundComponent),
  },
];
