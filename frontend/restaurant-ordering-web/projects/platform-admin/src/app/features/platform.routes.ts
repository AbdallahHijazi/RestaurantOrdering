import { Routes } from '@angular/router';
import { platformPermissionGuard } from '../core/guards/platform-access.guard';

const commercialKinds = ['restaurants', 'customers', 'plans', 'subscriptions'] as const;
const commercialRoutes: Routes = commercialKinds.flatMap(kind =>
  (kind === 'plans' ? [kind] : [kind, kind + '/:id']).map(path => ({
    path,
    data: { commercialKind: kind },
    canMatch: [platformPermissionGuard('platform.commercial.' + kind)],
    loadComponent: () => import('./commercial/commercial-page').then(module => module.CommercialPage),
  })),
);

export const platformRoutes: Routes = [
  {
    path: 'support',
    canMatch: [platformPermissionGuard('platform.support.read')],
    loadComponent: () => import('./support/support-page').then(module => module.SupportPage),
  },
  {
    path: 'support/:id',
    canMatch: [platformPermissionGuard('platform.support.read')],
    loadComponent: () => import('./support/support-page').then(module => module.SupportPage),
  },
  {
    path: 'domains',
    canMatch: [platformPermissionGuard('platform.domains.read')],
    loadComponent: () => import('./domains/domains-page').then(module => module.DomainsPage),
  },
  {
    path: 'notifications',
    canMatch: [platformPermissionGuard('platform.notifications.read')],
    loadComponent: () => import('./team/notification-page').then(module => module.NotificationPage),
  },
  {
    path: 'team-roles',
    canMatch: [platformPermissionGuard('platform.team.read')],
    loadComponent: () => import('./team/team-page').then(module => module.TeamPage),
  },
  {
    path: 'account-security',
    canMatch: [platformPermissionGuard('platform.profile.read')],
    loadComponent: () => import('./team/account-security-page').then(module => module.AccountSecurityPage),
  },
  { path: '', pathMatch: 'full', redirectTo: 'profile' },
  {
    path: 'dashboard',
    canMatch: [platformPermissionGuard('platform.dashboard.view', '/api/v1/platform/dashboard')],
    loadComponent: () => import('./dashboard/dashboard-page').then((module) => module.DashboardPage),
  },
  {
    path: 'profile',
    canMatch: [platformPermissionGuard('platform.profile.read')],
    loadComponent: () => import('./profile/platform-profile-page').then((module) => module.PlatformProfilePage),
  },
  {
    path: 'ai-operations',
    canMatch: [platformPermissionGuard('platform.ai.read')],
    loadComponent: () => import('./ai-operations/ai-operations-page').then((module) => module.AiOperationsPage),
  },
  ...['payments', 'invoices', 'payments/:id', 'invoices/:id', 'financial-reports', 'customers/:customerId/finance'].map(path => ({
    path,
    data: { financeKind: path.split('/')[0] },
    canMatch: [platformPermissionGuard('platform.finance.read')],
    loadComponent: () => import('./finance/finance-page').then(module => module.FinancePage),
  })),
  ...commercialRoutes,
  { path: '**', redirectTo: '/404' },
];
