export const ApplicationRoles = {
  RestaurantOwner: 'RestaurantOwner',
  RestaurantManager: 'RestaurantManager',
  KitchenManager: 'KitchenManager',
  PlatformAiUsageReader: 'PlatformAiUsageReader',
  PlatformAiBudgetAdministrator: 'PlatformAiBudgetAdministrator',
  PlatformAiBudgetReconciler: 'PlatformAiBudgetReconciler',
} as const;

export type ApplicationRole =
  (typeof ApplicationRoles)[keyof typeof ApplicationRoles];

export const platformAiRoles = [
  ApplicationRoles.PlatformAiUsageReader,
  ApplicationRoles.PlatformAiBudgetAdministrator,
  ApplicationRoles.PlatformAiBudgetReconciler,
] as const;

export const SUPPORTED_APPLICATION_ROLES: readonly ApplicationRole[] = [
  ApplicationRoles.RestaurantOwner,
  ApplicationRoles.RestaurantManager,
  ApplicationRoles.KitchenManager,
  ...platformAiRoles,
];

export function isApplicationRole(value: string): value is ApplicationRole {
  return (SUPPORTED_APPLICATION_ROLES as readonly string[]).includes(value);
}

export const AssignableStaffRoles = [
  ApplicationRoles.RestaurantManager,
  ApplicationRoles.KitchenManager,
] as const;

export type AssignableStaffRole = (typeof AssignableStaffRoles)[number];

export function isAssignableStaffRole(value: string): value is AssignableStaffRole {
  return (AssignableStaffRoles as readonly string[]).includes(value);
}

export function getDefaultRouteForRole(role: ApplicationRole): string {
  switch (role) {
    case ApplicationRoles.KitchenManager:
      return '/kitchen';
    case ApplicationRoles.RestaurantOwner:
    case ApplicationRoles.RestaurantManager:
      return '/admin/dashboard';
    case ApplicationRoles.PlatformAiUsageReader:
    case ApplicationRoles.PlatformAiBudgetAdministrator:
    case ApplicationRoles.PlatformAiBudgetReconciler:
      return '/platform/ai-operations';
    default:
      return '/login';
  }
}
