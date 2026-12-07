import { Routes } from '@angular/router';
import { platformAccessGuard } from './core/guards/platform-access.guard';

const loadStatusPage = () => import('./shared/status-page').then((module) => module.StatusPage);

export const routes: Routes = [
  {
    path: 'set-password',
    data: { accepting: true },
    loadComponent: () => import('./features/team/account-security-page').then(module => module.AccountSecurityPage),
  },
  {
    path: '',
    pathMatch: 'full',
    loadComponent: () => import('./features/foundation/foundation-page').then((module) => module.FoundationPage),
  },
  {
    path: 'login',
    loadComponent: () => import('./layouts/platform-auth-layout').then((module) => module.PlatformAuthLayout),
    children: [
      {
        path: '',
        loadComponent: () => import('./features/login/login-page').then((module) => module.LoginPage),
      },
    ],
  },
  {
    path: 'admin',
    canMatch: [platformAccessGuard],
    loadComponent: () => import('./layouts/platform-shell-layout').then((module) => module.PlatformShellLayout),
    loadChildren: () => import('./features/platform.routes').then((module) => module.platformRoutes),
  },
  { path: '403', loadComponent: loadStatusPage, data: { code: '403' } },
  { path: '404', loadComponent: loadStatusPage, data: { code: '404' } },
  {
    path: 'access-unavailable',
    loadComponent: () => import('./shared/platform-access-unavailable-page').then(module => module.PlatformAccessUnavailablePage),
  },
  { path: '**', loadComponent: loadStatusPage, data: { code: '404' } },
];
