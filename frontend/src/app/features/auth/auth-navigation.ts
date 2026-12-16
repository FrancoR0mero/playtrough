import { PRIMARY_OUTLET, Router } from '@angular/router';

export const DEFAULT_AUTHENTICATED_ROUTE = '/library';

export const TERMS_ACCEPTANCE_ROUTE = '/account/terms';

export function termsRedirect(
  router: Router,
  url: string,
  version: string | null,
): ReturnType<Router['parseUrl']> | null {
  if (!version) return null;
  const segments = router.parseUrl(url).root.children[PRIMARY_OUTLET]?.segments;
  const path = segments?.map((segment) => segment.path).join('/');
  if (path === 'account/terms' || path === 'account/close' || path === 'subscription' || path === 'preguntas-frecuentes'
    || path === 'terminos-y-condiciones' || path === 'politica-de-privacidad') return null;
  return router.createUrlTree([TERMS_ACCEPTANCE_ROUTE], {
    queryParams: { returnUrl: authDestination(router, url) },
  });
}

export function authDestination(router: Router, returnUrl: string | null): string {
  if (
    !returnUrl ||
    !returnUrl.startsWith('/') ||
    returnUrl.startsWith('//') ||
    /[\\\s]/.test(returnUrl)
  ) {
    return DEFAULT_AUTHENTICATED_ROUTE;
  }
  try {
    const tree = router.parseUrl(returnUrl);
    const outlets = tree.root.children;
    const path = outlets[PRIMARY_OUTLET]?.segments[0]?.path.toLowerCase();
    if (
      path === 'auth' ||
      outlets[PRIMARY_OUTLET]?.segments.map((segment) => segment.path).join('/') ===
        'account/terms' ||
      Object.keys(outlets).some((outlet) => outlet !== PRIMARY_OUTLET)
    ) {
      return DEFAULT_AUTHENTICATED_ROUTE;
    }
    return router.serializeUrl(tree);
  } catch {
    return DEFAULT_AUTHENTICATED_ROUTE;
  }
}
