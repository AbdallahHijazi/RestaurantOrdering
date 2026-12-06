export const shellGroups = ['overview', 'management', 'finance', 'operations', 'administration'] as const;

export const shellCopy = {
  en: {
    brand: 'Nexus OS', overview: 'Overview', management: 'Management', finance: 'Finance',
    operations: 'Operations', administration: 'Administration', navigation: 'Platform navigation',
    unavailable: 'Unavailable', expand: 'Expand sidebar', collapse: 'Collapse sidebar',
    open: 'Open navigation', close: 'Close navigation', breadcrumb: 'Breadcrumb', language: 'Language',
    account: 'Account', profile: 'Profile', logout: 'Sign out', pending: 'Signing out…',
    failed: 'Unable to sign out. Please try again.', skip: 'Skip to main content',
  },
  ar: {
    brand: 'نكسس OS', overview: 'نظرة عامة', management: 'الإدارة', finance: 'المالية',
    operations: 'العمليات', administration: 'إدارة النظام', navigation: 'تنقّل المنصة',
    unavailable: 'غير متاح', expand: 'توسيع القائمة الجانبية', collapse: 'طي القائمة الجانبية',
    open: 'فتح قائمة التنقّل', close: 'إغلاق قائمة التنقّل', breadcrumb: 'مسار التنقّل', language: 'اللغة',
    account: 'الحساب', profile: 'الملف الشخصي', logout: 'تسجيل الخروج', pending: 'جارٍ تسجيل الخروج…',
    failed: 'تعذّر تسجيل الخروج. حاول مجدداً.', skip: 'انتقل إلى المحتوى',
  },
} as const;

// Compact line icons keep destinations identifiable in the collapsed rail.
export const shellIcons = {
  'ai-operations': 'M3 17h4l3-10 4 13 3-8h4',
  dashboard: 'M3 3h7v7H3z M14 3h7v7h-7z M3 14h7v7H3z M14 14h7v7h-7z',
  restaurants: 'M4 3v6a3 3 0 0 0 6 0V3 M7 3v18 M17 3c-2 2-3 5-3 8h5 M19 3v18',
  customers: 'M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2 M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8 M22 21v-2a4 4 0 0 0-3-4 M16 3a4 4 0 0 1 0 8',
  plans: 'M3 3h8l10 10-8 8L3 11Z M7 7h.01',
  subscriptions: 'M3 8h18v13H3z M7 3v5 M17 3v5 M3 12h18',
  payments: 'M3 6h18v12H3z M3 10h18 M7 14h4',
  invoices: 'M6 3h12v18l-3-2-3 2-3-2-3 2Z M9 8h6 M9 12h6',
  domains: 'M4 4h16v6H4z M4 14h16v6H4z M8 7h.01 M8 17h.01',
  support: 'M3 14v-2a9 9 0 0 1 18 0v2 M3 12h4v7H3z M17 12h4v7h-4z M17 19v2h-5',
  notifications: 'M18 8a6 6 0 0 0-12 0c0 5-1 7-3 9h18c-2-2-3-4-3-9Z M10 21h4',
  'team-roles': 'M12 22s8-4 8-12V5l-8-3-8 3v5c0 8 8 12 8 12Z M9 12l2 2 4-4',
  'system-health': 'M2 12h4l3-7 4 14 3-7h6',
  'audit-logs': 'M5 3h14v18H5z M8 8h8 M8 12h8 M8 16h5',
  settings: 'M12 8a4 4 0 1 0 0 8 4 4 0 0 0 0-8Z M12 2v3 M12 19v3 M2 12h3 M19 12h3 M5 5l2 2 M17 17l2 2 M5 19l2-2 M17 7l2-2',
} as const;
