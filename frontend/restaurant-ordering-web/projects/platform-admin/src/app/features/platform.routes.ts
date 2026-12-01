import { Routes } from '@angular/router';
import { platformFeatures } from './platform-features';

export const platformRoutes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
  ...platformFeatures.map((feature) => ({
    path: feature.path,
    data: { feature },
    loadComponent: feature.path === 'dashboard'
      ? () => import('./dashboard/dashboard-page').then((module) => module.DashboardPage)
      : () => import('./feature-placeholder').then((module) => module.FeaturePlaceholder),
  })),
  { path: '**', redirectTo: '/404' },
];
