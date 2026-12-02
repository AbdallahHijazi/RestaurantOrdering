import { Routes } from '@angular/router';
import { platformPermissionGuard } from '../core/guards/platform-access.guard';

export const platformRoutes: Routes = [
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
  { path: '**', redirectTo: '/404' },
];
