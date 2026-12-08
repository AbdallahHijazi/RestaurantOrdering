import { Injectable, computed, inject, signal } from '@angular/core';
import { formatOrderCurrency } from '../../shared/orders/order-money.util';
import {
  pickLegacyBilingualText,
  pickResolvedOrLegacyText,
} from './content-locale.util';
import { DirectionService } from './direction.service';
import { RestaurantLocaleOptionsService } from './restaurant-locale-options.service';
import type {
  AdminUiLocale,
  ContentLocale,
  LocalizedText,
  SupportedLocale,
  TextDirection,
} from './locale.types';

export type {
  AdminUiLocale,
  ContentLocale,
  LocaleMetadata,
  LocalizedText,
  PublicMenuLocaleContext,
  RestaurantLocaleSettings,
  RestaurantSupportedLocale,
  SupportedLocale,
  TextDirection,
  UpdateRestaurantLocaleSettingsPayload,
} from './locale.types';

const LOCALE_STORAGE_KEY = 'restaurant-ordering.locale';

@Injectable({
  providedIn: 'root',
})
export class LocaleService {
  private readonly directionService = inject(DirectionService);
  private readonly contentLocales = inject(RestaurantLocaleOptionsService);

  private readonly localeSignal = signal<AdminUiLocale>(this.readStoredLocale());

  readonly locale = this.localeSignal.asReadonly();
  /** Dynamic restaurant content locale (menu, preview, translations). */
  readonly contentLocale = this.contentLocales.activeContentLocale;
  readonly enabledContentLocales = this.contentLocales.enabledLocales;
  readonly contentLocalesLoading = this.contentLocales.loading;
  readonly direction = computed<TextDirection>(() =>
    this.directionService.getDirection(this.localeSignal()),
  );
  readonly ui = computed(() => UI_TEXT[this.localeSignal()]);

  constructor() {
    this.applyDocumentAttributes(this.localeSignal());
  }

  setLocale(locale: AdminUiLocale, options?: { syncDocument?: boolean }): void {
    this.localeSignal.set(locale);

    try {
      localStorage.setItem(LOCALE_STORAGE_KEY, locale);
    } catch {
      // Storage may be unavailable in private mode; ignore.
    }

    if (options?.syncDocument !== false) {
      this.applyDocumentAttributes(locale);
    }
  }

  /** Updates admin UI strings without overriding content-locale document direction. */
  setAdminUiLocale(locale: AdminUiLocale): void {
    this.setLocale(locale, { syncDocument: false });
  }

  loadContentLocalesForRestaurant(restaurantId: string | null | undefined): void {
    this.contentLocales.loadForRestaurant(restaurantId);
  }

  selectContentLocale(localeCode: ContentLocale, options?: { persist?: boolean }): void {
    this.contentLocales.selectContentLocale(localeCode, options);
  }

  /** Updates content locale and syncs admin UI locale when ar/en is selected. */
  selectLanguage(localeCode: ContentLocale, options?: { persist?: boolean }): void {
    const normalized = localeCode.trim().toLowerCase() as ContentLocale;
    this.selectContentLocale(normalized, options);

    if (normalized === 'ar' || normalized === 'en') {
      this.setAdminUiLocale(normalized);
    }
  }

  initializeContentLocaleFromQueryParam(lang: string | null | undefined): void {
    this.contentLocales.initializeFromQueryParam(lang);
  }

  toggleLocale(): void {
    this.setLocale(this.localeSignal() === 'ar' ? 'en' : 'ar');
  }

  pickText(text: LocalizedText | null | undefined, fallback = '—'): string {
    return this.pickTextForLocale(this.localeSignal(), text, fallback);
  }

  pickTextForLocale(
    locale: ContentLocale,
    text: LocalizedText | null | undefined,
    fallback = '—',
  ): string {
    return pickLegacyBilingualText(
      locale,
      text,
      fallback,
      (code) => this.directionService.getDirection(code),
    );
  }

  pickResolvedTextForLocale(
    locale: ContentLocale,
    resolved: string | null | undefined,
    legacy: LocalizedText | null | undefined,
    fallback = '—',
  ): string {
    return pickResolvedOrLegacyText(
      resolved,
      locale,
      legacy,
      fallback,
      (code) => this.directionService.getDirection(code),
    );
  }

  formatCurrency(
    amount: number,
    currencyCode = 'SAR',
    _countryCode = 'SA',
  ): string {
    void _countryCode;
    return formatOrderCurrency(amount, currencyCode);
  }

  uiText(key: UiTextKey): string {
    return this.ui()[key];
  }

  uiTextForLocale(locale: AdminUiLocale, key: UiTextKey): string {
    return UI_TEXT[locale][key];
  }

  private readStoredLocale(): AdminUiLocale {
    try {
      const stored = localStorage.getItem(LOCALE_STORAGE_KEY);
      return stored === 'en' ? 'en' : 'ar';
    } catch {
      return 'ar';
    }
  }

  private applyDocumentAttributes(locale: AdminUiLocale): void {
    this.directionService.applyDocumentDirection(locale);
  }
}

export type UiTextKey =
  | 'loading'
  | 'errorTitle'
  | 'errorLoadTitle'
  | 'errorLoadDescription'
  | 'errorRetry'
  | 'errorGeneric'
  | 'notFoundTitle'
  | 'notFoundMessage'
  | 'emptyCategories'
  | 'emptyItems'
  | 'menuTitle'
  | 'viewMenu'
  | 'openNow'
  | 'closedNow'
  | 'cart'
  | 'footerInfo'
  | 'footerHours'
  | 'footerContact'
  | 'whatsapp'
  | 'demoSaveNotice'
  | 'demoSaveTitle'
  | 'profileTitle'
  | 'adminConsoleTitle'
  | 'profileNavProfileSetup'
  | 'profileNavMenuBuilder'
  | 'profileNavOrderDashboard'
  | 'profileIdentitySectionDesc'
  | 'profileIdentityLead'
  | 'profileBasicInfoTitle'
  | 'profileBasicInfoDescription'
  | 'profileIdentityPrimaryNotice'
  | 'profileIdentityPrimaryLanguage'
  | 'profileIdentityFieldName'
  | 'profileIdentityFieldDescription'
  | 'profileIdentityFieldAddress'
  | 'profileIdentityMissingPrimaryLocale'
  | 'profileSlugLabel'
  | 'profileCopyLink'
  | 'profileLinkCopied'
  | 'profileLinkCopyFailed'
  | 'profileLogoTitle'
  | 'profileLogoBadge'
  | 'profileChangeLogo'
  | 'profileRemoveLogo'
  | 'profileRemoveLogoUnavailable'
  | 'profileCoverTitle'
  | 'profileCoverRatio'
  | 'profileChangeCover'
  | 'profileActionContext'
  | 'profileCancelChanges'
  | 'profileChangesCancelled'
  | 'profileRequiredField'
  | 'profileSlugValidation'
  | 'profileLoading'
  | 'profileMediaEmpty'
  | 'profileLocalizationSectionDesc'
  | 'profileContactSectionDesc'
  | 'profileDeliverySectionDesc'
  | 'profileSaveIdentityChanges'
  | 'profileSaveLocalization'
  | 'profileSaveContactInfo'
  | 'profileLiveSync'
  | 'profilePreviewLang'
  | 'profilePreviewDeviceLabel'
  | 'profileWorkspaceSubtitle'
  | 'profileTabIdentity'
  | 'profileTabLocalization'
  | 'profileTabLanguages'
  | 'profileLanguagesSectionDesc'
  | 'profileLocaleDefaultLabel'
  | 'profileLocaleSupportedHeading'
  | 'profileLocaleTranslationModeLabel'
  | 'profileLocaleDirectionRtl'
  | 'profileLocaleDirectionLtr'
  | 'profileLocaleSave'
  | 'profileLocaleSaving'
  | 'profileLocaleSaved'
  | 'profileLocaleLoading'
  | 'profileLocaleLoadError'
  | 'profileLocaleRetry'
  | 'profileLocaleSaveError'
  | 'profileLocaleMissingTranslations'
  | 'profileLocaleMissingCountsRestaurant'
  | 'profileLocaleMissingCountsCategories'
  | 'profileLocaleMissingCountsMenuItems'
  | 'profileLocaleReadOnlyNotice'
  | 'profileLocaleDemoNotice'
  | 'profileLocalePrimaryBadge'
  | 'profileTranslationModeManualOnly'
  | 'profileTranslationModeManualOnlyDesc'
  | 'profileTranslationModeAutoGenerateDrafts'
  | 'profileTranslationModeAutoGenerateDraftsDesc'
  | 'profileTranslationModeAutoPublish'
  | 'profileTranslationModeAutoPublishDesc'
  | 'profileTranslationModeValidatedAutoPublish'
  | 'profileTranslationModeValidatedAutoPublishDesc'
  | 'profileTranslationModeValidatedPaused'
  | 'translationReviewEyebrow'
  | 'translationReviewTitle'
  | 'translationReviewLead'
  | 'translationReviewRefresh'
  | 'translationReviewRefreshing'
  | 'translationReviewRetryLoad'
  | 'translationReviewLoading'
  | 'translationReviewListErrorTitle'
  | 'translationReviewListError'
  | 'translationReviewEmptyTitle'
  | 'translationReviewEmptyDescription'
  | 'translationReviewDemoTitle'
  | 'translationReviewDemoNotice'
  | 'translationReviewFilterLocale'
  | 'translationReviewFilterEntityType'
  | 'translationReviewFilterStatus'
  | 'translationReviewFilterAll'
  | 'translationReviewBulkApprove'
  | 'translationReviewColEntity'
  | 'translationReviewColType'
  | 'translationReviewColLocale'
  | 'translationReviewColStatus'
  | 'translationReviewColSource'
  | 'translationReviewColUpdated'
  | 'translationReviewColActions'
  | 'translationReviewReviewEdit'
  | 'translationReviewApprove'
  | 'translationReviewRetry'
  | 'translationReviewStaleBadge'
  | 'translationReviewStaleWarning'
  | 'translationReviewJobFailed'
  | 'translationReviewValidationBlocked'
  | 'translationReviewFoodSafety'
  | 'translationReviewMeaningChanged'
  | 'translationReviewUncertain'
  | 'translationReviewSourceUnchanged'
  | 'translationReviewAssessmentUnavailable'
  | 'translationReviewProtectedManual'
  | 'translationReviewProviderCredentials'
  | 'translationReviewProviderBusy'
  | 'translationReviewConfirmSource'
  | 'translationReviewModalTitle'
  | 'translationReviewCloseModal'
  | 'translationReviewPublishedHeading'
  | 'translationReviewPublishedOutdated'
  | 'translationReviewPublishedUnavailable'
  | 'translationReviewDraftHeading'
  | 'translationReviewFieldName'
  | 'translationReviewFieldDescription'
  | 'translationReviewFieldAddress'
  | 'translationReviewSaveDraft'
  | 'translationReviewSavingDraft'
  | 'translationReviewDraftSaved'
  | 'translationReviewApproved'
  | 'translationReviewBulkApproved'
  | 'translationReviewRetried'
  | 'translationReviewActionError'
  | 'translationReviewErrorForbidden'
  | 'translationReviewDraftNameRequired'
  | 'translationReviewDraftNameTooLong'
  | 'translationReviewDraftDescriptionTooLong'
  | 'translationReviewDraftAddressTooLong'
  | 'translationReviewEntityRestaurant'
  | 'translationReviewEntityCategory'
  | 'translationReviewEntityMenuItem'
  | 'translationReviewStatusNeedsReview'
  | 'translationReviewStatusFailed'
  | 'translationReviewStatusPending'
  | 'translationReviewStatusApproved'
  | 'translationReviewStatusPublished'
  | 'translationReviewStartDraft'
  | 'translationReviewSourceOriginal'
  | 'translationReviewSourceMachine'
  | 'translationReviewSourceManual'
  | 'translationReviewSourceTranslationMemory'
  | 'translationReviewDirectionRtl'
  | 'translationReviewDirectionLtr'
  | 'profileTabContact'
  | 'profileTabDelivery'
  | 'profilePublishLive'
  | 'profilePublishUnavailable'
  | 'profilePreviewSynced'
  | 'profileUnsavedChanges'
  | 'profilePreviewStudio'
  | 'saveProfile'
  | 'profileDeliverySettingsTitle'
  | 'profileEnablePickup'
  | 'profileEnableDelivery'
  | 'profileDeliveryFee'
  | 'profileMinimumOrder'
  | 'profileTaxRate'
  | 'profileCurrencyCode'
  | 'profileOrderingMethodRequired'
  | 'profileSettingsLoadError'
  | 'profileSettingsRetry'
  | 'profileSettingsSaved'
  | 'profileSaveRestaurant'
  | 'profileSavingRestaurant'
  | 'profileUploadingLogo'
  | 'profileUploadingCoverImage'
  | 'profileLogoUploadFailed'
  | 'profileCoverUploadFailed'
  | 'profileUnsupportedImageType'
  | 'profileImageTooLarge'
  | 'profileInvalidAccentColor'
  | 'profileUnsavedBrandingPreview'
  | 'profileReloadFailed'
  | 'profileTimeZoneSaveFailed'
  | 'profileSaveOrderingSettings'
  | 'profileRestaurantSaved'
  | 'profilePartiallySaved'
  | 'profileValidationNonNegative'
  | 'profileValidationTaxRate'
  | 'profileValidationCurrency'
  | 'profileCurrencyCodeHelp'
  | 'profileValidationCurrencySymbol'
  | 'previewTitle'
  | 'fullPreview'
  | 'profilePreviewLoadingMenu'
  | 'profilePreviewEmptyMenu'
  | 'profilePreviewErrorMenu'
  | 'profilePreviewRetry'
  | 'profilePreviewRefresh'
  | 'profilePreviewRealMenu'
  | 'profilePreviewDemoMode'
  | 'publicMenuNotFound'
  | 'publicMenuUnavailable'
  | 'publicMenuEmpty'
  | 'closePreview'
  | 'closePreviewAria'
  | 'loginBrand'
  | 'loginTitle'
  | 'loginDescription'
  | 'loginEmailLabel'
  | 'loginPasswordLabel'
  | 'loginSubmit'
  | 'loginSubmitting'
  | 'loginShowPassword'
  | 'loginHidePassword'
  | 'loginInvalidCredentials'
  | 'loginTooManyAttempts'
  | 'loginNetworkError'
  | 'loginEmailRequired'
  | 'loginEmailInvalid'
  | 'loginPasswordRequired'
  | 'loginUnsupportedRole'
  | 'adminSidebarLabel'
  | 'adminNavLabel'
  | 'adminNavDashboard'
  | 'adminNavRestaurantProfile'
  | 'adminNavOrders'
  | 'adminNavMenu'
  | 'adminNavStaff'
  | 'adminNavTables'
  | 'adminNavTranslationReview'
  | 'adminPageStaff'
  | 'adminPageOrders'
  | 'adminPageMenu'
  | 'adminLogout'
  | 'adminOpenSidebar'
  | 'adminCloseSidebar'
  | 'adminPageDashboard'
  | 'adminPageRestaurantProfile'
  | 'adminRoleOwner'
  | 'adminRoleManager'
  | 'adminRestaurantLogoAlt'
  | 'adminLanguageGroup'
  | 'adminSwitchToEnglish'
  | 'adminSwitchToArabic'
  | 'adminDashboardEyebrow'
  | 'adminDashboardWelcome'
  | 'adminDashboardLead'
  | 'adminDashboardRoleLabel'
  | 'adminDashboardDemoNotice'
  | 'adminDashboardStatMenuItems'
  | 'adminDashboardStatOrders'
  | 'adminDashboardStatStaff'
  | 'adminDashboardReadyTitle'
  | 'adminDashboardReadyDescription'
  | 'adminDashboardGoToProfile'
  | 'adminDashboardGoToOrders'
  | 'adminDashboardGoToMenu'
  | 'adminDashboardComingSoonLabel'
  | 'adminDashboardMenuTitle'
  | 'adminDashboardMenuDescription'
  | 'adminDashboardOrdersTitle'
  | 'adminDashboardOrdersDescription'
  | 'adminDashboardStaffTitle'
  | 'adminDashboardStaffDescription'
  | 'adminDashboardRefresh'
  | 'adminDashboardStatsAria'
  | 'adminDashboardStatTodayOrders'
  | 'adminDashboardStatActiveOrders'
  | 'adminDashboardStatTodaySales'
  | 'adminDashboardStatAverageOrder'
  | 'adminDashboardRecentOrders'
  | 'adminDashboardViewAllOrders'
  | 'adminDashboardOrdersLoading'
  | 'adminDashboardOrdersEmptyTitle'
  | 'adminDashboardOrdersEmptyHint'
  | 'adminDashboardColOrderNumber'
  | 'adminDashboardColType'
  | 'adminDashboardColTime'
  | 'adminDashboardColCustomer'
  | 'adminDashboardColTotal'
  | 'adminDashboardColStatus'
  | 'adminDashboardColAction'
  | 'adminDashboardOrderDetails'
  | 'adminDashboardQuickActions'
  | 'adminDashboardQuickAddItem'
  | 'adminDashboardQuickOrders'
  | 'adminDashboardQuickTables'
  | 'adminDashboardQuickStaff'
  | 'adminDashboardActivityTitle'
  | 'adminDashboardActivityRange'
  | 'adminDashboardActivityPlaceholder'
  | 'adminDashboardLoadError'
  | 'adminDashboardOrdersLoadError'
  | 'adminDashboardRetry'
  | 'adminDashboardActivityLoadError'
  | 'adminDashboardActivityEmpty'
  | 'adminDashboardActivityOrders'
  | 'adminDashboardActivityToday'
  | 'adminMenuDuplicateCategoryWarning'
  | 'adminMenuImageWillBeRemoved'
  | 'adminMenuCategoryMoved'
  | 'tablesStatusArchived'
  | 'tablesConfirmArchiveTitle'
  | 'tablesConfirmArchiveMessage'
  | 'tablesConfirmRestoreTitle'
  | 'tablesConfirmRestoreMessage'
  | 'tablesArchiveSuccess'
  | 'tablesRestoreSuccess'
  | 'actionSave'
  | 'actionEdit'
  | 'actionDelete'
  | 'actionAdd'
  | 'actionRefresh'
  | 'actionView'
  | 'actionClose'
  | 'actionCancel'
  | 'actionConfirm'
  | 'actionSearch'
  | 'actionMoveUp'
  | 'actionMoveDown'
  | 'actionArchive'
  | 'actionRestore'
  | 'actionActivate'
  | 'actionDeactivate'
  | 'actionCopy'
  | 'actionPrint'
  | 'actionDownload'
  | 'actionRemoveImage'
  | 'actionRetry'
  | 'actionChangeRole'
  | 'staffEditTitle'
  | 'staffUpdateSuccess'
  | 'staffDeactivateTitle'
  | 'staffActivateTitle'
  | 'staffDeactivateConfirm'
  | 'staffActivateConfirm'
  | 'staffStatusUpdateSuccess'
  | 'staffErrorForbiddenAction'
  | 'adminOrdersTableLabel'
  | 'kitchenFieldTable'
  | 'staffPageTitle'
  | 'staffPageLead'
  | 'staffAddMember'
  | 'staffAddFirstMember'
  | 'staffListErrorTitle'
  | 'staffListError'
  | 'staffRetry'
  | 'staffEmptyTitle'
  | 'staffEmptyDescription'
  | 'staffColName'
  | 'staffColEmail'
  | 'staffColPhone'
  | 'staffColRole'
  | 'staffColStatus'
  | 'staffColActions'
  | 'staffChangeRole'
  | 'staffStatusActive'
  | 'staffStatusInactive'
  | 'staffRoleManager'
  | 'staffRoleKitchen'
  | 'staffCreateTitle'
  | 'staffCreateSubmit'
  | 'staffCreateSuccess'
  | 'staffChangeRoleTitle'
  | 'staffChangeRoleSubmit'
  | 'staffRoleUpdateSuccess'
  | 'staffCurrentRole'
  | 'staffNewRole'
  | 'staffFormEmail'
  | 'staffFormPassword'
  | 'staffFormFullName'
  | 'staffFormPhone'
  | 'staffFormRole'
  | 'staffCancel'
  | 'staffSaving'
  | 'staffCloseModal'
  | 'staffErrorValidation'
  | 'staffErrorDuplicateEmail'
  | 'staffErrorTooManyRequests'
  | 'staffErrorGeneric'
  | 'staffMissingContextTitle'
  | 'staffMissingContextDescription'
  | 'staffSearchPlaceholder'
  | 'staffFilterAllRoles'
  | 'staffFilterAllStatuses'
  | 'staffStatTotal'
  | 'staffStatActive'
  | 'staffStatRoles'
  | 'staffShowingCount'
  | 'staffEmptyFiltered'
  | 'staffAccountLabel'
  | 'tablesPageTitle'
  | 'tablesPageLead'
  | 'tablesAddTable'
  | 'tablesAddFirstTable'
  | 'tablesPrintAll'
  | 'tablesListErrorTitle'
  | 'tablesListError'
  | 'tablesRetry'
  | 'tablesEmptyTitle'
  | 'tablesEmptyDescription'
  | 'tablesEmptyFiltered'
  | 'tablesSearchPlaceholder'
  | 'tablesFilterAllZones'
  | 'tablesFilterAllStatuses'
  | 'tablesStatTotal'
  | 'tablesStatActive'
  | 'tablesStatZones'
  | 'tablesShowingCount'
  | 'tablesColZone'
  | 'tablesColStatus'
  | 'tablesStatusActive'
  | 'tablesStatusInactive'
  | 'tablesNoZone'
  | 'tablesQrUnavailable'
  | 'tablesActionEdit'
  | 'tablesActionPrint'
  | 'tablesActionDownloadQr'
  | 'tablesActionActivate'
  | 'tablesActionDeactivate'
  | 'tablesActionRegenerateToken'
  | 'tablesCreateTitle'
  | 'tablesCreateSubmit'
  | 'tablesCreateSuccess'
  | 'tablesEditTitle'
  | 'tablesEditSubmit'
  | 'tablesUpdateSuccess'
  | 'tablesFormName'
  | 'tablesFormZone'
  | 'tablesFormActiveOnCreate'
  | 'tablesCancel'
  | 'tablesSaving'
  | 'tablesCloseModal'
  | 'tablesErrorValidation'
  | 'tablesErrorConflict'
  | 'tablesErrorTooManyRequests'
  | 'tablesErrorGeneric'
  | 'tablesMissingContextTitle'
  | 'tablesMissingContextDescription'
  | 'tablesConfirmDeactivateTitle'
  | 'tablesConfirmDeactivateMessage'
  | 'tablesConfirmDeactivateSubmit'
  | 'tablesConfirmActivateTitle'
  | 'tablesConfirmActivateMessage'
  | 'tablesConfirmActivateSubmit'
  | 'tablesConfirmRegenerateTitle'
  | 'tablesConfirmRegenerateMessage'
  | 'tablesConfirmRegenerateSubmit'
  | 'tablesDeactivateSuccess'
  | 'tablesActivateSuccess'
  | 'tablesRegenerateSuccess'
  | 'tablesPrintScanToOrder'
  | 'tablesCardSubtitle'
  | 'tablesCardOrderFromPhone'
  | 'tablesCardScanEnglish'
  | 'tablesOrderTemporarilyDisabled'
  | 'tablesReactivateNow'
  | 'kitchenEyebrow'
  | 'kitchenTitle'
  | 'kitchenLead'
  | 'kitchenRoleLabel'
  | 'kitchenRoleKitchenManager'
  | 'kitchenLogout'
  | 'kitchenRefresh'
  | 'kitchenRefreshing'
  | 'kitchenRetry'
  | 'kitchenBoardErrorTitle'
  | 'kitchenBoardError'
  | 'kitchenColumnNew'
  | 'kitchenColumnPreparing'
  | 'kitchenColumnReady'
  | 'kitchenColumnEmpty'
  | 'kitchenMobileTabsLabel'
  | 'kitchenOrderTypePickup'
  | 'kitchenOrderTypeDelivery'
  | 'kitchenStatusNew'
  | 'kitchenStatusPreparing'
  | 'kitchenStatusReady'
  | 'kitchenItemsCount'
  | 'kitchenDeliveryIndicator'
  | 'kitchenViewDetails'
  | 'kitchenStartPreparing'
  | 'kitchenMarkReady'
  | 'kitchenReadyWaiting'
  | 'kitchenUpdating'
  | 'kitchenLoadMore'
  | 'kitchenLoadingMore'
  | 'kitchenLoadMoreError'
  | 'kitchenDetailsTitle'
  | 'kitchenCloseDetails'
  | 'kitchenDetailsLoading'
  | 'kitchenDetailsError'
  | 'kitchenFieldOrderNumber'
  | 'kitchenFieldStatus'
  | 'kitchenFieldOrderType'
  | 'kitchenFieldCreatedAt'
  | 'kitchenFieldGuestName'
  | 'kitchenFieldGuestPhone'
  | 'kitchenFieldDeliveryAddress'
  | 'kitchenFieldOrderNotes'
  | 'kitchenFieldTotal'
  | 'kitchenFieldDeliveryFee'
  | 'kitchenItemsHeading'
  | 'kitchenStatusUpdateSuccess'
  | 'kitchenErrorConflict'
  | 'kitchenErrorForbidden'
  | 'kitchenErrorNotFound'
  | 'kitchenErrorTooManyRequests'
  | 'kitchenErrorGeneric'
  | 'kitchenMissingContextTitle'
  | 'kitchenMissingContextDescription'
  | 'adminOrdersEyebrow'
  | 'adminOrdersTitle'
  | 'adminOrdersLead'
  | 'adminOrdersRefresh'
  | 'adminOrdersRefreshing'
  | 'adminOrdersRetry'
  | 'adminOrdersLoading'
  | 'adminOrdersListErrorTitle'
  | 'adminOrdersListError'
  | 'adminOrdersLoadMoreError'
  | 'adminOrdersEmptyTitle'
  | 'adminOrdersEmptyDescription'
  | 'adminOrdersFiltersLabel'
  | 'adminOrdersFilterAll'
  | 'adminOrdersStatusNew'
  | 'adminOrdersStatusPreparing'
  | 'adminOrdersStatusReady'
  | 'adminOrdersStatusCompleted'
  | 'adminOrdersStatusCancelled'
  | 'adminOrdersTypePickup'
  | 'adminOrdersTypeDelivery'
  | 'adminOrdersColNumber'
  | 'adminOrdersColCreatedAt'
  | 'adminOrdersColType'
  | 'adminOrdersColGuest'
  | 'adminOrdersColPhone'
  | 'adminOrdersColStatus'
  | 'adminOrdersColTotal'
  | 'adminOrdersColActions'
  | 'adminOrdersViewDetails'
  | 'adminOrdersViewLabel'
  | 'adminOrdersViewTable'
  | 'adminOrdersViewCards'
  | 'adminOrdersActionStartPreparing'
  | 'adminOrdersActionMarkReady'
  | 'adminOrdersActionComplete'
  | 'adminOrdersActionCancel'
  | 'adminOrdersCancelConfirmTitle'
  | 'adminOrdersCancelConfirmMessage'
  | 'adminOrdersCancelConfirmDismiss'
  | 'adminOrdersCancelConfirmSubmit'
  | 'adminOrdersDetailsTitle'
  | 'adminOrdersCloseDetails'
  | 'adminOrdersDetailsLoading'
  | 'adminOrdersDetailsError'
  | 'adminOrdersItemsHeading'
  | 'adminOrdersFieldUpdatedAt'
  | 'adminOrdersFieldDeliveryAddress'
  | 'adminOrdersFieldNotes'
  | 'adminOrdersFieldSubtotal'
  | 'adminOrdersFieldDiscount'
  | 'adminOrdersFieldTax'
  | 'adminOrdersFieldDeliveryFee'
  | 'adminOrdersFieldTotal'
  | 'adminOrdersStatusUpdateSuccess'
  | 'adminOrdersErrorConflict'
  | 'adminOrdersErrorForbidden'
  | 'adminOrdersErrorNotFound'
  | 'adminOrdersErrorTooManyRequests'
  | 'adminOrdersErrorGeneric'
  | 'adminOrdersMissingContextTitle'
  | 'adminOrdersMissingContextDescription'
  | 'adminOrdersLoadMore'
  | 'adminOrdersSearchLabel'
  | 'adminOrdersSearchPlaceholder'
  | 'adminOrdersAdditionalFiltersLabel'
  | 'adminOrdersFilterTypeLabel'
  | 'adminOrdersFilterGuestLabel'
  | 'adminOrdersFilterAllTypes'
  | 'adminOrdersFilterAllGuests'
  | 'adminOrdersClearFilters'
  | 'adminOrdersShowing'
  | 'adminOrdersOf'
  | 'adminOrdersOrdersWord'
  | 'adminOrdersFilteredEmptyTitle'
  | 'adminOrdersFilteredEmptyDescription'
  | 'adminOrdersGuestFallback'
  | 'adminOrderDetailsLead'
  | 'adminOrderDetailsItemsHeading'
  | 'adminOrderDetailsColProduct'
  | 'adminOrderDetailsColQuantity'
  | 'adminOrderDetailsColPrice'
  | 'adminOrderDetailsTimelineTitle'
  | 'adminOrderDetailsTimelineCreated'
  | 'adminOrderDetailsTimelinePreparing'
  | 'adminOrderDetailsTimelineReady'
  | 'adminOrderDetailsTimelineCompleted'
  | 'adminOrderDetailsTimelineCancelled'
  | 'adminOrderDetailsTimelinePreparingHint'
  | 'adminOrderDetailsTimelineReadyHint'
  | 'adminOrderDetailsTimelineCompletedHint'
  | 'adminOrderDetailsTimelineCancelledHint'
  | 'adminOrderDetailsStatusActions'
  | 'adminOrderDetailsClose'
  | 'adminOrderDetailsPrint'
  | 'adminOrderDetailsPrintUnavailable'
  | 'adminOrderDetailsInvoiceTitle'
  | 'adminOrderDetailsInvoiceThanks'
  | 'adminOrderDetailsColLineTotal'
  | 'adminMenuPageTitle'
  | 'adminMenuPageLead'
  | 'adminMenuAddItem'
  | 'adminMenuAddCategory'
  | 'adminMenuAllItems'
  | 'adminMenuCategoriesHeading'
  | 'adminMenuItemsHeading'
  | 'adminMenuEdit'
  | 'adminMenuDelete'
  | 'adminMenuActive'
  | 'adminMenuInactive'
  | 'adminMenuAvailable'
  | 'adminMenuUnavailable'
  | 'adminMenuLoading'
  | 'adminMenuRetry'
  | 'adminMenuEmptyItemsTitle'
  | 'adminMenuEmptyItemsDescription'
  | 'adminMenuListErrorTitle'
  | 'adminMenuListError'
  | 'adminMenuMissingContextTitle'
  | 'adminMenuMissingContextDescription'
  | 'adminMenuCreateCategoryTitle'
  | 'adminMenuEditCategoryTitle'
  | 'adminMenuCreateItemTitle'
  | 'adminMenuEditItemTitle'
  | 'adminMenuFormNameAr'
  | 'adminMenuFormNameEn'
  | 'adminMenuFormName'
  | 'adminMenuFormDescription'
  | 'adminMenuCatalogPrimaryNotice'
  | 'adminMenuCatalogPrimaryLanguage'
  | 'adminMenuCatalogEditMissingPrimaryLocale'
  | 'adminMenuFormDescriptionAr'
  | 'adminMenuFormDescriptionEn'
  | 'adminMenuFormDisplayOrder'
  | 'adminMenuFormIsActive'
  | 'adminMenuFormCategory'
  | 'adminMenuFormPrice'
  | 'adminMenuFormDiscountPrice'
  | 'adminMenuFormIsAvailable'
  | 'adminMenuFormImage'
  | 'adminMenuSave'
  | 'adminMenuSaving'
  | 'adminMenuDeleting'
  | 'adminMenuCancel'
  | 'adminMenuCloseModal'
  | 'adminMenuCategoryCreateSuccess'
  | 'adminMenuCategoryUpdateSuccess'
  | 'adminMenuCategoryDeleteSuccess'
  | 'adminMenuItemCreateSuccess'
  | 'adminMenuItemUpdateSuccess'
  | 'adminMenuItemDeleteSuccess'
  | 'adminMenuDeleteCategoryTitle'
  | 'adminMenuDeleteCategoryMessage'
  | 'adminMenuDeleteCategoryWarning'
  | 'adminMenuDeleteItemTitle'
  | 'adminMenuDeleteItemMessage'
  | 'adminMenuConfirmDelete'
  | 'adminMenuDismissDelete'
  | 'adminMenuDiscountLabel'
  | 'adminMenuDiscountInvalid'
  | 'adminMenuImageInvalidType'
  | 'adminMenuImageInvalidSize'
  | 'adminMenuImageInvalidEmpty'
  | 'adminMenuImageHelp'
  | 'adminMenuImagePreviewAlt'
  | 'adminMenuImageFallbackAlt'
  | 'adminMenuErrorForbidden'
  | 'adminMenuErrorNotFound'
  | 'adminMenuErrorConflict'
  | 'adminMenuErrorTooManyRequests'
  | 'adminMenuErrorGeneric'
  | 'adminMenuErrorValidation'
  | 'adminMenuToggleAvailable'
  | 'adminMenuToggleAvailableBusy'
  | 'adminMenuSelectCategory'
  | 'adminMenuSearchLabel'
  | 'adminMenuSearchPlaceholder'
  | 'adminMenuShowingCount'
  | 'adminMenuEmptyFiltered'
  | 'adminMenuAddNewMealTitle'
  | 'adminMenuAddNewMealDescription'
  | 'adminMenuAvailableNow'
  | 'adminMenuAddCategoryAria'
  | 'adminMenuAvailabilityFilterLabel'
  | 'adminMenuFilterAllStatuses'
  | 'adminMenuReorderCategories'
  | 'adminMenuFinishCategoryReorder'
  | 'adminMenuCategoryReorderHint'
  | 'adminMenuReorderItems'
  | 'adminMenuFinishItemReorder'
  | 'adminMenuItemReorderHint'
  | 'adminMenuReorderNeedCategory'
  | 'adminMenuReorderClearFilters'
  | 'adminMenuReorderNeedTwoItems'
  | 'adminMenuCategoryActionsLabel'
  | 'adminMenuDragPreviewPosition'
  | 'notificationClose'
  | 'publicCartTitle'
  | 'publicCartEmpty'
  | 'publicCartRemove'
  | 'publicCartClear'
  | 'publicCartClearConfirm'
  | 'publicCartQuantity'
  | 'publicCartItemNotes'
  | 'publicCartContinueCheckout'
  | 'publicCartClose'
  | 'publicCartOpenAria'
  | 'publicCartCloseAria'
  | 'publicCartSubtotal'
  | 'publicCartSubtitle'
  | 'publicCartEmptyTitle'
  | 'publicCartEmptyLead'
  | 'publicCartExploreMenu'
  | 'publicCartDecrease'
  | 'publicCartIncrease'
  | 'publicCheckoutTitle'
  | 'publicCheckoutGuestNamePlaceholder'
  | 'publicCheckoutGuestPhonePlaceholder'
  | 'publicCheckoutDeliveryAddressPlaceholder'
  | 'publicCheckoutOrderNotesPlaceholder'
  | 'publicCheckoutTableOrdering'
  | 'publicCheckoutPickup'
  | 'publicCheckoutDineIn'
  | 'publicCheckoutDelivery'
  | 'publicCheckoutOrderingForTable'
  | 'publicCheckoutDineInRequiresQr'
  | 'publicCheckoutGuestName'
  | 'publicCheckoutGuestPhone'
  | 'publicCheckoutGuestPhoneInvalid'
  | 'publicCheckoutDeliveryAddress'
  | 'publicCheckoutOrderNotes'
  | 'publicCheckoutEstimatedTax'
  | 'publicCheckoutDeliveryFee'
  | 'publicCheckoutEstimatedTotal'
  | 'publicCheckoutEstimatedDisclaimer'
  | 'publicCheckoutMinimumOrder'
  | 'publicCheckoutServiceDisabled'
  | 'publicCheckoutAllServicesDisabled'
  | 'publicCheckoutPreviewMode'
  | 'publicCheckoutSubmit'
  | 'publicCheckoutSubmitting'
  | 'publicCheckoutSuccess'
  | 'publicOrderErrorValidation'
  | 'publicOrderErrorNotFound'
  | 'publicOrderErrorConflict'
  | 'publicOrderErrorTooManyRequests'
  | 'publicOrderErrorGeneric'
  | 'publicOrderErrorReviewCart'
  | 'publicConfirmationTitle'
  | 'publicConfirmationOrderNumber'
  | 'publicConfirmationOrderType'
  | 'publicConfirmationStatus'
  | 'publicConfirmationCreatedAt'
  | 'publicConfirmationItems'
  | 'publicConfirmationSubtotal'
  | 'publicConfirmationDiscount'
  | 'publicConfirmationTax'
  | 'publicConfirmationDeliveryFee'
  | 'publicConfirmationTotal'
  | 'publicConfirmationPickupInstructions'
  | 'publicConfirmationDeliveryInstructions'
  | 'publicConfirmationClose'
  | 'publicConfirmationReturnMenu'
  | 'publicConfirmationBackToMenu'
  | 'publicConfirmationPreparingMessage'
  | 'publicConfirmationCloseAria'
  | 'publicOrderTypePickup'
  | 'publicOrderTypeDelivery'
  | 'publicOrderTypeDineIn'
  | 'publicMenuTableBadge'
  | 'publicMenuTableInvalid'
  | 'publicCheckoutTableRequired'
  | 'publicCheckoutOrderType'
  | 'publicOrderStatusNew'
  | 'publicStaffLogin'
  | 'publicConfirmationSuccessTitle'
  | 'publicConfirmationSuccessLead'
  | 'publicMenuHeroKicker'
  | 'publicMenuEyebrow'
  | 'publicMenuLead'
  | 'publicMenuSearchPlaceholder'
  | 'publicMenuSearchLabel'
  | 'publicMenuAllCategories'
  | 'publicMenuFilteredEmpty'
  | 'publicMenuResultCount'
  | 'publicMenuChefChoice'
  | 'publicMenuAvailable'
  | 'publicMenuItemUnavailable'
  | 'menuDiscount'
  | 'menuDiscountNone'
  | 'menuDiscountPercentage'
  | 'menuDiscountFixed'
  | 'menuDiscountSale'
  | 'menuDiscountUniform'
  | 'menuDiscountIndividual'
  | 'menuDiscountValue'
  | 'menuDiscountPercentValue'
  | 'menuDiscountInvalid'
  | 'menuDiscountPreview'
  | 'menuItemSavings'
  | 'menuPricesChanged'
  | 'sizePricing'
  | 'sizeSingle'
  | 'sizeMultiple'
  | 'sizeAdd'
  | 'sizeRemove'
  | 'sizePresetStandard'
  | 'sizePresetFamily'
  | 'sizeConfirmConversion'
  | 'sizeMinimum'
  | 'sizeInvalid'
  | 'sizeAvailabilityRequired'
  | 'sizeChoose'
  | 'sizeFrom'
  | 'sizeQuantity'
  | 'publicMenuAddToCart'
  | 'publicMenuAddedCheck'
  | 'publicMenuCartReady'
  | 'publicMenuViewCart'
  | 'publicMenuCartSubtitle'
  | 'publicMenuCheckoutDescription'
  | 'publicMenuConfirmOrder'
  | 'publicMenuCancel'
  | 'publicMenuFooterCopy'
  | 'publicFooterBrowseMenu'
  | 'publicFooterExplore'
  | 'publicFooterCategories'
  | 'publicFooterContact'
  | 'publicFooterAddress'
  | 'publicFooterPhone'
  | 'publicFooterWhatsApp'
  | 'publicFooterRights'
  | 'publicMenuToastAdded'
  | 'languageArabic'
  | 'languageEnglish';

const UI_TEXT: Record<AdminUiLocale, Record<UiTextKey, string>> = {
  ar: {
    loading: 'جاري تحميل القائمة…',
    errorTitle: 'تعذر تحميل القائمة',
    errorLoadTitle: 'تعذر تحميل البيانات',
    errorLoadDescription: 'حدث خطأ أثناء تحميل البيانات. حاول مرة أخرى.',
    errorRetry: 'إعادة المحاولة',
    errorGeneric: 'حدث خطأ أثناء تحميل البيانات. يرجى المحاولة لاحقًا.',
    notFoundTitle: 'المطعم غير موجود',
    notFoundMessage: 'لم نتمكن من العثور على مطعم بهذا الرابط.',
    emptyCategories: 'لا توجد تصنيفات متاحة حاليًا.',
    emptyItems: 'لا توجد أطباق في هذا التصنيف.',
    menuTitle: 'القائمة',
    viewMenu: 'استكشف القائمة',
    openNow: 'مفتوح الآن',
    closedNow: 'مغلق حاليًا',
    cart: 'السلة',
    footerInfo: 'معلومات التواصل',
    footerHours: 'ساعات العمل',
    footerContact: 'تواصل معنا',
    whatsapp: 'واتساب',
    demoSaveNotice: 'المعاينة التجريبية فقط — لم يتم الحفظ على الخادم.',
    demoSaveTitle: 'وضع العرض التجريبي',
    profileTitle: 'إعداد ملف المطعم',
    adminConsoleTitle: 'إدارة المطعم',
    profileNavProfileSetup: 'إعداد الملف',
    profileNavMenuBuilder: 'بناء القائمة',
    profileNavOrderDashboard: 'لوحة الطلبات',
    profileIdentitySectionDesc: 'عرّف هوية مطعمك الرقمية ومظهره.',
    profileIdentityLead:
      'عرّف هوية مطعمك الرقمية ومظهره العام. تُستخدم هذه البيانات في واجهة القائمة العامة وروابط المشاركة.',
    profileBasicInfoTitle: 'المعلومات الأساسية للمطعم',
    profileBasicInfoDescription:
      'البيانات التعريفية التي تظهر في رأس الصفحة ونتائج البحث وقنوات الطلب.',
    profileIdentityPrimaryNotice:
      'أدخل محتوى هوية المطعم باللغة الأساسية الحالية. سيتم إنشاء ترجمات لباقي اللغات حسب إعدادات الترجمة.',
    profileIdentityPrimaryLanguage: 'اللغة الأساسية',
    profileIdentityFieldName: 'اسم المطعم',
    profileIdentityFieldDescription: 'وصف المطعم',
    profileIdentityFieldAddress: 'العنوان',
    profileIdentityMissingPrimaryLocale: 'لا توجد نسخة منشورة لهذه اللغة بعد.',
    profileSlugLabel: 'معرّف الرابط الرقمي (Slug)',
    profileCopyLink: 'نسخ',
    profileLinkCopied: 'تم نسخ رابط المطعم.',
    profileLinkCopyFailed: 'تعذر نسخ الرابط. حاول مرة أخرى.',
    profileLogoTitle: 'شعار المطعم (Logo)',
    profileLogoBadge: 'الرمز الرسمي',
    profileChangeLogo: 'تغيير الشعار',
    profileRemoveLogo: 'إزالة',
    profileRemoveLogoUnavailable: 'يمكن إزالة اختيار شعار جديد قبل حفظه فقط.',
    profileCoverTitle: 'صورة الغلاف والترويسة',
    profileCoverRatio: 'نسبة العرض 3:1',
    profileChangeCover: 'استبدال صورة الغلاف',
    profileActionContext: 'إعدادات الهوية والعلامة التجارية',
    profileCancelChanges: 'إلغاء التغييرات',
    profileChangesCancelled: 'تم التراجع عن التغييرات غير المحفوظة.',
    profileRequiredField: 'هذا الحقل مطلوب.',
    profileSlugValidation: 'استخدم أحرفًا صغيرة وأرقامًا وشرطات مفردة فقط.',
    profileLoading: 'جاري تحميل ملف المطعم…',
    profileMediaEmpty: 'لا توجد صورة مضافة حاليًا.',
    profileLocalizationSectionDesc: 'إدارة الإعدادات الخاصة بالمنطقة واللغة.',
    profileContactSectionDesc: 'كيف يتواصل الزبائن معك وأين يجدونك.',
    profileDeliverySectionDesc: 'اضبط توفر الخدمة وقواعد الطلب.',
    profileSaveIdentityChanges: 'حفظ تغييرات الهوية',
    profileSaveLocalization: 'حفظ الإعدادات المحلية',
    profileSaveContactInfo: 'حفظ بيانات التواصل',
    profileLiveSync: 'مزامنة مباشرة',
    profilePreviewLang: 'لغة المعاينة',
    profilePreviewDeviceLabel: 'الجهاز',
    profileWorkspaceSubtitle:
      'خصّص هوية مطعمك وإعداداته ومعاينة تجربة الزبون.',
    profileTabIdentity: 'هوية المطعم',
    profileTabLocalization: 'الدولة وإعدادات اللغة',
    profileTabLanguages: 'اللغات والترجمة',
    profileLanguagesSectionDesc: 'حدد اللغة الأساسية للمطعم واللغات التي تظهر للزبائن.',
    profileLocaleDefaultLabel: 'اللغة الأساسية',
    profileLocaleSupportedHeading: 'اللغات المدعومة',
    profileLocaleTranslationModeLabel: 'وضع الترجمة',
    profileLocaleDirectionRtl: 'RTL',
    profileLocaleDirectionLtr: 'LTR',
    profileLocaleSave: 'حفظ إعدادات اللغات',
    profileLocaleSaving: 'جاري حفظ إعدادات اللغات…',
    profileLocaleSaved: 'تم حفظ إعدادات اللغات بنجاح.',
    profileLocaleLoading: 'جاري تحميل إعدادات اللغات…',
    profileLocaleLoadError: 'تعذر تحميل إعدادات اللغات. حاول مرة أخرى.',
    profileLocaleRetry: 'إعادة المحاولة',
    profileLocaleSaveError: 'تعذر حفظ إعدادات اللغات. حاول مرة أخرى.',
    profileLocaleMissingTranslations:
      'لا يمكن تغيير اللغة الأساسية لأن بعض المحتوى لا يملك ترجمة منشورة بهذه اللغة.',
    profileLocaleMissingCountsRestaurant: 'المطعم',
    profileLocaleMissingCountsCategories: 'التصنيفات',
    profileLocaleMissingCountsMenuItems: 'الوجبات',
    profileLocaleReadOnlyNotice: 'لا تملك صلاحية إدارة لغات المطعم.',
    profileLocaleDemoNotice: 'سجّل الدخول بحساب مطعم لإدارة اللغات عبر الخادم.',
    profileLocalePrimaryBadge: 'اللغة الأساسية',
    profileTranslationModeManualOnly: 'ManualOnly',
    profileTranslationModeManualOnlyDesc: 'لا يتم إنشاء ترجمات تلقائية.',
    profileTranslationModeAutoGenerateDrafts: 'إنشاء مسودات للمراجعة',
    profileTranslationModeAutoGenerateDraftsDesc: 'يتم إنشاء مسودات ترجمة تحتاج مراجعة.',
    profileTranslationModeAutoPublish: 'مسودات للمراجعة (إعداد قديم)',
    profileTranslationModeAutoPublishDesc: 'ينشئ مسودات للمراجعة اليدوية.',
    profileTranslationModeValidatedAutoPublish: 'النشر التلقائي بعد التحقق',
    profileTranslationModeValidatedAutoPublishDesc: 'ينشر الترجمات التي اجتازت الفحوص ويحيل الحالات الاستثنائية للمراجعة.',
    profileTranslationModeValidatedPaused: 'النشر التلقائي متوقف على الخادم. تُحفظ الترجمات كمسودات عند توفر المزوّد.',
    translationReviewEyebrow: 'الترجمة',
    translationReviewTitle: 'مراجعة الترجمات',
    translationReviewLead: 'راجع مسودات الترجمات قبل نشرها للزبائن.',
    translationReviewRefresh: 'تحديث',
    translationReviewRefreshing: 'جاري التحديث…',
    translationReviewRetryLoad: 'إعادة المحاولة',
    translationReviewLoading: 'جاري تحميل الترجمات…',
    translationReviewListErrorTitle: 'تعذر تحميل قائمة الترجمات',
    translationReviewListError: 'حدث خطأ أثناء تحميل الترجمات. حاول مرة أخرى.',
    translationReviewEmptyTitle: 'لا توجد ترجمات',
    translationReviewEmptyDescription: 'لا توجد ترجمات بحاجة للمراجعة.',
    translationReviewDemoTitle: 'لا يوجد مطعم مرتبط',
    translationReviewDemoNotice: 'سجّل الدخول بحساب مطعم لمراجعة الترجمات عبر الخادم.',
    translationReviewFilterLocale: 'اللغة',
    translationReviewFilterEntityType: 'نوع الكيان',
    translationReviewFilterStatus: 'الحالة',
    translationReviewFilterAll: 'الكل',
    translationReviewBulkApprove: 'اعتماد المحدد',
    translationReviewColEntity: 'الكيان',
    translationReviewColType: 'النوع',
    translationReviewColLocale: 'اللغة',
    translationReviewColStatus: 'الحالة',
    translationReviewColSource: 'المصدر',
    translationReviewColUpdated: 'آخر تحديث',
    translationReviewColActions: 'إجراءات',
    translationReviewReviewEdit: 'مراجعة/تعديل',
    translationReviewApprove: 'اعتماد',
    translationReviewRetry: 'إعادة المحاولة',
    translationReviewStaleBadge: 'قديم',
    translationReviewJobFailed: 'تعذّر إنشاء مسودة الترجمة. يمكنك إعادة المحاولة.',
    translationReviewPublishedOutdated: 'منشور سابق لإصدار قديم من المصدر',
    translationReviewPublishedUnavailable: 'منشور محفوظ للغة غير مفعّلة',
    translationReviewValidationBlocked: 'حُجبت المخرجات لأنها لم تجتز فحوص النص أو اللغة أو الأرقام والقياسات.',
    translationReviewFoodSafety: 'راجع معلومات مسببات الحساسية والقيود الغذائية قبل الاعتماد.',
    translationReviewMeaningChanged: 'قد تكون الترجمة غيّرت معنى النص أو أضافت تفاصيل. راجعها قبل الاعتماد.',
    translationReviewUncertain: 'تحتاج الترجمة إلى مراجعة للتأكد من المعنى أو اللغة.',
    translationReviewSourceUnchanged: 'بقي جزء من نص المصدر دون ترجمة. راجعه قبل الاعتماد.',
    translationReviewAssessmentUnavailable: 'تعذّر إكمال التقييم الدلالي. راجع الترجمة قبل اعتمادها.',
    translationReviewProtectedManual: 'المنشور اليدوي محمي. يتطلب استبداله اعتمادًا صريحًا.',
    translationReviewProviderCredentials: 'تعذّر استخدام مزوّد الترجمة. راجع مسؤول الخدمة.',
    translationReviewProviderBusy: 'تعذّرت الترجمة مؤقتًا. أعد المحاولة لاحقًا.',
    translationReviewConfirmSource: 'حفظ المسودة اليدوية بعد مراجعة إصدار المصدر الحالي',
    translationReviewStaleWarning:
      'المحتوى الأصلي تغيّر بعد إنشاء هذه المسودة. راجع المحتوى أو أعد المحاولة قبل الاعتماد.',
    translationReviewModalTitle: 'مراجعة الترجمة',
    translationReviewCloseModal: 'إغلاق',
    translationReviewPublishedHeading: 'المنشور حاليًا',
    translationReviewDraftHeading: 'مسودة قابلة للتعديل',
    translationReviewFieldName: 'الاسم',
    translationReviewFieldDescription: 'الوصف',
    translationReviewFieldAddress: 'العنوان',
    translationReviewSaveDraft: 'حفظ المسودة',
    translationReviewSavingDraft: 'جاري الحفظ…',
    translationReviewDraftSaved: 'تم حفظ المسودة.',
    translationReviewApproved: 'تم اعتماد الترجمة.',
    translationReviewBulkApproved: 'تم اعتماد الترجمات المحددة.',
    translationReviewRetried: 'تمت إعادة محاولة الترجمة.',
    translationReviewActionError: 'تعذر تنفيذ الإجراء. حاول مرة أخرى.',
    translationReviewErrorForbidden: 'ليست لديك صلاحية لتنفيذ هذا الإجراء.',
    translationReviewDraftNameRequired: 'الاسم مطلوب.',
    translationReviewDraftNameTooLong: 'الاسم أطول من الحد المسموح.',
    translationReviewDraftDescriptionTooLong: 'الوصف أطول من الحد المسموح.',
    translationReviewDraftAddressTooLong: 'العنوان أطول من الحد المسموح.',
    translationReviewEntityRestaurant: 'المطعم',
    translationReviewEntityCategory: 'تصنيف',
    translationReviewEntityMenuItem: 'وجبة',
    translationReviewStatusNeedsReview: 'تحتاج مراجعة',
    translationReviewStatusFailed: 'فشلت',
    translationReviewStatusPending: 'قيد الانتظار',
    translationReviewStatusApproved: 'معتمدة',
    translationReviewStatusPublished: 'منشورة',
    translationReviewStartDraft: 'حفظ مسودة من النص المنشور',
    translationReviewSourceOriginal: 'أصلي',
    translationReviewSourceMachine: 'آلي',
    translationReviewSourceManual: 'يدوي',
    translationReviewSourceTranslationMemory: 'ذاكرة ترجمة',
    translationReviewDirectionRtl: 'RTL',
    translationReviewDirectionLtr: 'LTR',
    profileTabContact: 'معلومات التواصل',
    profileTabDelivery: 'التوصيل والطلبات',
    profilePublishLive: 'نشر مباشر',
    profilePublishUnavailable:
      'ميزة النشر المباشر ستتاح بعد ربط خدمة النشر. التغييرات المحفوظة تظهر حاليًا في رابط المطعم العام.',
    profilePreviewSynced: 'تمت مزامنة المعاينة',
    profileUnsavedChanges: 'تغييرات غير محفوظة',
    profilePreviewStudio: 'استوديو المعاينة',
    saveProfile: 'حفظ الإعدادات',
    profileDeliverySettingsTitle: 'إعدادات التوصيل والطلبات',
    profileEnablePickup: 'تفعيل الاستلام من المطعم',
    profileEnableDelivery: 'تفعيل خدمة التوصيل',
    profileDeliveryFee: 'رسوم التوصيل',
    profileMinimumOrder: 'الحد الأدنى للطلب',
    profileTaxRate: 'نسبة الضريبة',
    profileCurrencyCode: 'رمز العملة',
    profileOrderingMethodRequired: 'يجب تفعيل الاستلام أو التوصيل على الأقل.',
    profileSettingsLoadError: 'تعذر تحميل إعدادات المطعم. حاول مرة أخرى.',
    profileSettingsRetry: 'إعادة المحاولة',
    profileSettingsSaved: 'تم حفظ إعدادات التوصيل والطلبات بنجاح.',
    profileSaveRestaurant: 'حفظ ملف المطعم',
    profileSavingRestaurant: 'جاري حفظ ملف المطعم…',
    profileUploadingLogo: 'جاري رفع الشعار…',
    profileUploadingCoverImage: 'جاري رفع صورة الغلاف…',
    profileLogoUploadFailed: 'تعذر رفع الشعار. حاول مجددًا.',
    profileCoverUploadFailed: 'تعذر رفع صورة الغلاف. حاول مجددًا.',
    profileUnsupportedImageType: 'نوع الصورة غير مدعوم. استخدم JPEG أو PNG أو WebP.',
    profileImageTooLarge: 'حجم الصورة كبير جدًا. الحد الأقصى 5 ميجابايت.',
    profileInvalidAccentColor: 'لون Accent غير صالح. استخدم صيغة مثل #9C3D2E.',
    profileUnsavedBrandingPreview: 'معاينة الهوية غير محفوظة — اضغط حفظ ملف المطعم للاحتفاظ بالتغييرات.',
    profileReloadFailed: 'تم الحفظ لكن تعذر إعادة تحميل الملف. حاول تحديث الصفحة.',
    profileTimeZoneSaveFailed: 'تم حفظ ملف المطعم لكن تعذّر حفظ المنطقة الزمنية. تأكد أنها معرّف صحيح مثل Asia/Amman.',
    profileSaveOrderingSettings: 'حفظ إعدادات التوصيل والطلبات',
    profileRestaurantSaved: 'تم حفظ ملف المطعم بنجاح.',
    profilePartiallySaved: 'حُفظ محتوى الملف وبيانات الاتصال. تعذّر إكمال حفظ الوسائط أو المنطقة الزمنية.',
    profileValidationNonNegative: 'يجب أن تكون القيمة صفرًا أو أكثر.',
    profileValidationTaxRate: 'نسبة الضريبة يجب أن تكون بين 0 و100.',
    profileValidationCurrency: 'أدخل رمز عملة من 3 أحرف (مثل SAR).',
    profileCurrencyCodeHelp:
      'أدخل رمز العملة المعياري من 3 أحرف مثل USD أو SYP. ستظهر الأسعار بالرمز المناسب تلقائيًا عند توفره.',
    profileValidationCurrencySymbol: 'استخدم رمز عملة من 3 أحرف إنجليزية فقط (مثل USD)، وليس رمزًا مثل $.',
    previewTitle: 'معاينة مباشرة',
    fullPreview: 'معاينة كاملة',
    profilePreviewLoadingMenu: 'جاري تحميل معاينة القائمة…',
    profilePreviewEmptyMenu:
      'لم تضف وجبات إلى قائمتك بعد. أضف تصنيفًا ووجبة من صفحة إدارة القائمة لتظهر هنا.',
    profilePreviewErrorMenu: 'تعذر تحميل معاينة القائمة. حاول مجددًا.',
    profilePreviewRetry: 'إعادة المحاولة',
    profilePreviewRefresh: 'تحديث المعاينة',
    profilePreviewRealMenu: 'معاينة القائمة الفعلية',
    profilePreviewDemoMode: 'وضع معاينة تجريبي — بيانات قائمة تجريبية فقط',
    publicMenuNotFound: 'تعذر العثور على المطعم أو القائمة غير متاحة.',
    publicMenuUnavailable: 'تعذر تحميل القائمة حاليًا. حاول مجددًا.',
    publicMenuEmpty: 'لا توجد وجبات متاحة حالياً.',
    closePreview: 'إغلاق',
    closePreviewAria: 'إغلاق المعاينة',
    loginBrand: 'إدارة المطعم',
    loginTitle: 'مرحبًا بعودتك',
    loginDescription: 'سجّل الدخول لإدارة ملف المطعم والقائمة والإعدادات.',
    loginEmailLabel: 'البريد الإلكتروني',
    loginPasswordLabel: 'كلمة المرور',
    loginSubmit: 'تسجيل الدخول',
    loginSubmitting: 'جاري تسجيل الدخول…',
    loginShowPassword: 'إظهار كلمة المرور',
    loginHidePassword: 'إخفاء كلمة المرور',
    loginInvalidCredentials: 'البريد الإلكتروني أو كلمة المرور غير صحيحة.',
    loginTooManyAttempts: 'محاولات تسجيل الدخول كثيرة جدًا. حاول مرة أخرى لاحقًا.',
    loginNetworkError: 'تعذر تسجيل الدخول حاليًا. حاول مرة أخرى.',
    loginEmailRequired: 'البريد الإلكتروني مطلوب.',
    loginEmailInvalid: 'أدخل بريدًا إلكترونيًا صالحًا.',
    loginPasswordRequired: 'كلمة المرور مطلوبة.',
    loginUnsupportedRole:
      'لا يمكن استخدام هذا الحساب هنا. تواصل مع مسؤول المطعم إذا كنت تعتقد أن هذا خطأ.',
    adminSidebarLabel: 'قائمة إدارة المطعم',
    adminNavLabel: 'التنقل الرئيسي',
    adminNavDashboard: 'لوحة التحكم',
    adminNavRestaurantProfile: 'ملف المطعم',
    adminNavOrders: 'إدارة الطلبات',
    adminNavMenu: 'إدارة القائمة',
    adminNavStaff: 'إدارة الموظفين',
    adminNavTables: 'إدارة الطاولات',
    adminNavTranslationReview: 'إدارة الترجمات',
    adminPageStaff: 'إدارة الموظفين',
    adminPageOrders: 'إدارة الطلبات',
    adminPageMenu: 'إدارة القائمة',
    adminLogout: 'تسجيل الخروج',
    adminOpenSidebar: 'فتح القائمة الجانبية',
    adminCloseSidebar: 'إغلاق القائمة الجانبية',
    adminPageDashboard: 'لوحة التحكم',
    adminPageRestaurantProfile: 'ملف المطعم',
    adminRoleOwner: 'مالك المطعم',
    adminRoleManager: 'مدير المطعم',
    adminRestaurantLogoAlt: 'شعار المطعم',
    adminLanguageGroup: 'اختيار اللغة',
    adminSwitchToEnglish: 'تبديل لغة الواجهة إلى الإنجليزية',
    adminSwitchToArabic: 'تبديل لغة الواجهة إلى العربية',
    adminDashboardEyebrow: 'لوحة التحكم',
    adminDashboardWelcome: 'مرحبًا بك في لوحة إدارة المطعم',
    adminDashboardLead:
      'هيكل لوحة التحكم جاهز. ابدأ بإعداد ملف المطعم، وستُضاف بقية الأقسام تدريجيًا.',
    adminDashboardRoleLabel: 'دورك الحالي:',
    adminDashboardDemoNotice: 'بيانات تجريبية لمعاينة لوحة التحكم',
    adminDashboardStatMenuItems: 'الوجبات',
    adminDashboardStatOrders: 'الطلبات',
    adminDashboardStatStaff: 'الموظفون',
    adminDashboardReadyTitle: 'لوحة التحكم جاهزة',
    adminDashboardReadyDescription:
      'يمكنك الآن التنقل بين الأقسام المتاحة. ابدأ بملف المطعم لضبط الهوية والمعاينة.',
    adminDashboardGoToProfile: 'الانتقال إلى ملف المطعم',
    adminDashboardGoToOrders: 'الانتقال إلى إدارة الطلبات',
    adminDashboardGoToMenu: 'الانتقال إلى إدارة القائمة',
    adminDashboardComingSoonLabel: 'أقسام قادمة',
    adminDashboardMenuTitle: 'إدارة القائمة',
    adminDashboardMenuDescription: 'أدر التصنيفات والوجبات وصور الأطباق من صفحة واحدة.',
    adminDashboardOrdersTitle: 'الطلبات',
    adminDashboardOrdersDescription: 'تابع الطلبات وحدّث حالتها من صفحة إدارة الطلبات.',
    adminDashboardStaffTitle: 'الموظفون',
    adminDashboardStaffDescription: 'ستظهر إدارة الموظفين هنا لاحقًا.',
    adminDashboardRefresh: 'تحديث',
    adminDashboardStatsAria: 'إحصائيات لوحة التحكم',
    adminDashboardStatTodayOrders: 'طلبات اليوم',
    adminDashboardStatActiveOrders: 'قيد التنفيذ',
    adminDashboardStatTodaySales: 'مبيعات اليوم',
    adminDashboardStatAverageOrder: 'متوسط الطلب',
    adminDashboardRecentOrders: 'الطلبات الحديثة',
    adminDashboardViewAllOrders: 'عرض جميع الطلبات',
    adminDashboardOrdersLoading: 'جاري تحميل الطلبات...',
    adminDashboardOrdersEmptyTitle: 'لا توجد طلبات حديثة',
    adminDashboardOrdersEmptyHint: 'ستظهر الطلبات الجديدة هنا عند وصولها.',
    adminDashboardColOrderNumber: 'رقم الطلب',
    adminDashboardColType: 'النوع',
    adminDashboardColTime: 'الوقت',
    adminDashboardColCustomer: 'العميل',
    adminDashboardColTotal: 'الإجمالي',
    adminDashboardColStatus: 'الحالة',
    adminDashboardColAction: 'الإجراء',
    adminDashboardOrderDetails: 'تفاصيل',
    adminDashboardQuickActions: 'إجراءات سريعة',
    adminDashboardQuickAddItem: 'إضافة طبق / صنف جديد',
    adminDashboardQuickOrders: 'إدارة الطلبات',
    adminDashboardQuickTables: 'إدارة الطاولات',
    adminDashboardQuickStaff: 'إدارة الموظفين',
    adminDashboardActivityTitle: 'نشاط الطلبات',
    adminDashboardActivityRange: 'آخر 7 أيام',
    adminDashboardActivityPlaceholder: 'سيتم عرض نشاط الطلبات هنا',
    adminDashboardLoadError: 'تعذّر تحميل إحصائيات لوحة التحكم. الأرقام غير متاحة حاليًا، حاول مرة أخرى.',
    adminDashboardOrdersLoadError: 'تعذّر تحميل الطلبات الحديثة.',
    adminDashboardRetry: 'إعادة المحاولة',
    adminDashboardActivityLoadError: 'تعذّر تحميل نشاط الطلبات.',
    adminDashboardActivityEmpty: 'لا توجد طلبات خلال آخر 7 أيام.',
    adminDashboardActivityOrders: 'طلبات',
    adminDashboardActivityToday: 'اليوم',
    adminMenuDuplicateCategoryWarning: 'يوجد تصنيف آخر بنفس الاسم. يمكنك المتابعة، لكن قد يسبب ذلك ارتباكاً.',
    adminMenuImageWillBeRemoved: 'ستُزال الصورة عند الحفظ.',
    adminMenuCategoryMoved: 'تم تحديث ترتيب التصنيفات.',
    tablesStatusArchived: 'مؤرشفة',
    tablesConfirmArchiveTitle: 'أرشفة الطاولة',
    tablesConfirmArchiveMessage: 'ستُخفى الطاولة وتتوقف عن استقبال الطلبات عبر QR. تبقى الطلبات السابقة وسجلها كما هي، ويمكنك استعادتها لاحقاً.',
    tablesConfirmRestoreTitle: 'استعادة الطاولة',
    tablesConfirmRestoreMessage: 'ستعود الطاولة إلى القائمة بحالة «غير نشطة» إلى أن تفعّلها بنفسك.',
    tablesArchiveSuccess: 'تمت أرشفة الطاولة.',
    tablesRestoreSuccess: 'تمت استعادة الطاولة.',
    actionSave: 'حفظ',
    actionEdit: 'تعديل',
    actionDelete: 'حذف',
    actionAdd: 'إضافة',
    actionRefresh: 'تحديث',
    actionView: 'عرض',
    actionClose: 'إغلاق',
    actionCancel: 'إلغاء',
    actionConfirm: 'تأكيد',
    actionSearch: 'بحث',
    actionMoveUp: 'تحريك لأعلى',
    actionMoveDown: 'تحريك لأسفل',
    actionArchive: 'أرشفة',
    actionRestore: 'استعادة',
    actionActivate: 'تفعيل',
    actionDeactivate: 'تعطيل',
    actionCopy: 'نسخ',
    actionPrint: 'طباعة',
    actionDownload: 'تنزيل',
    actionRemoveImage: 'إزالة الصورة',
    actionRetry: 'إعادة المحاولة',
    actionChangeRole: 'تغيير الدور',
    staffEditTitle: 'تعديل بيانات الموظف',
    staffUpdateSuccess: 'تم تحديث بيانات الموظف بنجاح.',
    staffDeactivateTitle: 'تعطيل حساب الموظف',
    staffActivateTitle: 'تفعيل حساب الموظف',
    staffDeactivateConfirm: 'سيُمنع هذا الموظف من تسجيل الدخول حتى تعيد تفعيل حسابه. تبقى بياناته وسجله كما هي.',
    staffActivateConfirm: 'سيتمكن هذا الموظف من تسجيل الدخول مجدداً.',
    staffStatusUpdateSuccess: 'تم تحديث حالة الحساب.',
    staffErrorForbiddenAction: 'لا يمكن تنفيذ هذا الإجراء على هذا الحساب.',
    adminOrdersTableLabel: 'الطاولة',
    kitchenFieldTable: 'الطاولة',
    staffPageTitle: 'إدارة الموظفين',
    staffPageLead: 'اعرض موظفي المطعم، وأضف حسابات جديدة، وحدّث أدوارهم بسهولة.',
    staffAddMember: 'إضافة موظف',
    staffAddFirstMember: 'إضافة أول موظف',
    staffListErrorTitle: 'تعذر تحميل الموظفين',
    staffListError: 'حدث خطأ أثناء تحميل قائمة الموظفين. حاول مرة أخرى.',
    staffRetry: 'إعادة المحاولة',
    staffEmptyTitle: 'لا يوجد موظفون مضافون حتى الآن.',
    staffEmptyDescription: 'ابدأ بإضافة مدير مطعم أو مدير مطبخ لمساعدتك في التشغيل.',
    staffEmptyFiltered: 'لا توجد نتائج مطابقة لعملية البحث أو التصفية المحددة.',
    staffSearchPlaceholder: 'ابحث بالاسم أو البريد أو الهاتف...',
    staffFilterAllRoles: 'كل الأدوار',
    staffFilterAllStatuses: 'كل الحالات',
    staffStatTotal: 'إجمالي الموظفين',
    staffStatActive: 'الحسابات النشطة',
    staffStatRoles: 'الأدوار الحالية',
    staffShowingCount: 'عرض {shown} من أصل {total} موظفين',
    staffAccountLabel: 'حساب إداري',
    staffColName: 'الاسم',
    staffColEmail: 'البريد الإلكتروني',
    staffColPhone: 'الهاتف',
    staffColRole: 'الدور',
    staffColStatus: 'الحالة',
    staffColActions: 'إجراءات',
    staffChangeRole: 'تغيير الدور',
    staffStatusActive: 'نشط',
    staffStatusInactive: 'غير نشط',
    staffRoleManager: 'مدير المطعم',
    staffRoleKitchen: 'مدير المطبخ',
    staffCreateTitle: 'إضافة موظف جديد',
    staffCreateSubmit: 'حفظ الموظف',
    staffCreateSuccess: 'تم إنشاء الموظف بنجاح.',
    staffChangeRoleTitle: 'تغيير دور الموظف',
    staffChangeRoleSubmit: 'حفظ التغيير',
    staffRoleUpdateSuccess: 'تم تحديث الدور بنجاح.',
    staffCurrentRole: 'الدور الحالي',
    staffNewRole: 'الدور الجديد',
    staffFormEmail: 'البريد الإلكتروني',
    staffFormPassword: 'كلمة المرور',
    staffFormFullName: 'الاسم الكامل',
    staffFormPhone: 'رقم الهاتف (اختياري)',
    staffFormRole: 'الدور',
    staffCancel: 'إلغاء',
    staffSaving: 'جاري الحفظ…',
    staffCloseModal: 'إغلاق النافذة',
    staffErrorValidation: 'تحقق من الحقول وأعد المحاولة.',
    staffErrorDuplicateEmail: 'البريد الإلكتروني مستخدم مسبقًا.',
    staffErrorTooManyRequests: 'عدد المحاولات كبير جدًا. حاول لاحقًا.',
    staffErrorGeneric: 'تعذر إكمال العملية. حاول مرة أخرى.',
    staffMissingContextTitle: 'سياق المطعم غير متوفر',
    staffMissingContextDescription:
      'لا يمكن إدارة الموظفين بدون معرف مطعم في الجلسة الحالية.',
    tablesPageTitle: 'إدارة الطاولات',
    tablesPageLead: 'أنشئ طاولات المطعم، وولّد رموز QR، واطبع بطاقات الطلب من مكان واحد.',
    tablesAddTable: 'إضافة طاولة',
    tablesAddFirstTable: 'إضافة أول طاولة',
    tablesPrintAll: 'طباعة الكل (A4)',
    tablesListErrorTitle: 'تعذر تحميل الطاولات',
    tablesListError: 'حدث خطأ أثناء تحميل قائمة الطاولات. حاول مرة أخرى.',
    tablesRetry: 'إعادة المحاولة',
    tablesEmptyTitle: 'لا توجد طاولات مضافة حتى الآن.',
    tablesEmptyDescription: 'ابدأ بإضافة طاولات المطعم لتفعيل الطلب عبر QR.',
    tablesEmptyFiltered: 'لا توجد طاولات مطابقة لعملية البحث أو التصفية المحددة.',
    tablesSearchPlaceholder: 'ابحث باسم الطاولة أو المنطقة...',
    tablesFilterAllZones: 'كل المناطق',
    tablesFilterAllStatuses: 'كل الحالات',
    tablesStatTotal: 'إجمالي الطاولات',
    tablesStatActive: 'الطاولات النشطة',
    tablesStatZones: 'المناطق',
    tablesShowingCount: 'عرض {shown} من أصل {total} طاولات',
    tablesColZone: 'المنطقة',
    tablesColStatus: 'الحالة',
    tablesStatusActive: 'نشطة',
    tablesStatusInactive: 'غير نشطة',
    tablesNoZone: 'بدون منطقة',
    tablesQrUnavailable: 'تعذر إنشاء رمز QR',
    tablesActionEdit: 'تعديل',
    tablesActionPrint: 'طباعة البطاقة',
    tablesActionDownloadQr: 'تنزيل QR',
    tablesActionActivate: 'تفعيل',
    tablesActionDeactivate: 'إيقاف',
    tablesActionRegenerateToken: 'تجديد الرمز',
    tablesCreateTitle: 'إضافة طاولة جديدة',
    tablesCreateSubmit: 'حفظ الطاولة',
    tablesCreateSuccess: 'تم إنشاء الطاولة بنجاح.',
    tablesEditTitle: 'تعديل الطاولة',
    tablesEditSubmit: 'حفظ التعديل',
    tablesUpdateSuccess: 'تم تحديث الطاولة بنجاح.',
    tablesFormName: 'اسم الطاولة',
    tablesFormZone: 'المنطقة (اختياري)',
    tablesFormActiveOnCreate: 'تفعيل الطاولة فور الإنشاء',
    tablesCancel: 'إلغاء',
    tablesSaving: 'جاري الحفظ…',
    tablesCloseModal: 'إغلاق',
    tablesErrorValidation: 'تحقق من الحقول وأعد المحاولة.',
    tablesErrorConflict: 'تعارض في بيانات الطاولة. حاول مرة أخرى.',
    tablesErrorTooManyRequests: 'طلبات كثيرة جدًا. حاول لاحقًا.',
    tablesErrorGeneric: 'تعذر إكمال العملية. حاول مرة أخرى.',
    tablesMissingContextTitle: 'لا يوجد مطعم مرتبط بالحساب',
    tablesMissingContextDescription: 'سجّل الدخول بحساب مالك مطعم لإدارة الطاولات.',
    tablesConfirmDeactivateTitle: 'إيقاف الطاولة',
    tablesConfirmDeactivateMessage: 'سيتوقف رمز QR عن قبول الطلبات الجديدة حتى تعيد تفعيل الطاولة.',
    tablesConfirmDeactivateSubmit: 'إيقاف الطاولة',
    tablesConfirmActivateTitle: 'تفعيل الطاولة',
    tablesConfirmActivateMessage: 'سيتمكن الزبائن من الطلب عبر رمز QR لهذه الطاولة.',
    tablesConfirmActivateSubmit: 'تفعيل الطاولة',
    tablesConfirmRegenerateTitle: 'تجديد رمز QR',
    tablesConfirmRegenerateMessage: 'سيتوقف الرمز الحالي عن العمل. ستحتاج لطباعة بطاقة QR جديدة.',
    tablesConfirmRegenerateSubmit: 'تجديد الرمز',
    tablesDeactivateSuccess: 'تم إيقاف الطاولة.',
    tablesActivateSuccess: 'تم تفعيل الطاولة.',
    tablesRegenerateSuccess: 'تم تجديد رمز QR.',
    tablesPrintScanToOrder: 'امسح الرمز للطلب من طاولتك',
    tablesCardSubtitle: 'امسح الرمز لعرض المنيو وبدء الطلب',
    tablesCardOrderFromPhone: 'اطلب مباشرة من هاتفك',
    tablesCardScanEnglish: 'Scan to view the menu',
    tablesOrderTemporarilyDisabled: 'الطلب معطل مؤقتًا',
    tablesReactivateNow: 'إعادة التفعيل الآن',
    kitchenEyebrow: 'المطبخ',
    kitchenTitle: 'لوحة المطبخ',
    kitchenLead: 'تابع الطلبات النشطة وحدّث حالة التحضير.',
    kitchenRoleLabel: 'الدور الحالي',
    kitchenRoleKitchenManager: 'مدير المطبخ',
    kitchenLogout: 'تسجيل الخروج',
    kitchenRefresh: 'تحديث',
    kitchenRefreshing: 'جاري التحديث…',
    kitchenRetry: 'إعادة المحاولة',
    kitchenBoardErrorTitle: 'تعذر تحميل الطلبات',
    kitchenBoardError: 'حدث خطأ أثناء تحميل لوحة المطبخ. حاول مرة أخرى.',
    kitchenColumnNew: 'طلبات جديدة',
    kitchenColumnPreparing: 'قيد التحضير',
    kitchenColumnReady: 'جاهزة',
    kitchenColumnEmpty: 'لا توجد طلبات في هذا العمود.',
    kitchenMobileTabsLabel: 'أعمدة الطلبات',
    kitchenOrderTypePickup: 'استلام',
    kitchenOrderTypeDelivery: 'توصيل',
    kitchenStatusNew: 'جديد',
    kitchenStatusPreparing: 'قيد التحضير',
    kitchenStatusReady: 'جاهز',
    kitchenItemsCount: 'البنود',
    kitchenDeliveryIndicator: 'توصيل',
    kitchenViewDetails: 'عرض التفاصيل',
    kitchenStartPreparing: 'بدء التحضير',
    kitchenMarkReady: 'تعليم كجاهز',
    kitchenReadyWaiting: 'بانتظار الاستلام أو التسليم',
    kitchenUpdating: 'جاري التحديث…',
    kitchenLoadMore: 'تحميل المزيد',
    kitchenLoadingMore: 'جاري التحميل…',
    kitchenLoadMoreError: 'تعذر تحميل المزيد من الطلبات.',
    kitchenDetailsTitle: 'تفاصيل الطلب',
    kitchenCloseDetails: 'إغلاق التفاصيل',
    kitchenDetailsLoading: 'جاري تحميل التفاصيل…',
    kitchenDetailsError: 'تعذر تحميل تفاصيل الطلب.',
    kitchenFieldOrderNumber: 'رقم الطلب',
    kitchenFieldStatus: 'الحالة',
    kitchenFieldOrderType: 'نوع الطلب',
    kitchenFieldCreatedAt: 'وقت الإنشاء',
    kitchenFieldGuestName: 'اسم الضيف',
    kitchenFieldGuestPhone: 'هاتف الضيف',
    kitchenFieldDeliveryAddress: 'عنوان التوصيل',
    kitchenFieldOrderNotes: 'ملاحظات الطلب',
    kitchenFieldTotal: 'الإجمالي',
    kitchenFieldDeliveryFee: 'رسوم التوصيل',
    kitchenItemsHeading: 'البنود',
    kitchenStatusUpdateSuccess: 'تم تحديث حالة الطلب.',
    kitchenErrorConflict: 'تغيّرت حالة الطلب أو لم يعد الانتقال صالحًا. تم تحديث اللوحة.',
    kitchenErrorForbidden: 'ليست لديك صلاحية لتنفيذ هذا الإجراء.',
    kitchenErrorNotFound: 'الطلب لم يعد متاحًا. تم تحديث اللوحة.',
    kitchenErrorTooManyRequests: 'عدد المحاولات كبير جدًا. حاول لاحقًا.',
    kitchenErrorGeneric: 'تعذر إكمال العملية. حاول مرة أخرى.',
    kitchenMissingContextTitle: 'سياق المطعم غير متوفر',
    kitchenMissingContextDescription:
      'لا يمكن عرض لوحة المطبخ بدون معرف مطعم في الجلسة الحالية.',
    adminOrdersEyebrow: 'العمليات التشغيلية',
    adminOrdersTitle: 'إدارة الطلبات',
    adminOrdersLead: 'تحكم في تدفق الطلبات وحالاتها لضمان أفضل تجربة لضيوفك.',
    adminOrdersRefresh: 'تحديث البيانات',
    adminOrdersRefreshing: 'جاري التحديث…',
    adminOrdersRetry: 'إعادة المحاولة',
    adminOrdersLoading: 'جاري تحميل الطلبات…',
    adminOrdersListErrorTitle: 'تعذر تحميل الطلبات',
    adminOrdersListError: 'حدث خطأ أثناء تحميل الطلبات. حاول مرة أخرى.',
    adminOrdersLoadMoreError: 'تعذر تحميل المزيد من الطلبات.',
    adminOrdersEmptyTitle: 'لا توجد طلبات',
    adminOrdersEmptyDescription: 'لم يتم استلام أي طلبات بعد.',
    adminOrdersFiltersLabel: 'تصفية حسب الحالة',
    adminOrdersFilterAll: 'الكل',
    adminOrdersStatusNew: 'جديد',
    adminOrdersStatusPreparing: 'قيد التحضير',
    adminOrdersStatusReady: 'جاهز',
    adminOrdersStatusCompleted: 'مكتمل',
    adminOrdersStatusCancelled: 'ملغى',
    adminOrdersTypePickup: 'استلام',
    adminOrdersTypeDelivery: 'توصيل',
    adminOrdersColNumber: 'رقم الطلب',
    adminOrdersColCreatedAt: 'وقت الإنشاء',
    adminOrdersColType: 'نوع الطلب',
    adminOrdersColGuest: 'اسم الضيف',
    adminOrdersColPhone: 'هاتف الضيف',
    adminOrdersColStatus: 'الحالة',
    adminOrdersColTotal: 'الإجمالي',
    adminOrdersColActions: 'إجراءات',
    adminOrdersViewDetails: 'التفاصيل',
    adminOrdersViewLabel: 'طريقة عرض الطلبات',
    adminOrdersViewTable: 'جدول',
    adminOrdersViewCards: 'بطاقات',
    adminOrdersActionStartPreparing: 'بدء التحضير',
    adminOrdersActionMarkReady: 'تعليم كجاهز',
    adminOrdersActionComplete: 'تعليم كمكتمل',
    adminOrdersActionCancel: 'إلغاء',
    adminOrdersCancelConfirmTitle: 'تأكيد الإلغاء',
    adminOrdersCancelConfirmMessage: 'هل تريد إلغاء هذا الطلب؟',
    adminOrdersCancelConfirmDismiss: 'تراجع',
    adminOrdersCancelConfirmSubmit: 'إلغاء الطلب',
    adminOrdersDetailsTitle: 'تفاصيل الطلب',
    adminOrdersCloseDetails: 'إغلاق التفاصيل',
    adminOrdersDetailsLoading: 'جاري تحميل التفاصيل…',
    adminOrdersDetailsError: 'تعذر تحميل تفاصيل الطلب.',
    adminOrdersItemsHeading: 'البنود',
    adminOrdersFieldUpdatedAt: 'آخر تحديث',
    adminOrdersFieldDeliveryAddress: 'عنوان التوصيل',
    adminOrdersFieldNotes: 'ملاحظات الطلب',
    adminOrdersFieldSubtotal: 'المجموع الفرعي',
    adminOrdersFieldDiscount: 'الخصم',
    adminOrdersFieldTax: 'الضريبة',
    adminOrdersFieldDeliveryFee: 'رسوم التوصيل',
    adminOrdersFieldTotal: 'الإجمالي',
    adminOrdersStatusUpdateSuccess: 'تم تحديث حالة الطلب.',
    adminOrdersErrorConflict: 'تغيّرت حالة الطلب أو لم يعد الانتقال صالحًا. تم تحديث القائمة.',
    adminOrdersErrorForbidden: 'ليست لديك صلاحية لتنفيذ هذا الإجراء.',
    adminOrdersErrorNotFound: 'الطلب لم يعد متاحًا. تم تحديث القائمة.',
    adminOrdersErrorTooManyRequests: 'عدد المحاولات كبير جدًا. حاول لاحقًا.',
    adminOrdersErrorGeneric: 'تعذر إكمال العملية. حاول مرة أخرى.',
    adminOrdersMissingContextTitle: 'سياق المطعم غير متوفر',
    adminOrdersMissingContextDescription:
      'لا يمكن إدارة الطلبات بدون معرف مطعم في الجلسة الحالية.',
    adminOrdersLoadMore: 'تحميل المزيد',
    adminOrdersSearchLabel: 'بحث الطلبات',
    adminOrdersSearchPlaceholder: 'رقم الطلب أو اسم الضيف...',
    adminOrdersAdditionalFiltersLabel: 'فلاتر إضافية',
    adminOrdersFilterTypeLabel: 'نوع الطلب',
    adminOrdersFilterGuestLabel: 'الضيف',
    adminOrdersFilterAllTypes: 'كل أنواع الطلبات',
    adminOrdersFilterAllGuests: 'جميع الضيوف',
    adminOrdersClearFilters: 'مسح الفلاتر',
    adminOrdersShowing: 'عرض',
    adminOrdersOf: 'من أصل',
    adminOrdersOrdersWord: 'طلبات',
    adminOrdersFilteredEmptyTitle: 'لا توجد نتائج مطابقة',
    adminOrdersFilteredEmptyDescription: 'حاول تغيير الفلاتر أو الكلمات المفتاحية.',
    adminOrdersGuestFallback: 'ضيف',
    adminOrderDetailsLead: 'إدارة مراجعة طلبات العملاء',
    adminOrderDetailsItemsHeading: 'بنود الطلب',
    adminOrderDetailsColProduct: 'المنتج',
    adminOrderDetailsColQuantity: 'الكمية',
    adminOrderDetailsColPrice: 'السعر',
    adminOrderDetailsTimelineTitle: 'حالة الطلب',
    adminOrderDetailsTimelineCreated: 'تم إنشاء الطلب',
    adminOrderDetailsTimelinePreparing: 'قيد التحضير',
    adminOrderDetailsTimelineReady: 'جاهز',
    adminOrderDetailsTimelineCompleted: 'مكتمل',
    adminOrderDetailsTimelineCancelled: 'ملغى',
    adminOrderDetailsTimelinePreparingHint: 'بدأ المطعم بتحضير الطلب',
    adminOrderDetailsTimelineReadyHint: 'الطلب جاهز للتسليم أو الاستلام',
    adminOrderDetailsTimelineCompletedHint: 'تم إكمال الطلب بنجاح',
    adminOrderDetailsTimelineCancelledHint: 'تم إلغاء هذا الطلب',
    adminOrderDetailsStatusActions: 'تحديث الحالة',
    adminOrderDetailsClose: 'إغلاق',
    adminOrderDetailsPrint: 'طباعة الفاتورة',
    adminOrderDetailsPrintUnavailable: 'الطباعة غير متاحة حاليًا',
    adminOrderDetailsInvoiceTitle: 'فاتورة الطلب',
    adminOrderDetailsInvoiceThanks: 'شكرًا لاختياركم مطعمنا',
    adminOrderDetailsColLineTotal: 'إجمالي البند',
    adminMenuPageTitle: 'إدارة القائمة',
    adminMenuPageLead: 'أدر التصنيفات والوجبات وصور الأطباق لمطعمك بلمسة عصرية.',
    adminMenuAddItem: 'إضافة وجبة',
    adminMenuAddCategory: 'إضافة تصنيف',
    adminMenuAllItems: 'كل الوجبات',
    adminMenuCategoriesHeading: 'التصنيفات',
    adminMenuItemsHeading: 'الوجبات',
    adminMenuEdit: 'تعديل',
    adminMenuDelete: 'حذف',
    adminMenuActive: 'نشط',
    adminMenuInactive: 'غير نشط',
    adminMenuAvailable: 'متاح',
    adminMenuUnavailable: 'غير متاح',
    adminMenuLoading: 'جاري تحميل الوجبات…',
    adminMenuRetry: 'إعادة المحاولة',
    adminMenuEmptyItemsTitle: 'لا توجد وجبات',
    adminMenuEmptyItemsDescription: 'ابدأ بإضافة أول وجبة لهذا التصنيف.',
    adminMenuListErrorTitle: 'تعذر تحميل البيانات',
    adminMenuListError: 'حدث خطأ أثناء تحميل بيانات القائمة. حاول مرة أخرى.',
    adminMenuMissingContextTitle: 'سياق المطعم غير متوفر',
    adminMenuMissingContextDescription: 'تعذر تحديد المطعم الحالي. أعد تسجيل الدخول ثم حاول مجددًا.',
    adminMenuCreateCategoryTitle: 'إضافة تصنيف',
    adminMenuEditCategoryTitle: 'تعديل تصنيف',
    adminMenuCreateItemTitle: 'إضافة وجبة',
    adminMenuEditItemTitle: 'تعديل وجبة',
    adminMenuFormNameAr: 'الاسم بالعربية',
    adminMenuFormNameEn: 'الاسم بالإنجليزية (اختياري)',
    adminMenuFormName: 'الاسم',
    adminMenuFormDescription: 'الوصف (اختياري)',
    adminMenuCatalogPrimaryNotice:
      'أدخل المحتوى باللغة الأساسية الحالية للمطعم. سيتم إنشاء ترجمات لباقي اللغات حسب إعدادات الترجمة.',
    adminMenuCatalogPrimaryLanguage: 'اللغة الأساسية: {language}',
    adminMenuCatalogEditMissingPrimaryLocale:
      'لا توجد نسخة منشورة باللغة الأساسية الحالية. سيتم حفظ أي تعديل كلغة أساسية جديدة.',
    adminMenuFormDescriptionAr: 'الوصف بالعربية (اختياري)',
    adminMenuFormDescriptionEn: 'الوصف بالإنجليزية (اختياري)',
    adminMenuFormDisplayOrder: 'ترتيب العرض',
    adminMenuFormIsActive: 'تصنيف نشط',
    adminMenuFormCategory: 'التصنيف',
    adminMenuFormPrice: 'السعر',
    adminMenuFormDiscountPrice: 'سعر الخصم (اختياري)',
    adminMenuFormIsAvailable: 'متاح للطلب',
    adminMenuFormImage: 'صورة الوجبة (اختياري)',
    adminMenuSave: 'حفظ',
    adminMenuSaving: 'جاري الحفظ…',
    adminMenuDeleting: 'جاري الحذف…',
    adminMenuCancel: 'إلغاء',
    adminMenuCloseModal: 'إغلاق النافذة',
    adminMenuCategoryCreateSuccess: 'تم إنشاء التصنيف بنجاح.',
    adminMenuCategoryUpdateSuccess: 'تم تحديث التصنيف بنجاح.',
    adminMenuCategoryDeleteSuccess: 'تم حذف التصنيف.',
    adminMenuItemCreateSuccess: 'تم إنشاء الوجبة بنجاح.',
    adminMenuItemUpdateSuccess: 'تم تحديث الوجبة بنجاح.',
    adminMenuItemDeleteSuccess: 'تم حذف الوجبة.',
    adminMenuDeleteCategoryTitle: 'حذف التصنيف',
    adminMenuDeleteCategoryMessage: 'هل تريد حذف هذا التصنيف؟',
    adminMenuDeleteCategoryWarning:
      'يحتوي هذا التصنيف على وجبات. قد تختفي من القائمة العامة بعد الحذف.',
    adminMenuDeleteItemTitle: 'حذف الوجبة',
    adminMenuDeleteItemMessage: 'هل تريد حذف هذه الوجبة؟',
    adminMenuConfirmDelete: 'تأكيد الحذف',
    adminMenuDismissDelete: 'تراجع',
    adminMenuDiscountLabel: 'خصم:',
    adminMenuDiscountInvalid: 'سعر الخصم يجب أن يكون أكبر من أو يساوي صفرًا ولا يتجاوز السعر.',
    adminMenuImageInvalidType: 'نوع الصورة غير مدعوم. استخدم JPEG أو PNG أو WebP.',
    adminMenuImageInvalidSize: 'حجم الصورة يتجاوز الحد المسموح (5MB).',
    adminMenuImageInvalidEmpty: 'الملف المختار فارغ.',
    adminMenuImageHelp: 'JPEG أو PNG أو WebP حتى 5MB. تُرفع الصورة عند الحفظ فقط.',
    adminMenuImagePreviewAlt: 'معاينة صورة الوجبة',
    adminMenuImageFallbackAlt: 'لا توجد صورة',
    adminMenuErrorForbidden: 'ليست لديك صلاحية لتنفيذ هذا الإجراء.',
    adminMenuErrorNotFound: 'العنصر لم يعد متاحًا. تم تحديث القائمة.',
    adminMenuErrorConflict: 'تعارض في البيانات. راجع القيم وحاول مرة أخرى.',
    adminMenuErrorTooManyRequests: 'عدد المحاولات كبير جدًا. حاول لاحقًا.',
    adminMenuErrorGeneric: 'حدث خطأ غير متوقع. حاول مرة أخرى.',
    adminMenuErrorValidation: 'تحقق من الحقول المطلوبة ثم حاول مرة أخرى.',
    adminMenuToggleAvailable: 'تبديل التوفر',
    adminMenuToggleAvailableBusy: 'جاري التحديث…',
    adminMenuSelectCategory: 'اختر تصنيفًا',
    adminMenuSearchLabel: 'بحث الوجبات',
    adminMenuSearchPlaceholder: 'ابحث عن وجبة…',
    adminMenuShowingCount: 'عرض {shown} من أصل {total}',
    adminMenuEmptyFiltered: 'لا توجد وجبات مطابقة لعملية البحث أو التصنيف المحدد.',
    adminMenuAddNewMealTitle: 'إضافة وجبة جديدة',
    adminMenuAddNewMealDescription: 'أنشئ طبقًا جديدًا وأضف صورته وتفاصيله.',
    adminMenuAvailableNow: 'متاح الآن',
    adminMenuAddCategoryAria: 'إضافة تصنيف',
    adminMenuAvailabilityFilterLabel: 'تصفية الأطباق حسب التوفر',
    adminMenuFilterAllStatuses: 'كل الحالات',
    adminMenuReorderCategories: 'ترتيب التصنيفات',
    adminMenuFinishCategoryReorder: 'إنهاء ترتيب التصنيفات',
    adminMenuCategoryReorderHint: 'اسحب التصنيفات من المقبض لتغيير ترتيب ظهورها. يُحفظ الترتيب تلقائيًا.',
    adminMenuReorderItems: 'ترتيب الأطباق',
    adminMenuFinishItemReorder: 'إنهاء ترتيب الأطباق',
    adminMenuReorderNeedCategory: 'اختر تصنيفاً أولاً لإعادة ترتيب الأطباق.',
    adminMenuReorderClearFilters: 'أزل البحث والتصفية لإعادة ترتيب الأطباق.',
    adminMenuReorderNeedTwoItems: 'أضف طبقين على الأقل لإعادة الترتيب.',
    adminMenuCategoryActionsLabel: 'إجراءات التصنيف',
    adminMenuDragPreviewPosition: 'الموضع {position}',
    adminMenuItemReorderHint: 'اسحب بطاقة الطبق من المقبض إلى موضعها الجديد. يُحفظ الترتيب تلقائيًا.',
    notificationClose: 'إغلاق الإشعار',
    publicCartTitle: 'سلتك',
    publicCartEmpty: 'سلتك فارغة. أضف وجبات من القائمة.',
    publicCartEmptyTitle: 'سلتك فارغة',
    publicCartEmptyLead: 'أضف أطباقك المفضلة من القائمة لمتابعة الطلب.',
    publicCartExploreMenu: 'تصفح القائمة',
    publicCartSubtitle: '{count} عناصر مختارة · راجع طلبك وعدّل الكميات',
    publicCartDecrease: 'تقليل الكمية',
    publicCartIncrease: 'زيادة الكمية',
    publicCartRemove: 'حذف',
    publicCartClear: 'تفريغ السلة',
    publicCartClearConfirm: 'هل تريد تفريغ السلة؟',
    publicCartQuantity: 'الكمية',
    publicCartItemNotes: 'ملاحظات على الوجبة',
    publicCartContinueCheckout: 'متابعة لإتمام الطلب',
    publicCartClose: 'إغلاق',
    publicCartOpenAria: 'فتح سلة الطلب',
    publicCartCloseAria: 'إغلاق السلة',
    publicCartSubtotal: 'المجموع الفرعي',
    publicCheckoutTitle: 'إتمام الطلب',
    publicCheckoutPickup: 'استلام من الفرع',
    publicCheckoutDineIn: 'على الطاولة',
    publicCheckoutDelivery: 'توصيل للمنزل',
    publicCheckoutOrderingForTable: 'الطلب على طاولة {table}',
    publicCheckoutDineInRequiresQr: 'امسح رمز QR الموجود على الطاولة للطلب داخل المطعم',
    publicCheckoutGuestName: 'الاسم الكامل',
    publicCheckoutGuestPhone: 'رقم الهاتف',
    publicCheckoutGuestPhoneInvalid: 'أدخل رقم هاتف صحيحًا (من 7 إلى 15 رقمًا، ويمكن أن يبدأ بـ +).',
    publicCheckoutGuestNamePlaceholder: 'مثال: أحمد محمد',
    publicCheckoutGuestPhonePlaceholder: '+966 5X XXX XXXX',
    publicCheckoutDeliveryAddress: 'عنوان التوصيل',
    publicCheckoutDeliveryAddressPlaceholder: 'الحي، الشارع، رقم المبنى',
    publicCheckoutOrderNotes: 'ملاحظات إضافية (اختياري)',
    publicCheckoutOrderNotesPlaceholder: 'أي تعليمات خاصة بالطلب أو التوصيل...',
    publicCheckoutTableOrdering: 'الطلب على طاولة {table}',
    publicCheckoutEstimatedTax: 'الضريبة التقديرية',
    publicCheckoutDeliveryFee: 'رسوم التوصيل',
    publicCheckoutEstimatedTotal: 'الإجمالي التقديري',
    publicCheckoutEstimatedDisclaimer:
      'الإجمالي التقديري — يتم تأكيد المبلغ النهائي عند إرسال الطلب',
    publicCheckoutMinimumOrder: 'الحد الأدنى للطلب غير محقق.',
    publicCheckoutServiceDisabled: 'هذه الخدمة غير متاحة حاليًا.',
    publicCheckoutAllServicesDisabled: 'الطلب غير متاح حاليًا لهذا المطعم.',
    publicCheckoutPreviewMode:
      'وضع المعاينة — استخدم رابط مطعم فعلي لإرسال الطلب',
    publicCheckoutSubmit: 'إرسال الطلب',
    publicCheckoutSubmitting: 'جاري إرسال الطلب…',
    publicCheckoutSuccess: 'تم استلام طلبك بنجاح.',
    publicOrderErrorValidation: 'تحقق من البيانات المدخلة ثم حاول مرة أخرى.',
    publicOrderErrorNotFound:
      'المطعم أو إحدى الوجبات لم تعد متاحة. راجع القائمة والسلة.',
    publicOrderErrorConflict: 'تعذر إتمام الطلب. راجع الخدمة أو الحد الأدنى.',
    publicOrderErrorTooManyRequests: 'عدد الطلبات كبير. حاول لاحقًا.',
    publicOrderErrorGeneric: 'تعذر إرسال الطلب. حاول مرة أخرى.',
    publicOrderErrorReviewCart: 'راجع السلة ثم حاول مرة أخرى.',
    publicConfirmationTitle: 'تأكيد الطلب',
    publicConfirmationOrderNumber: 'رقم الطلب',
    publicConfirmationOrderType: 'نوع الطلب',
    publicConfirmationStatus: 'الحالة',
    publicConfirmationCreatedAt: 'وقت الطلب',
    publicConfirmationItems: 'تفاصيل الوجبات',
    publicConfirmationSubtotal: 'المجموع الفرعي',
    publicConfirmationDiscount: 'الخصم',
    publicConfirmationTax: 'الضريبة',
    publicConfirmationDeliveryFee: 'رسوم التوصيل',
    publicConfirmationTotal: 'الإجمالي',
    publicConfirmationPickupInstructions: 'سيتم تجهيز طلبك للاستلام من المطعم.',
    publicConfirmationDeliveryInstructions:
      'سيتم تجهيز طلبك للتوصيل إلى العنوان المحدد.',
    publicConfirmationClose: 'إغلاق',
    publicConfirmationReturnMenu: 'العودة إلى المنيو',
    publicConfirmationBackToMenu: 'العودة إلى المنيو',
    publicConfirmationPreparingMessage: 'سيتم تجهيز طلبك قريبًا.',
    publicConfirmationCloseAria: 'إغلاق تأكيد الطلب',
    publicOrderTypePickup: 'استلام',
    publicOrderTypeDelivery: 'توصيل',
    publicOrderTypeDineIn: 'على الطاولة',
    publicMenuTableBadge: 'طاولتك',
    publicMenuTableInvalid: 'رمز الطاولة غير صالح أو منتهي.',
    publicCheckoutTableRequired: 'رمز الطاولة مطلوب لإكمال الطلب.',
    publicCheckoutOrderType: 'نوع الطلب',
    publicOrderStatusNew: 'جديد',
    publicStaffLogin: 'دخول الإدارة',
    publicConfirmationSuccessTitle: 'تم استلام طلبك بنجاح',
    publicConfirmationSuccessLead: 'سيتم تجهيز طلبك قريبًا.',
    publicMenuHeroKicker: 'تجربة طعام مصممة بعناية',
    publicMenuEyebrow: 'القائمة',
    publicMenuLead: 'مجموعة من الأطباق المميزة ضمن تجربة طلب بسيطة وأنيقة.',
    publicMenuSearchPlaceholder: 'ابحث عن طبق...',
    publicMenuSearchLabel: 'البحث عن طبق',
    publicMenuAllCategories: 'كل الأصناف',
    publicMenuFilteredEmpty: 'لا توجد عناصر مطابقة للبحث أو التصنيف الحالي.',
    publicMenuResultCount: 'عرض {count} عناصر',
    publicMenuChefChoice: 'اختيار الشيف',
    publicMenuAvailable: 'متاح الآن',
    publicMenuItemUnavailable: 'غير متاح',
    menuDiscount: "الخصم",
    menuDiscountNone: "بدون خصم",
    menuDiscountPercentage: "نسبة مئوية",
    menuDiscountFixed: "مبلغ يُخصم",
    menuDiscountSale: "سعر البيع النهائي",
    menuDiscountUniform: "خصم موحّد لكل الأحجام",
    menuDiscountIndividual: "خصم لكل حجم",
    menuDiscountValue: "قيمة الخصم",
    menuDiscountPercentValue: "النسبة المئوية (%)",
    menuDiscountInvalid: "أدخل سعرًا وخصمًا صالحين بمنزلتين عشريتين على الأكثر. يجب ألا يتجاوز الخصم السعر أو ١٠٠٪.",
    menuDiscountPreview: "الأصلي {base} · الخصم {discount} · النهائي {final}",
    menuItemSavings: "وفّرت على الأصناف",
    menuPricesChanged: "تغيّرت أسعار بعض الأصناف. راجع الإجمالي المحدّث ثم اضغط لتأكيد الطلب.",
    sizePricing: 'طريقة تسعير الوجبة',
    sizeSingle: 'سعر واحد',
    sizeMultiple: 'أحجام متعددة',
    sizeAdd: 'إضافة حجم',
    sizeRemove: 'إزالة الحجم',
    sizePresetStandard: 'صغير / وسط / كبير',
    sizePresetFamily: 'عادي / دبل / عائلي',
    sizeConfirmConversion: 'أؤكد البيع بسعر واحد مع الاحتفاظ بإعدادات الأحجام.',
    sizeMinimum: 'أضف حجمين على الأقل.',
    sizeInvalid: 'أدخل أسماء فريدة وأسعارًا بمنزلتين عشريتين كحد أقصى وترتيبًا صحيحًا لكل حجم.',
    sizeAvailabilityRequired: 'أتح حجمًا واحدًا على الأقل للبيع.',
    sizeChoose: 'اختر الحجم',
    sizeFrom: 'ابتداءً من',
    sizeQuantity: 'الكمية',
    publicMenuAddToCart: 'إضافة إلى السلة',
    publicMenuAddedCheck: 'تمت الإضافة ✓',
    publicMenuCartReady: 'سلتك جاهزة',
    publicMenuViewCart: 'عرض السلة',
    publicMenuCartSubtitle: 'راجع طلبك وعدّل الكميات بسهولة.',
    publicMenuCheckoutDescription: 'أدخل تفاصيل طلبك لإكمال العملية',
    publicMenuConfirmOrder: 'تأكيد الطلب',
    publicMenuCancel: 'إلغاء',
    publicMenuFooterCopy: '© تجربة طعام مصممة بذوق راقٍ.',
    publicFooterBrowseMenu: 'تصفّح القائمة',
    publicFooterExplore: 'استكشف',
    publicFooterCategories: 'التصنيفات',
    publicFooterContact: 'تواصل معنا',
    publicFooterAddress: 'العنوان',
    publicFooterPhone: 'الهاتف',
    publicFooterWhatsApp: 'واتساب',
    publicFooterRights: 'جميع الحقوق محفوظة',
    publicMenuToastAdded: 'تمت الإضافة إلى السلة',
    languageArabic: 'العربية',
    languageEnglish: 'EN',
  },
  en: {
    loading: 'Loading menu…',
    errorTitle: 'Unable to load menu',
    errorLoadTitle: 'Unable to load data',
    errorLoadDescription: 'Something went wrong while loading. Please try again.',
    errorRetry: 'Try again',
    errorGeneric: 'Something went wrong while loading data. Please try again later.',
    notFoundTitle: 'Restaurant not found',
    notFoundMessage: 'We could not find a restaurant for this link.',
    emptyCategories: 'No categories are available right now.',
    emptyItems: 'No dishes in this category yet.',
    menuTitle: 'Menu',
    viewMenu: 'Explore menu',
    openNow: 'Open now',
    closedNow: 'Closed now',
    cart: 'Cart',
    footerInfo: 'Contact info',
    footerHours: 'Working hours',
    footerContact: 'Get in touch',
    whatsapp: 'WhatsApp',
    demoSaveNotice: 'Demo preview only — not saved to the server.',
    demoSaveTitle: 'Demo mode',
    profileTitle: 'Restaurant profile setup',
    adminConsoleTitle: 'Admin Console',
    profileNavProfileSetup: 'Profile Setup',
    profileNavMenuBuilder: 'Menu Builder',
    profileNavOrderDashboard: 'Order Dashboard',
    profileIdentitySectionDesc: "Define your brand's digital presence and appearance.",
    profileIdentityLead:
      'Define your restaurant identity and public appearance. This information is used on the public menu and shared links.',
    profileBasicInfoTitle: 'Basic restaurant information',
    profileBasicInfoDescription:
      'Identity details shown in the page header, search results, and ordering channels.',
    profileIdentityPrimaryNotice:
      'Enter restaurant identity content in the current primary language. Translations for other languages will follow your translation settings.',
    profileIdentityPrimaryLanguage: 'Primary language',
    profileIdentityFieldName: 'Restaurant name',
    profileIdentityFieldDescription: 'Restaurant description',
    profileIdentityFieldAddress: 'Address',
    profileIdentityMissingPrimaryLocale: 'No published content exists for this language yet.',
    profileSlugLabel: 'Public URL identifier (Slug)',
    profileCopyLink: 'Copy',
    profileLinkCopied: 'Restaurant link copied.',
    profileLinkCopyFailed: 'Could not copy the link. Please try again.',
    profileLogoTitle: 'Restaurant logo',
    profileLogoBadge: 'Official mark',
    profileChangeLogo: 'Change logo',
    profileRemoveLogo: 'Remove',
    profileRemoveLogoUnavailable: 'Only a newly selected logo can be removed before saving.',
    profileCoverTitle: 'Cover and header image',
    profileCoverRatio: '3:1 aspect ratio',
    profileChangeCover: 'Replace cover image',
    profileActionContext: 'Identity and brand settings',
    profileCancelChanges: 'Cancel changes',
    profileChangesCancelled: 'Unsaved changes were reverted.',
    profileRequiredField: 'This field is required.',
    profileSlugValidation: 'Use lowercase letters, numbers, and single hyphens only.',
    profileLoading: 'Loading restaurant profile…',
    profileMediaEmpty: 'No image has been added yet.',
    profileLocalizationSectionDesc: 'Manage region-specific settings and operational defaults.',
    profileContactSectionDesc: 'How customers can reach you and where to find you.',
    profileDeliverySectionDesc: 'Configure your service availability and ordering rules.',
    profileSaveIdentityChanges: 'Save identity changes',
    profileSaveLocalization: 'Save localization',
    profileSaveContactInfo: 'Save contact info',
    profileLiveSync: 'Live sync',
    profilePreviewLang: 'Preview lang',
    profilePreviewDeviceLabel: 'Device',
    profileWorkspaceSubtitle:
      'Customize your restaurant identity, settings, and customer experience.',
    profileTabIdentity: 'Restaurant identity',
    profileTabLocalization: 'Localization & settings',
    profileTabLanguages: 'Languages & Translation',
    profileLanguagesSectionDesc:
      'Choose the restaurant primary language and the languages available to guests.',
    profileLocaleDefaultLabel: 'Primary language',
    profileLocaleSupportedHeading: 'Supported languages',
    profileLocaleTranslationModeLabel: 'Translation mode',
    profileLocaleDirectionRtl: 'RTL',
    profileLocaleDirectionLtr: 'LTR',
    profileLocaleSave: 'Save language settings',
    profileLocaleSaving: 'Saving language settings…',
    profileLocaleSaved: 'Language settings saved successfully.',
    profileLocaleLoading: 'Loading language settings…',
    profileLocaleLoadError: 'Unable to load language settings. Please try again.',
    profileLocaleRetry: 'Retry',
    profileLocaleSaveError: 'Unable to save language settings. Please try again.',
    profileLocaleMissingTranslations:
      'The primary language cannot be changed because some content is missing published translations in that language.',
    profileLocaleMissingCountsRestaurant: 'Restaurant',
    profileLocaleMissingCountsCategories: 'Categories',
    profileLocaleMissingCountsMenuItems: 'Menu items',
    profileLocaleReadOnlyNotice: 'You do not have permission to manage restaurant languages.',
    profileLocaleDemoNotice: 'Sign in with a restaurant account to manage languages through the API.',
    profileLocalePrimaryBadge: 'Primary',
    profileTranslationModeManualOnly: 'ManualOnly',
    profileTranslationModeManualOnlyDesc: 'No automatic translation jobs are created.',
    profileTranslationModeAutoGenerateDrafts: 'Generate drafts for review',
    profileTranslationModeAutoGenerateDraftsDesc: 'Translation drafts are generated for review.',
    profileTranslationModeAutoPublish: 'Drafts for review (legacy setting)',
    profileTranslationModeAutoPublishDesc: 'Creates drafts for manual review.',
    profileTranslationModeValidatedAutoPublish: 'Publish after validation',
    profileTranslationModeValidatedAutoPublishDesc: 'Automatically publishes translations that pass checks and sends exceptions for review.',
    profileTranslationModeValidatedPaused: 'Automatic publication is paused on the server. Translations are saved as drafts when a provider is available.',
    translationReviewEyebrow: 'Translation',
    translationReviewTitle: 'Translation Review',
    translationReviewLead: 'Review translation drafts before publishing them to guests.',
    translationReviewRefresh: 'Refresh',
    translationReviewRefreshing: 'Refreshing…',
    translationReviewRetryLoad: 'Retry',
    translationReviewLoading: 'Loading translations…',
    translationReviewListErrorTitle: 'Unable to load translations',
    translationReviewListError: 'Something went wrong while loading translations. Try again.',
    translationReviewEmptyTitle: 'No translations',
    translationReviewEmptyDescription: 'No translations need review.',
    translationReviewDemoTitle: 'No restaurant linked',
    translationReviewDemoNotice: 'Sign in with a restaurant account to review translations from the server.',
    translationReviewFilterLocale: 'Locale',
    translationReviewFilterEntityType: 'Entity type',
    translationReviewFilterStatus: 'Status',
    translationReviewFilterAll: 'All',
    translationReviewBulkApprove: 'Approve selected',
    translationReviewColEntity: 'Entity',
    translationReviewColType: 'Type',
    translationReviewColLocale: 'Locale',
    translationReviewColStatus: 'Status',
    translationReviewColSource: 'Source',
    translationReviewColUpdated: 'Updated',
    translationReviewColActions: 'Actions',
    translationReviewReviewEdit: 'Review/Edit',
    translationReviewApprove: 'Approve',
    translationReviewRetry: 'Retry',
    translationReviewStaleBadge: 'Stale',
    translationReviewJobFailed: 'A draft could not be generated. You can retry this translation.',
    translationReviewPublishedOutdated: 'Previous publication for an older source version',
    translationReviewPublishedUnavailable: 'Saved publication for a disabled language',
    translationReviewValidationBlocked: 'The output was blocked because it failed text, language, number or measurement checks.',
    translationReviewFoodSafety: 'Review allergen and dietary information before approving.',
    translationReviewMeaningChanged: 'The translation may have changed the meaning or added details. Review it before approving.',
    translationReviewUncertain: 'Review the translation to confirm its meaning and language.',
    translationReviewSourceUnchanged: 'Part of the source text was left untranslated. Review it before approving.',
    translationReviewAssessmentUnavailable: 'The semantic assessment could not be completed. Review the translation before approving.',
    translationReviewProtectedManual: 'The manual publication is protected. Replacing it requires explicit approval.',
    translationReviewProviderCredentials: 'The translation provider could not be used. Contact your service administrator.',
    translationReviewProviderBusy: 'Translation is temporarily unavailable. Try again later.',
    translationReviewConfirmSource: 'Save manual draft against the current source version',
    translationReviewStaleWarning:
      'The source content changed after this draft was created. Review or retry before approving.',
    translationReviewModalTitle: 'Review translation',
    translationReviewCloseModal: 'Close',
    translationReviewPublishedHeading: 'Currently published',
    translationReviewDraftHeading: 'Editable draft',
    translationReviewFieldName: 'Name',
    translationReviewFieldDescription: 'Description',
    translationReviewFieldAddress: 'Address',
    translationReviewSaveDraft: 'Save draft',
    translationReviewSavingDraft: 'Saving…',
    translationReviewDraftSaved: 'Draft saved.',
    translationReviewApproved: 'Translation approved.',
    translationReviewBulkApproved: 'Selected translations approved.',
    translationReviewRetried: 'Translation retry started.',
    translationReviewActionError: 'Unable to complete this action. Try again.',
    translationReviewErrorForbidden: 'You are not allowed to perform this action.',
    translationReviewDraftNameRequired: 'Name is required.',
    translationReviewDraftNameTooLong: 'Name exceeds the allowed length.',
    translationReviewDraftDescriptionTooLong: 'Description exceeds the allowed length.',
    translationReviewDraftAddressTooLong: 'Address exceeds the allowed length.',
    translationReviewEntityRestaurant: 'Restaurant',
    translationReviewEntityCategory: 'Category',
    translationReviewEntityMenuItem: 'Menu item',
    translationReviewStatusNeedsReview: 'Needs review',
    translationReviewStatusFailed: 'Failed',
    translationReviewStatusPending: 'Pending',
    translationReviewStatusApproved: 'Approved',
    translationReviewStatusPublished: 'Published',
    translationReviewStartDraft: 'Save draft from publication',
    translationReviewSourceOriginal: 'Original',
    translationReviewSourceMachine: 'Machine',
    translationReviewSourceManual: 'Manual',
    translationReviewSourceTranslationMemory: 'Translation memory',
    translationReviewDirectionRtl: 'RTL',
    translationReviewDirectionLtr: 'LTR',
    profileTabContact: 'Contact details',
    profileTabDelivery: 'Delivery & ordering',
    profilePublishLive: 'Publish live',
    profilePublishUnavailable:
      'Live publishing will be available after publishing-service integration. Saved changes currently appear through the public restaurant link.',
    profilePreviewSynced: 'Preview synced',
    profileUnsavedChanges: 'Unsaved changes',
    profilePreviewStudio: 'Preview studio',
    saveProfile: 'Save settings',
    profileDeliverySettingsTitle: 'Delivery and ordering settings',
    profileEnablePickup: 'Enable pickup',
    profileEnableDelivery: 'Enable delivery',
    profileDeliveryFee: 'Delivery fee',
    profileMinimumOrder: 'Minimum order amount',
    profileTaxRate: 'Tax rate',
    profileCurrencyCode: 'Currency code',
    profileOrderingMethodRequired: 'At least one ordering method must be enabled.',
    profileSettingsLoadError: 'Could not load restaurant settings.',
    profileSettingsRetry: 'Retry',
    profileSettingsSaved: 'Delivery and ordering settings saved successfully.',
    profileSaveRestaurant: 'Save restaurant profile',
    profileSavingRestaurant: 'Saving restaurant profile…',
    profileUploadingLogo: 'Uploading logo…',
    profileUploadingCoverImage: 'Uploading cover image…',
    profileLogoUploadFailed: 'The logo could not be uploaded. Please try again.',
    profileCoverUploadFailed: 'The cover image could not be uploaded. Please try again.',
    profileUnsupportedImageType: 'Unsupported image type. Use JPEG, PNG, or WebP.',
    profileImageTooLarge: 'The image is too large. Maximum size is 5 MB.',
    profileInvalidAccentColor: 'Invalid accent color. Use a value like #9C3D2E.',
    profileUnsavedBrandingPreview:
      'Branding preview is unsaved — click Save restaurant profile to keep your changes.',
    profileReloadFailed: 'Saved, but the profile could not be reloaded. Try refreshing the page.',
    profileTimeZoneSaveFailed: 'The restaurant profile was saved, but the time zone could not be saved. Make sure it is a valid identifier such as Asia/Amman.',
    profileSaveOrderingSettings: 'Save delivery and ordering settings',
    profileRestaurantSaved: 'Restaurant profile saved successfully.',
    profilePartiallySaved: 'Profile content and contact details were saved. The media or time zone update could not be completed.',
    profileValidationNonNegative: 'Value must be zero or greater.',
    profileValidationTaxRate: 'Tax rate must be between 0 and 100.',
    profileValidationCurrency: 'Enter a 3-letter currency code (e.g. SAR).',
    profileCurrencyCodeHelp:
      'Enter a 3-letter ISO currency code such as USD or SYP. Prices use the appropriate symbol automatically when available.',
    profileValidationCurrencySymbol:
      'Use a 3-letter ISO currency code (e.g. USD), not a symbol such as $.',
    previewTitle: 'Live preview',
    fullPreview: 'Open full preview',
    profilePreviewLoadingMenu: 'Loading menu preview…',
    profilePreviewEmptyMenu:
      'Your menu does not have any items yet. Add a category and a menu item from Menu Management to preview them here.',
    profilePreviewErrorMenu: 'Failed to load the menu preview. Please try again.',
    profilePreviewRetry: 'Retry',
    profilePreviewRefresh: 'Refresh preview',
    profilePreviewRealMenu: 'Real menu preview',
    profilePreviewDemoMode: 'Demo preview mode — sample menu data only',
    publicMenuNotFound: 'The restaurant could not be found or its menu is unavailable.',
    publicMenuUnavailable: 'The menu could not be loaded right now. Please try again.',
    publicMenuEmpty: 'No menu items are currently available.',
    closePreview: 'Close',
    closePreviewAria: 'Close preview',
    loginBrand: 'Restaurant Admin',
    loginTitle: 'Welcome Back',
    loginDescription: 'Sign in to manage your restaurant profile, menu, and settings.',
    loginEmailLabel: 'Email',
    loginPasswordLabel: 'Password',
    loginSubmit: 'Sign in',
    loginSubmitting: 'Signing in…',
    loginShowPassword: 'Show password',
    loginHidePassword: 'Hide password',
    loginInvalidCredentials: 'Invalid email or password.',
    loginTooManyAttempts: 'Too many login attempts. Please try again later.',
    loginNetworkError: 'Unable to sign in right now. Please try again.',
    loginEmailRequired: 'Email is required.',
    loginEmailInvalid: 'Enter a valid email address.',
    loginPasswordRequired: 'Password is required.',
    loginUnsupportedRole:
      'This account cannot be used here. Contact your restaurant administrator if you believe this is a mistake.',
    adminSidebarLabel: 'Restaurant admin menu',
    adminNavLabel: 'Main navigation',
    adminNavDashboard: 'Dashboard',
    adminNavRestaurantProfile: 'Restaurant profile',
    adminNavOrders: 'Orders management',
    adminNavMenu: 'Menu management',
    adminNavStaff: 'Staff management',
    adminNavTables: 'Tables management',
    adminNavTranslationReview: 'Translation management',
    adminPageStaff: 'Staff management',
    adminPageOrders: 'Orders management',
    adminPageMenu: 'Menu management',
    adminLogout: 'Log out',
    adminOpenSidebar: 'Open sidebar menu',
    adminCloseSidebar: 'Close sidebar menu',
    adminPageDashboard: 'Dashboard',
    adminPageRestaurantProfile: 'Restaurant profile',
    adminRoleOwner: 'Restaurant owner',
    adminRoleManager: 'Restaurant manager',
    adminRestaurantLogoAlt: 'Restaurant logo',
    adminLanguageGroup: 'Language selection',
    adminSwitchToEnglish: 'Switch interface language to English',
    adminSwitchToArabic: 'Switch interface language to Arabic',
    adminDashboardEyebrow: 'Dashboard',
    adminDashboardWelcome: 'Welcome to your restaurant dashboard',
    adminDashboardLead:
      'Your admin shell is ready. Start with the restaurant profile; more sections will arrive in later steps.',
    adminDashboardRoleLabel: 'Your role:',
    adminDashboardDemoNotice: 'Demo data for dashboard preview',
    adminDashboardStatMenuItems: 'Menu items',
    adminDashboardStatOrders: 'Orders',
    adminDashboardStatStaff: 'Staff',
    adminDashboardReadyTitle: 'Dashboard shell is ready',
    adminDashboardReadyDescription:
      'You can move between the available sections now. Begin with the restaurant profile to set branding and preview.',
    adminDashboardGoToProfile: 'Go to restaurant profile',
    adminDashboardGoToOrders: 'Go to orders management',
    adminDashboardGoToMenu: 'Go to menu management',
    adminDashboardComingSoonLabel: 'Coming soon',
    adminDashboardMenuTitle: 'Menu management',
    adminDashboardMenuDescription: 'Manage categories, menu items, and dish photos from one page.',
    adminDashboardOrdersTitle: 'Orders',
    adminDashboardOrdersDescription: 'Track orders and update their status from the orders management page.',
    adminDashboardStaffTitle: 'Staff',
    adminDashboardStaffDescription: 'Staff management will appear here in a later step.',
    adminDashboardRefresh: 'Refresh',
    adminDashboardStatsAria: 'Dashboard statistics',
    adminDashboardStatTodayOrders: "Today's orders",
    adminDashboardStatActiveOrders: 'In progress',
    adminDashboardStatTodaySales: "Today's sales",
    adminDashboardStatAverageOrder: 'Average order',
    adminDashboardRecentOrders: 'Recent orders',
    adminDashboardViewAllOrders: 'View all orders',
    adminDashboardOrdersLoading: 'Loading orders…',
    adminDashboardOrdersEmptyTitle: 'No recent orders',
    adminDashboardOrdersEmptyHint: 'New orders will appear here as they arrive.',
    adminDashboardColOrderNumber: 'Order no.',
    adminDashboardColType: 'Type',
    adminDashboardColTime: 'Time',
    adminDashboardColCustomer: 'Customer',
    adminDashboardColTotal: 'Total',
    adminDashboardColStatus: 'Status',
    adminDashboardColAction: 'Action',
    adminDashboardOrderDetails: 'Details',
    adminDashboardQuickActions: 'Quick actions',
    adminDashboardQuickAddItem: 'Add a new dish / item',
    adminDashboardQuickOrders: 'Manage orders',
    adminDashboardQuickTables: 'Manage tables',
    adminDashboardQuickStaff: 'Manage staff',
    adminDashboardActivityTitle: 'Order activity',
    adminDashboardActivityRange: 'Last 7 days',
    adminDashboardActivityPlaceholder: 'Order activity will be shown here',
    adminDashboardLoadError: 'Could not load the dashboard statistics. The figures are unavailable right now, please try again.',
    adminDashboardOrdersLoadError: 'Could not load recent orders.',
    adminDashboardRetry: 'Try again',
    adminDashboardActivityLoadError: 'Could not load order activity.',
    adminDashboardActivityEmpty: 'No orders in the last 7 days.',
    adminDashboardActivityOrders: 'orders',
    adminDashboardActivityToday: 'Today',
    adminMenuDuplicateCategoryWarning: 'Another category already uses this name. You can continue, but it may be confusing.',
    adminMenuImageWillBeRemoved: 'The image will be removed when you save.',
    adminMenuCategoryMoved: 'Category order updated.',
    tablesStatusArchived: 'Archived',
    tablesConfirmArchiveTitle: 'Archive table',
    tablesConfirmArchiveMessage: 'The table will be hidden and stop accepting QR orders. Past orders and their history are kept, and you can restore it later.',
    tablesConfirmRestoreTitle: 'Restore table',
    tablesConfirmRestoreMessage: 'The table returns to the list as inactive until you activate it yourself.',
    tablesArchiveSuccess: 'Table archived.',
    tablesRestoreSuccess: 'Table restored.',
    actionSave: 'Save',
    actionEdit: 'Edit',
    actionDelete: 'Delete',
    actionAdd: 'Add',
    actionRefresh: 'Refresh',
    actionView: 'View',
    actionClose: 'Close',
    actionCancel: 'Cancel',
    actionConfirm: 'Confirm',
    actionSearch: 'Search',
    actionMoveUp: 'Move up',
    actionMoveDown: 'Move down',
    actionArchive: 'Archive',
    actionRestore: 'Restore',
    actionActivate: 'Activate',
    actionDeactivate: 'Deactivate',
    actionCopy: 'Copy',
    actionPrint: 'Print',
    actionDownload: 'Download',
    actionRemoveImage: 'Remove image',
    actionRetry: 'Try again',
    actionChangeRole: 'Change role',
    staffEditTitle: 'Edit employee',
    staffUpdateSuccess: 'Employee details updated.',
    staffDeactivateTitle: 'Deactivate employee account',
    staffActivateTitle: 'Activate employee account',
    staffDeactivateConfirm: 'This employee will be blocked from signing in until you reactivate the account. Their record and history are kept.',
    staffActivateConfirm: 'This employee will be able to sign in again.',
    staffStatusUpdateSuccess: 'Account status updated.',
    staffErrorForbiddenAction: 'This action is not allowed for this account.',
    adminOrdersTableLabel: 'Table',
    kitchenFieldTable: 'Table',
    staffPageTitle: 'Employees Management',
    staffPageLead: 'View restaurant employees, create new accounts, and update their roles with ease.',
    staffAddMember: 'Add Employee',
    staffAddFirstMember: 'Add first employee',
    staffListErrorTitle: 'Unable to load staff',
    staffListError: 'Something went wrong while loading staff. Please try again.',
    staffRetry: 'Retry',
    staffEmptyTitle: 'No employees have been added yet.',
    staffEmptyDescription:
      'Start by adding a restaurant manager or kitchen manager to help run operations.',
    staffEmptyFiltered: 'No employees match the current search or selected filters.',
    staffSearchPlaceholder: 'Search by name, email, or phone...',
    staffFilterAllRoles: 'All Roles',
    staffFilterAllStatuses: 'All Statuses',
    staffStatTotal: 'Total Employees',
    staffStatActive: 'Active Accounts',
    staffStatRoles: 'Current Roles',
    staffShowingCount: 'Showing {shown} of {total} employees',
    staffAccountLabel: 'Admin account',
    staffColName: 'Name',
    staffColEmail: 'Email',
    staffColPhone: 'Phone',
    staffColRole: 'Role',
    staffColStatus: 'Status',
    staffColActions: 'Actions',
    staffChangeRole: 'Change role',
    staffStatusActive: 'Active',
    staffStatusInactive: 'Inactive',
    staffRoleManager: 'Restaurant manager',
    staffRoleKitchen: 'Kitchen manager',
    staffCreateTitle: 'Add New Employee',
    staffCreateSubmit: 'Save Employee',
    staffCreateSuccess: 'Staff member created successfully.',
    staffChangeRoleTitle: 'Change staff role',
    staffChangeRoleSubmit: 'Save Change',
    staffRoleUpdateSuccess: 'Role updated successfully.',
    staffCurrentRole: 'Current role',
    staffNewRole: 'New role',
    staffFormEmail: 'Email',
    staffFormPassword: 'Password',
    staffFormFullName: 'Full name',
    staffFormPhone: 'Phone number (optional)',
    staffFormRole: 'Role',
    staffCancel: 'Cancel',
    staffSaving: 'Saving…',
    staffCloseModal: 'Close dialog',
    staffErrorValidation: 'Check the form fields and try again.',
    staffErrorDuplicateEmail: 'This email is already in use.',
    staffErrorTooManyRequests: 'Too many requests. Please try again later.',
    staffErrorGeneric: 'Unable to complete the request. Please try again.',
    staffMissingContextTitle: 'Restaurant context unavailable',
    staffMissingContextDescription:
      'Staff management requires a restaurant id in the current session.',
    tablesPageTitle: 'Tables management',
    tablesPageLead: 'Create restaurant tables, generate QR codes, and print order cards from one place.',
    tablesAddTable: 'Add table',
    tablesAddFirstTable: 'Add first table',
    tablesPrintAll: 'Print all (A4)',
    tablesListErrorTitle: 'Unable to load tables',
    tablesListError: 'Something went wrong while loading tables. Please try again.',
    tablesRetry: 'Retry',
    tablesEmptyTitle: 'No tables have been added yet.',
    tablesEmptyDescription: 'Start by adding restaurant tables to enable QR ordering.',
    tablesEmptyFiltered: 'No tables match the current search or selected filters.',
    tablesSearchPlaceholder: 'Search by table name or zone...',
    tablesFilterAllZones: 'All zones',
    tablesFilterAllStatuses: 'All statuses',
    tablesStatTotal: 'Total tables',
    tablesStatActive: 'Active tables',
    tablesStatZones: 'Zones',
    tablesShowingCount: 'Showing {shown} of {total} tables',
    tablesColZone: 'Zone',
    tablesColStatus: 'Status',
    tablesStatusActive: 'Active',
    tablesStatusInactive: 'Inactive',
    tablesNoZone: 'No zone',
    tablesQrUnavailable: 'Unable to generate QR code',
    tablesActionEdit: 'Edit',
    tablesActionPrint: 'Print card',
    tablesActionDownloadQr: 'Download QR',
    tablesActionActivate: 'Activate',
    tablesActionDeactivate: 'Deactivate',
    tablesActionRegenerateToken: 'Regenerate token',
    tablesCreateTitle: 'Add new table',
    tablesCreateSubmit: 'Save table',
    tablesCreateSuccess: 'Table created successfully.',
    tablesEditTitle: 'Edit table',
    tablesEditSubmit: 'Save changes',
    tablesUpdateSuccess: 'Table updated successfully.',
    tablesFormName: 'Table name',
    tablesFormZone: 'Zone (optional)',
    tablesFormActiveOnCreate: 'Activate table on create',
    tablesCancel: 'Cancel',
    tablesSaving: 'Saving…',
    tablesCloseModal: 'Close',
    tablesErrorValidation: 'Check the form fields and try again.',
    tablesErrorConflict: 'Table data conflict. Please try again.',
    tablesErrorTooManyRequests: 'Too many requests. Please try again later.',
    tablesErrorGeneric: 'Unable to complete the request. Please try again.',
    tablesMissingContextTitle: 'Restaurant context unavailable',
    tablesMissingContextDescription: 'Sign in with a restaurant owner account to manage tables.',
    tablesConfirmDeactivateTitle: 'Deactivate table',
    tablesConfirmDeactivateMessage: 'The QR code will stop accepting new orders until you activate the table again.',
    tablesConfirmDeactivateSubmit: 'Deactivate table',
    tablesConfirmActivateTitle: 'Activate table',
    tablesConfirmActivateMessage: 'Customers will be able to order using this table QR code.',
    tablesConfirmActivateSubmit: 'Activate table',
    tablesConfirmRegenerateTitle: 'Regenerate QR token',
    tablesConfirmRegenerateMessage: 'The current token will stop working. You will need to print a new QR card.',
    tablesConfirmRegenerateSubmit: 'Regenerate token',
    tablesDeactivateSuccess: 'Table deactivated.',
    tablesActivateSuccess: 'Table activated.',
    tablesRegenerateSuccess: 'QR token regenerated.',
    tablesPrintScanToOrder: 'Scan to order from your table',
    tablesCardSubtitle: 'Scan the code to view the menu and start your order',
    tablesCardOrderFromPhone: 'Order directly from your phone',
    tablesCardScanEnglish: 'Scan to view the menu',
    tablesOrderTemporarilyDisabled: 'Ordering is temporarily disabled',
    tablesReactivateNow: 'Reactivate now',
    kitchenEyebrow: 'Kitchen',
    kitchenTitle: 'Kitchen Dashboard',
    kitchenLead: 'Track active orders and update preparation status.',
    kitchenRoleLabel: 'Current role',
    kitchenRoleKitchenManager: 'Kitchen manager',
    kitchenLogout: 'Log out',
    kitchenRefresh: 'Refresh',
    kitchenRefreshing: 'Refreshing…',
    kitchenRetry: 'Retry',
    kitchenBoardErrorTitle: 'Unable to load orders',
    kitchenBoardError: 'Something went wrong while loading the kitchen board. Please try again.',
    kitchenColumnNew: 'New orders',
    kitchenColumnPreparing: 'Preparing',
    kitchenColumnReady: 'Ready',
    kitchenColumnEmpty: 'No orders in this column.',
    kitchenMobileTabsLabel: 'Order columns',
    kitchenOrderTypePickup: 'Pickup',
    kitchenOrderTypeDelivery: 'Delivery',
    kitchenStatusNew: 'New',
    kitchenStatusPreparing: 'Preparing',
    kitchenStatusReady: 'Ready',
    kitchenItemsCount: 'Items',
    kitchenDeliveryIndicator: 'Delivery',
    kitchenViewDetails: 'View details',
    kitchenStartPreparing: 'Start preparing',
    kitchenMarkReady: 'Mark as ready',
    kitchenReadyWaiting: 'Waiting for pickup or handoff',
    kitchenUpdating: 'Updating…',
    kitchenLoadMore: 'Load more',
    kitchenLoadingMore: 'Loading…',
    kitchenLoadMoreError: 'Unable to load more orders.',
    kitchenDetailsTitle: 'Order details',
    kitchenCloseDetails: 'Close details',
    kitchenDetailsLoading: 'Loading details…',
    kitchenDetailsError: 'Unable to load order details.',
    kitchenFieldOrderNumber: 'Order number',
    kitchenFieldStatus: 'Status',
    kitchenFieldOrderType: 'Order type',
    kitchenFieldCreatedAt: 'Created at',
    kitchenFieldGuestName: 'Guest name',
    kitchenFieldGuestPhone: 'Guest phone',
    kitchenFieldDeliveryAddress: 'Delivery address',
    kitchenFieldOrderNotes: 'Order notes',
    kitchenFieldTotal: 'Total',
    kitchenFieldDeliveryFee: 'Delivery fee',
    kitchenItemsHeading: 'Items',
    kitchenStatusUpdateSuccess: 'Order status updated.',
    kitchenErrorConflict: 'The order status changed or this transition is no longer valid. Board refreshed.',
    kitchenErrorForbidden: 'You are not allowed to perform this action.',
    kitchenErrorNotFound: 'This order is no longer available. Board refreshed.',
    kitchenErrorTooManyRequests: 'Too many requests. Please try again later.',
    kitchenErrorGeneric: 'Unable to complete the request. Please try again.',
    kitchenMissingContextTitle: 'Restaurant context unavailable',
    kitchenMissingContextDescription:
      'The kitchen dashboard requires a restaurant id in the current session.',
    adminOrdersEyebrow: 'Operational Workflow',
    adminOrdersTitle: 'Orders Management',
    adminOrdersLead: 'Manage order flow and statuses to deliver the best experience for your guests.',
    adminOrdersRefresh: 'Refresh Data',
    adminOrdersRefreshing: 'Refreshing…',
    adminOrdersRetry: 'Retry',
    adminOrdersLoading: 'Loading orders…',
    adminOrdersListErrorTitle: 'Unable to load orders',
    adminOrdersListError: 'Something went wrong while loading orders. Please try again.',
    adminOrdersLoadMoreError: 'Unable to load more orders.',
    adminOrdersEmptyTitle: 'No orders found',
    adminOrdersEmptyDescription: 'No orders have been received yet.',
    adminOrdersFiltersLabel: 'Filter by status',
    adminOrdersFilterAll: 'All',
    adminOrdersStatusNew: 'New',
    adminOrdersStatusPreparing: 'Preparing',
    adminOrdersStatusReady: 'Ready',
    adminOrdersStatusCompleted: 'Completed',
    adminOrdersStatusCancelled: 'Cancelled',
    adminOrdersTypePickup: 'Pickup',
    adminOrdersTypeDelivery: 'Delivery',
    adminOrdersColNumber: 'Order number',
    adminOrdersColCreatedAt: 'Created at',
    adminOrdersColType: 'Order type',
    adminOrdersColGuest: 'Guest name',
    adminOrdersColPhone: 'Guest phone',
    adminOrdersColStatus: 'Status',
    adminOrdersColTotal: 'Total',
    adminOrdersColActions: 'Actions',
    adminOrdersViewDetails: 'Details',
    adminOrdersViewLabel: 'Order view',
    adminOrdersViewTable: 'Table',
    adminOrdersViewCards: 'Cards',
    adminOrdersActionStartPreparing: 'Start preparing',
    adminOrdersActionMarkReady: 'Mark as ready',
    adminOrdersActionComplete: 'Mark as completed',
    adminOrdersActionCancel: 'Cancel',
    adminOrdersCancelConfirmTitle: 'Confirm cancellation',
    adminOrdersCancelConfirmMessage: 'Do you want to cancel this order?',
    adminOrdersCancelConfirmDismiss: 'Keep order',
    adminOrdersCancelConfirmSubmit: 'Cancel order',
    adminOrdersDetailsTitle: 'Order details',
    adminOrdersCloseDetails: 'Close details',
    adminOrdersDetailsLoading: 'Loading details…',
    adminOrdersDetailsError: 'Unable to load order details.',
    adminOrdersItemsHeading: 'Items',
    adminOrdersFieldUpdatedAt: 'Updated at',
    adminOrdersFieldDeliveryAddress: 'Delivery address',
    adminOrdersFieldNotes: 'Order notes',
    adminOrdersFieldSubtotal: 'Subtotal',
    adminOrdersFieldDiscount: 'Discount',
    adminOrdersFieldTax: 'Tax',
    adminOrdersFieldDeliveryFee: 'Delivery fee',
    adminOrdersFieldTotal: 'Total',
    adminOrdersStatusUpdateSuccess: 'Order status updated.',
    adminOrdersErrorConflict:
      'The order status changed or this transition is no longer valid. List refreshed.',
    adminOrdersErrorForbidden: 'You are not allowed to perform this action.',
    adminOrdersErrorNotFound: 'This order is no longer available. List refreshed.',
    adminOrdersErrorTooManyRequests: 'Too many requests. Please try again later.',
    adminOrdersErrorGeneric: 'Unable to complete the request. Please try again.',
    adminOrdersMissingContextTitle: 'Restaurant context unavailable',
    adminOrdersMissingContextDescription:
      'Orders management requires a restaurant id in the current session.',
    adminOrdersLoadMore: 'Load more',
    adminOrdersSearchLabel: 'Search orders',
    adminOrdersSearchPlaceholder: 'Order number or guest name...',
    adminOrdersAdditionalFiltersLabel: 'Additional filters',
    adminOrdersFilterTypeLabel: 'Order type',
    adminOrdersFilterGuestLabel: 'Guest',
    adminOrdersFilterAllTypes: 'All order types',
    adminOrdersFilterAllGuests: 'All guests',
    adminOrdersClearFilters: 'Clear filters',
    adminOrdersShowing: 'Showing',
    adminOrdersOf: 'of',
    adminOrdersOrdersWord: 'orders',
    adminOrdersFilteredEmptyTitle: 'No matching orders',
    adminOrdersFilteredEmptyDescription: 'Try adjusting the filters or search terms.',
    adminOrdersGuestFallback: 'Guest',
    adminOrderDetailsLead: 'Review and manage customer orders',
    adminOrderDetailsItemsHeading: 'Order Items',
    adminOrderDetailsColProduct: 'Product',
    adminOrderDetailsColQuantity: 'Quantity',
    adminOrderDetailsColPrice: 'Price',
    adminOrderDetailsTimelineTitle: 'Order Status',
    adminOrderDetailsTimelineCreated: 'Order created',
    adminOrderDetailsTimelinePreparing: 'Preparing',
    adminOrderDetailsTimelineReady: 'Ready',
    adminOrderDetailsTimelineCompleted: 'Completed',
    adminOrderDetailsTimelineCancelled: 'Cancelled',
    adminOrderDetailsTimelinePreparingHint: 'The restaurant started preparing the order',
    adminOrderDetailsTimelineReadyHint: 'The order is ready for pickup or delivery',
    adminOrderDetailsTimelineCompletedHint: 'The order was completed successfully',
    adminOrderDetailsTimelineCancelledHint: 'This order was cancelled',
    adminOrderDetailsStatusActions: 'Update status',
    adminOrderDetailsClose: 'Close',
    adminOrderDetailsPrint: 'Print Invoice',
    adminOrderDetailsPrintUnavailable: 'Printing is not available yet',
    adminOrderDetailsInvoiceTitle: 'Order invoice',
    adminOrderDetailsInvoiceThanks: 'Thank you for choosing our restaurant',
    adminOrderDetailsColLineTotal: 'Line total',
    adminMenuPageTitle: 'Menu management',
    adminMenuPageLead:
      'Manage categories, meals, and dish images for your restaurant with a modern experience.',
    adminMenuAddItem: 'Add menu item',
    adminMenuAddCategory: 'Add category',
    adminMenuAllItems: 'All items',
    adminMenuCategoriesHeading: 'Categories',
    adminMenuItemsHeading: 'Menu items',
    adminMenuEdit: 'Edit',
    adminMenuDelete: 'Delete',
    adminMenuActive: 'Active',
    adminMenuInactive: 'Inactive',
    adminMenuAvailable: 'Available',
    adminMenuUnavailable: 'Unavailable',
    adminMenuLoading: 'Loading menu items…',
    adminMenuRetry: 'Retry',
    adminMenuEmptyItemsTitle: 'No menu items yet',
    adminMenuEmptyItemsDescription: 'Start by adding the first item for this category.',
    adminMenuListErrorTitle: 'Unable to load menu data',
    adminMenuListError: 'Something went wrong while loading menu data. Please try again.',
    adminMenuMissingContextTitle: 'Restaurant context unavailable',
    adminMenuMissingContextDescription:
      'The current restaurant could not be resolved. Sign in again and retry.',
    adminMenuCreateCategoryTitle: 'Add category',
    adminMenuEditCategoryTitle: 'Edit category',
    adminMenuCreateItemTitle: 'Add menu item',
    adminMenuEditItemTitle: 'Edit menu item',
    adminMenuFormNameAr: 'Arabic name',
    adminMenuFormNameEn: 'English name (optional)',
    adminMenuFormName: 'Name',
    adminMenuFormDescription: 'Description (optional)',
    adminMenuCatalogPrimaryNotice:
      'Enter content in the restaurant primary language. Translations for other languages will be generated according to the translation settings.',
    adminMenuCatalogPrimaryLanguage: 'Primary language: {language}',
    adminMenuCatalogEditMissingPrimaryLocale:
      'No published content exists in the current primary language. Saving will create/update primary-language content.',
    adminMenuFormDescriptionAr: 'Arabic description (optional)',
    adminMenuFormDescriptionEn: 'English description (optional)',
    adminMenuFormDisplayOrder: 'Display order',
    adminMenuFormIsActive: 'Active category',
    adminMenuFormCategory: 'Category',
    adminMenuFormPrice: 'Price',
    adminMenuFormDiscountPrice: 'Discount price (optional)',
    adminMenuFormIsAvailable: 'Available for ordering',
    adminMenuFormImage: 'Item image (optional)',
    adminMenuSave: 'Save',
    adminMenuSaving: 'Saving…',
    adminMenuDeleting: 'Deleting…',
    adminMenuCancel: 'Cancel',
    adminMenuCloseModal: 'Close dialog',
    adminMenuCategoryCreateSuccess: 'Category created successfully.',
    adminMenuCategoryUpdateSuccess: 'Category updated successfully.',
    adminMenuCategoryDeleteSuccess: 'Category deleted.',
    adminMenuItemCreateSuccess: 'Menu item created successfully.',
    adminMenuItemUpdateSuccess: 'Menu item updated successfully.',
    adminMenuItemDeleteSuccess: 'Menu item deleted.',
    adminMenuDeleteCategoryTitle: 'Delete category',
    adminMenuDeleteCategoryMessage: 'Do you want to delete this category?',
    adminMenuDeleteCategoryWarning:
      'This category contains menu items. They may disappear from the public menu after deletion.',
    adminMenuDeleteItemTitle: 'Delete menu item',
    adminMenuDeleteItemMessage: 'Do you want to delete this menu item?',
    adminMenuConfirmDelete: 'Confirm delete',
    adminMenuDismissDelete: 'Keep item',
    adminMenuDiscountLabel: 'Discount:',
    adminMenuDiscountInvalid: 'Discount must be zero or greater and must not exceed price.',
    adminMenuImageInvalidType: 'Unsupported image type. Use JPEG, PNG, or WebP.',
    adminMenuImageInvalidSize: 'Image exceeds the 5MB limit.',
    adminMenuImageInvalidEmpty: 'The selected file is empty.',
    adminMenuImageHelp: 'JPEG, PNG, or WebP up to 5MB. Upload happens on save only.',
    adminMenuImagePreviewAlt: 'Menu item image preview',
    adminMenuImageFallbackAlt: 'No image',
    adminMenuErrorForbidden: 'You do not have permission to perform this action.',
    adminMenuErrorNotFound: 'The item is no longer available. The list was refreshed.',
    adminMenuErrorConflict: 'A data conflict occurred. Review the values and try again.',
    adminMenuErrorTooManyRequests: 'Too many attempts. Please try again later.',
    adminMenuErrorGeneric: 'Something went wrong. Please try again.',
    adminMenuErrorValidation: 'Check the required fields and try again.',
    adminMenuToggleAvailable: 'Toggle availability',
    adminMenuToggleAvailableBusy: 'Updating…',
    adminMenuSelectCategory: 'Select a category',
    adminMenuSearchLabel: 'Search meals',
    adminMenuSearchPlaceholder: 'Search for a meal…',
    adminMenuShowingCount: 'Showing {shown} of {total}',
    adminMenuEmptyFiltered: 'No meals match the current search or selected category.',
    adminMenuAddNewMealTitle: 'Add new meal',
    adminMenuAddNewMealDescription: 'Create a new dish and add its image and details.',
    adminMenuAvailableNow: 'Available now',
    adminMenuAddCategoryAria: 'Add category',
    adminMenuAvailabilityFilterLabel: 'Filter dishes by availability',
    adminMenuFilterAllStatuses: 'All statuses',
    adminMenuReorderCategories: 'Reorder categories',
    adminMenuFinishCategoryReorder: 'Finish category reorder',
    adminMenuCategoryReorderHint: 'Drag categories by the handle to change their display order. The order saves automatically.',
    adminMenuReorderItems: 'Reorder dishes',
    adminMenuFinishItemReorder: 'Finish dish reorder',
    adminMenuReorderNeedCategory: 'Select a category first to reorder meals.',
    adminMenuReorderClearFilters: 'Clear the search and filters to reorder meals.',
    adminMenuReorderNeedTwoItems: 'Add at least two meals to reorder them.',
    adminMenuCategoryActionsLabel: 'Category actions',
    adminMenuDragPreviewPosition: 'Position {position}',
    adminMenuItemReorderHint: 'Drag a dish card by its handle to a new position. The order saves automatically.',
    notificationClose: 'Close notification',
    publicCartTitle: 'Your cart',
    publicCartEmpty: 'Your cart is empty. Add dishes from the menu.',
    publicCartEmptyTitle: 'Your cart is empty',
    publicCartEmptyLead: 'Add your favorite dishes from the menu to continue your order.',
    publicCartExploreMenu: 'Explore menu',
    publicCartSubtitle: '{count} items selected · Review and adjust your order',
    publicCartDecrease: 'Decrease quantity',
    publicCartIncrease: 'Increase quantity',
    publicCartRemove: 'Remove',
    publicCartClear: 'Clear cart',
    publicCartClearConfirm: 'Clear all items from your cart?',
    publicCartQuantity: 'Quantity',
    publicCartItemNotes: 'Item notes',
    publicCartContinueCheckout: 'Continue to checkout',
    publicCartClose: 'Close',
    publicCartOpenAria: 'Open cart',
    publicCartCloseAria: 'Close cart',
    publicCartSubtotal: 'Subtotal',
    publicCheckoutTitle: 'Complete your order',
    publicCheckoutPickup: 'Pickup',
    publicCheckoutDineIn: 'Dine in',
    publicCheckoutDelivery: 'Delivery',
    publicCheckoutOrderingForTable: 'Ordering for {table}',
    publicCheckoutDineInRequiresQr: 'Scan the QR code on your table to place a dine-in order',
    publicCheckoutGuestName: 'Full name',
    publicCheckoutGuestPhone: 'Phone number',
    publicCheckoutGuestPhoneInvalid: 'Enter a valid phone number (7 to 15 digits, may start with +).',
    publicCheckoutGuestNamePlaceholder: 'e.g. Ahmed Mohamed',
    publicCheckoutGuestPhonePlaceholder: '+966 5X XXX XXXX',
    publicCheckoutDeliveryAddress: 'Delivery address',
    publicCheckoutDeliveryAddressPlaceholder: 'District, street, building number',
    publicCheckoutOrderNotes: 'Additional notes (optional)',
    publicCheckoutOrderNotesPlaceholder: 'Any special instructions for your order or delivery...',
    publicCheckoutTableOrdering: 'Ordering for {table}',
    publicCheckoutEstimatedTax: 'Estimated tax',
    publicCheckoutDeliveryFee: 'Delivery fee',
    publicCheckoutEstimatedTotal: 'Estimated total',
    publicCheckoutEstimatedDisclaimer:
      'Estimated total — the final amount is confirmed when the order is submitted',
    publicCheckoutMinimumOrder: 'Minimum order amount is not met.',
    publicCheckoutServiceDisabled: 'This service is not available right now.',
    publicCheckoutAllServicesDisabled: 'Ordering is not available for this restaurant.',
    publicCheckoutPreviewMode:
      'Preview mode — use a real restaurant link to place an order',
    publicCheckoutSubmit: 'Place order',
    publicCheckoutSubmitting: 'Placing order…',
    publicCheckoutSuccess: 'Your order was received successfully.',
    publicOrderErrorValidation: 'Check your details and try again.',
    publicOrderErrorNotFound:
      'The restaurant or a menu item is no longer available. Review the menu and your cart.',
    publicOrderErrorConflict: 'Unable to place the order. Check service or minimum amount.',
    publicOrderErrorTooManyRequests: 'Too many requests. Please try again later.',
    publicOrderErrorGeneric: 'Unable to place the order. Please try again.',
    publicOrderErrorReviewCart: 'Review your cart and try again.',
    publicConfirmationTitle: 'Order confirmation',
    publicConfirmationOrderNumber: 'Order number',
    publicConfirmationOrderType: 'Order type',
    publicConfirmationStatus: 'Status',
    publicConfirmationCreatedAt: 'Placed at',
    publicConfirmationItems: 'Items',
    publicConfirmationSubtotal: 'Subtotal',
    publicConfirmationDiscount: 'Discount',
    publicConfirmationTax: 'Tax',
    publicConfirmationDeliveryFee: 'Delivery fee',
    publicConfirmationTotal: 'Total',
    publicConfirmationPickupInstructions:
      'Your order will be prepared for pickup.',
    publicConfirmationDeliveryInstructions:
      'Your order will be prepared for delivery to the provided address.',
    publicConfirmationClose: 'Close',
    publicConfirmationReturnMenu: 'Back to menu',
    publicConfirmationBackToMenu: 'Back to menu',
    publicConfirmationPreparingMessage: 'Your order will be prepared shortly.',
    publicConfirmationCloseAria: 'Close order confirmation',
    publicOrderTypePickup: 'Pickup',
    publicOrderTypeDelivery: 'Delivery',
    publicOrderTypeDineIn: 'Dine in',
    publicMenuTableBadge: 'Your table',
    publicMenuTableInvalid: 'This table link is invalid or expired.',
    publicCheckoutTableRequired: 'A table token is required to place this order.',
    publicCheckoutOrderType: 'Order type',
    publicOrderStatusNew: 'New',
    publicStaffLogin: 'Staff login',
    publicConfirmationSuccessTitle: 'Your order has been received',
    publicConfirmationSuccessLead: 'Your order will be prepared shortly.',
    publicMenuHeroKicker: 'A thoughtfully crafted dining experience',
    publicMenuEyebrow: 'Menu',
    publicMenuLead: 'A curated selection of dishes in a simple and elegant ordering experience.',
    publicMenuSearchPlaceholder: 'Search for a dish...',
    publicMenuSearchLabel: 'Search for a dish',
    publicMenuAllCategories: 'All items',
    publicMenuFilteredEmpty: 'No items match the current search or category.',
    publicMenuResultCount: '{count} items shown',
    publicMenuChefChoice: "Chef's choice",
    publicMenuAvailable: 'Available now',
    publicMenuItemUnavailable: 'Unavailable',
    menuDiscount: "Discount",
    menuDiscountNone: "No discount",
    menuDiscountPercentage: "Percentage",
    menuDiscountFixed: "Fixed deduction",
    menuDiscountSale: "Final sale price",
    menuDiscountUniform: "Uniform discount for all sizes",
    menuDiscountIndividual: "Individual size discounts",
    menuDiscountValue: "Discount value",
    menuDiscountPercentValue: "Percentage (%)",
    menuDiscountInvalid: "Enter a valid price and discount with up to two decimal places. Discounts must stay within the base price or 100%.",
    menuDiscountPreview: "Base {base} · Savings {discount} · Final {final}",
    menuItemSavings: "Item savings",
    menuPricesChanged: "Some item prices changed. Review the updated total, then confirm the order again.",
    sizePricing: 'Item pricing',
    sizeSingle: 'Single price',
    sizeMultiple: 'Multiple sizes',
    sizeAdd: 'Add size',
    sizeRemove: 'Remove size',
    sizePresetStandard: 'Small / Medium / Large',
    sizePresetFamily: 'Regular / Double / Family',
    sizeConfirmConversion: 'Confirm single-price sales and retain the saved sizes.',
    sizeMinimum: 'Add at least two sizes.',
    sizeInvalid: 'Enter unique names, nonnegative prices with up to two decimal places, and valid display orders.',
    sizeAvailabilityRequired: 'Make at least one size available for sale.',
    sizeChoose: 'Choose a size',
    sizeFrom: 'From',
    sizeQuantity: 'Quantity',
    publicMenuAddToCart: 'Add to cart',
    publicMenuAddedCheck: 'Added ✓',
    publicMenuCartReady: 'Your cart is ready',
    publicMenuViewCart: 'View cart',
    publicMenuCartSubtitle: 'Review your cart and adjust quantities easily.',
    publicMenuCheckoutDescription: 'Enter your details to complete the order',
    publicMenuConfirmOrder: 'Confirm order',
    publicMenuCancel: 'Cancel',
    publicMenuFooterCopy: '© A thoughtfully designed dining experience.',
    publicFooterBrowseMenu: 'Browse the menu',
    publicFooterExplore: 'Explore',
    publicFooterCategories: 'Categories',
    publicFooterContact: 'Contact us',
    publicFooterAddress: 'Address',
    publicFooterPhone: 'Phone',
    publicFooterWhatsApp: 'WhatsApp',
    publicFooterRights: 'All rights reserved',
    publicMenuToastAdded: 'Added to cart',
    languageArabic: 'العربية',
    languageEnglish: 'EN',
  },
};

/** @deprecated Use LocaleService */
export { LocaleService as Locale };
