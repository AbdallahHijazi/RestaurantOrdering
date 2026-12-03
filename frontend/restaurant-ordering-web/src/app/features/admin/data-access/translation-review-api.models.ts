export type TranslatableEntityType = 'Restaurant' | 'Category' | 'MenuItem' | 'MenuItemSize';

export type TranslationDraftStatus = 'Pending' | 'NeedsReview' | 'Approved' | 'Failed';

export type TranslationDraftSource =
  | 'Original'
  | 'Machine'
  | 'Manual'
  | 'TranslationMemory';

export interface TranslationReviewListQueryParams {
  entityType?: TranslatableEntityType;
  locale?: string;
  status?: TranslationDraftStatus;
  page?: number;
  pageSize?: number;
}

export interface TranslationReviewApiDto {
  parentName?: string | null;
  sourceLocale?: string | null;
  sourceName?: string | null;
  sourceDescription?: string | null;
  sourceAddress?: string | null;
  managementPublicationStatus?: TranslationPublicationStatus | null;
  canWriteDraft?: boolean;
  isJobOnly?: boolean;
  state?: string;
  publicationStatus?: 'Unpublished' | 'Current' | 'Outdated' | 'Unavailable';
  publishedSourceVersion?: number | null;
  publishedSource?: TranslationDraftSource | null;
  humanApproved?: boolean;
  isProtected?: boolean;
  canStartDraft?: boolean;
  requiresApprovalGuard?: boolean;
  reasonCode?: string | null;
  translationId: string;
  entityType: TranslatableEntityType;
  entityId: string;
  entityDisplayName: string;
  locale: string;
  draftStatus: TranslationDraftStatus | null;
  draftSource: TranslationDraftSource | null;
  draftName: string | null;
  draftDescription: string | null;
  draftAddress: string | null;
  publishedName: string | null;
  publishedDescription: string | null;
  publishedAddress: string | null;
  draftSourceVersion: number | null;
  currentContentVersion: number;
  isStale: boolean;
  canApprove: boolean;
  canRetry: boolean;
  updatedAt: string | null;
}

export interface PagedTranslationReviewResultApiDto {
  items: TranslationReviewApiDto[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface UpdateTranslationDraftApiRequest {
  startFromPublication?: boolean;
  reviewCurrentSource?: boolean;
  confirmSourceVersion?: number;
  expectedSourceLocale?: string;
  expectedUpdatedAt?: string;
  name: string;
  description?: string | null;
  address?: string | null;
}

export interface BulkApproveTranslationsApiRequest {
  translationIds: string[];
}

export type TranslationAttention = 'Ready' | 'Review' | 'Failed' | 'Outdated' | 'Missing' | 'Processing' | 'Unpublished';
export type TranslationPublicationStatus = 'Current' | 'Outdated' | 'Unavailable' | 'Unpublished' | 'Hidden' | 'Compatibility' | 'PreparingLanguage';
export type TranslationJobFilter = 'Processing' | 'Completed' | 'Failed';
export interface TranslationManagementFilters {
  entityType?: TranslatableEntityType;
  locale?: string;
}

export interface TranslationManagementItem {
  parentName?: string | null;
  translationId: string | null;
  entityId: string;
  entityType: TranslatableEntityType;
  sourceLocale: string;
  locale: string;
  sourceName: string | null;
  sourceDescription: string | null;
  sourceAddress: string | null;
  currentContentVersion: number;
  translatedName: string | null;
  attention: TranslationAttention;
  publicationStatus: TranslationPublicationStatus;
  reasonCode: string | null;
  updatedAt: string;
}

export interface TranslationManagementPermissions {
  canEdit: boolean;
  canApprove: boolean;
  canRetry: boolean;
}

export interface TranslationManagementSummary {
  ready: number;
  review: number;
  failed: number;
  outdated: number;
}

export interface TranslationManagementJob {
  parentName?: string | null;
  id: string;
  entityId: string;
  entityType: TranslatableEntityType;
  entityName: string | null;
  sourceLocale: string;
  targetLocale: string;
  status: 'Queued' | 'Running' | 'Succeeded' | 'Failed' | 'Skipped';
  createdAt: string;
  claimedAt: string | null;
  completedAt: string | null;
  nextAttemptAt: string | null;
  attemptCount: number;
  reasonCode: string | null;
  canRetry: boolean;
}

export interface TranslationManagementPage<T> {
  items: T[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export interface TranslationManagementResult extends TranslationManagementPage<TranslationManagementItem> {
  summary: TranslationManagementSummary;
  permissions: TranslationManagementPermissions;
}
