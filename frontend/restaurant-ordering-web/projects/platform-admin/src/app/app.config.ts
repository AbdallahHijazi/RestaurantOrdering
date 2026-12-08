import { ApplicationConfig } from '@angular/core';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { routes } from './app.routes';
import { providePlatformHttp } from './core/http/platform-http';

export const platformAppConfig: ApplicationConfig = {
  providers: [provideRouter(routes, withComponentInputBinding()), providePlatformHttp()],
};
