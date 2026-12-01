export type TextDirection = 'rtl' | 'ltr';

/** Admin shell UI — fixed ar/en dictionaries only. */
export type AdminUiLocale = 'ar' | 'en';

/** Restaurant content locales — dynamic codes from API (ar, en, fr, de, …). */
export type ContentLocale = string;

/** @deprecated Use AdminUiLocale for admin UI; ContentLocale for menu content. */
export type SupportedLocale = AdminUiLocale;

export interface LocaleMetadata {
  code: string;
  displayName: string;
  nativeName: string;
  direction: TextDirection;
}

export interface RestaurantSupportedLocale {
  code: string;
  isEnabled: boolean;
  isPubliclyActive?: boolean;
  sortOrder: number;
}

export type LanguagePreparationAction = 'prepare' | 'resume' | 'activate' | 'deactivate';
export type LanguagePreparationState = 'Active' | 'Preparing' | 'Ready' | 'Exceptions' | 'Unavailable' | 'Interrupted' | 'Disabled';

export interface LanguagePreparationCounts {
  total: number;
  published: number;
  original: number;
  pending: number;
  running: number;
  review: number;
  failed: number;
  outdated: number;
  missing: number;
  safeFallback: number;
}

export interface LanguagePreparation {
  code: string;
  state: LanguagePreparationState;
  enabled: boolean;
  publiclyActive: boolean;
  sizesScanned: boolean;
  canActivate: boolean;
  canActivateWithFallback: boolean;
  canResume: boolean;
  lastScheduledAt: string | null;
  counts: LanguagePreparationCounts | null;
}

export interface RestaurantLocaleSettings {
  defaultLocale: string;
  translationMode: string;
  supportedLocales: RestaurantSupportedLocale[];
  availableLocales: LocaleMetadata[];
  canManageLocales: boolean;
  validatedAutoPublishAvailable?: boolean;
}

export interface UpdateRestaurantLocaleSettingsPayload {
  defaultLocale: string;
  translationMode: string;
  supportedLocales: RestaurantSupportedLocale[];
}

export interface PublicMenuLocaleContext {
  requestedLocale: string | null;
  resolvedLocale: string;
  fallbackApplied: boolean;
  direction: TextDirection;
}

export interface LocalizedText {
  ar?: string | null;
  en?: string | null;
}
