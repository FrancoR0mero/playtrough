import { DialogModule } from '@angular/cdk/dialog';
import {
  ApplicationConfig,
  importProvidersFrom,
  inject,
  provideAppInitializer,
  provideBrowserGlobalErrorListeners,
} from '@angular/core';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { routes } from './app.routes';
import { jwtInterceptor } from './core/interceptors/jwt-interceptor';
import { AuthService } from './features/auth/services/auth';

export const appConfig: ApplicationConfig = {
  providers: [
    importProvidersFrom(DialogModule),
    provideBrowserGlobalErrorListeners(),
    provideAppInitializer(() => {
      inject(AuthService);
    }),
    provideRouter(routes),
    provideHttpClient(withInterceptors([jwtInterceptor])),
  ],
};
