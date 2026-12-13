import { AppRole } from '../../../core/authorization/roles';

export interface NavigationItem {
  readonly label: string;
  readonly path: string;
  readonly minRole: AppRole;
  readonly enabled: boolean;
}

// Visibility improves UX; the backend is responsible for enforcing permissions.
export const NAVIGATION_ITEMS: readonly NavigationItem[] = [
  { label: 'Inicio', path: '/feed', minRole: 'User', enabled: true },
  { label: 'Juegos', path: '/games', minRole: 'User', enabled: true },
  { label: 'Mi biblioteca', path: '/library', minRole: 'User', enabled: true },
  { label: 'Reportes', path: '/reports', minRole: 'User', enabled: true },
  { label: 'Amigos', path: '/friends', minRole: 'User', enabled: true },
  { label: 'Grupos', path: '/groups', minRole: 'User', enabled: true },
  { label: 'Mi perfil', path: '/profile', minRole: 'User', enabled: true },
  { label: 'Roles', path: '/admin/roles', minRole: 'Admin', enabled: true },
  // Enable only when a protected content moderation route and screen exist.
  { label: 'Moderación', path: '/moderation', minRole: 'Moderator', enabled: false },
];

export const MOBILE_MORE_ITEMS = NAVIGATION_ITEMS.filter((item) =>
  ['/groups', '/reports', '/admin/roles', '/moderation'].includes(item.path),
);
