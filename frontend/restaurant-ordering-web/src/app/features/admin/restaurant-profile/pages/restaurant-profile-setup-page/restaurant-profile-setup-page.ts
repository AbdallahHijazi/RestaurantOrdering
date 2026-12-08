import {
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { publicRestaurantOrigin } from '../../../../../core/config/api-config';
import { catchError, forkJoin, map, of, switchMap, tap, throwError, type Observable } from 'rxjs';
import {
  NonNullableFormBuilder,
  ReactiveFormsModule,
  Validators,
  type AbstractControl,
  type ValidationErrors,
} from '@angular/forms';
import {
  DEFAULT_RESTAURANT_ACCENT,
  RESTAURANT_ACCENT_HEX_PATTERN,
  RestaurantThemeService,
} from '../../../../../core/theme/restaurant-theme';
import { LocaleService, type SupportedLocale } from '../../../../../core/localization/locale';
import { LocaleApiService } from '../../../../../core/localization/locale-api.service';
import type { RestaurantLocaleSettings } from '../../../../../core/localization/locale.types';
import { AuthService } from '../../../../../core/auth/auth.service';
import { RestaurantLivePreview } from '../../components/restaurant-live-preview/restaurant-live-preview';
import { RestaurantLocaleSettingsPanel } from '../../components/restaurant-locale-settings-panel/restaurant-locale-settings-panel';
import { AdminBrandingService } from '../../../../../core/layouts/admin-layout/admin-branding.service';
import {
  FloatingNotificationPill,
  type FloatingNotificationTone,
} from '../../../../../shared/ui/floating-notification-pill/floating-notification-pill';
import { RestaurantProfileApiService, type BrandingSaveError } from '../../data-access/restaurant-profile-api';
import {
  buildUpdateSettingsRequest,
  createSettingsSnapshot,
  isCurrencyCodeValid,
  mapSettingsDtoToFormPatch,
} from '../../data-access/restaurant-profile-settings.util';
import { formatPrimaryLanguageLabel } from '../../../pages/menu-management-page/menu-catalog.util';
import {
  resolvePrimaryProfileContent,
  syncLegacyFromProfileContent,
} from '../../data-access/profile-content.util';
import {
  createImagePreviewUrl,
  normalizeSlugInput,
  revokeImagePreviewUrl,
  SLUG_PATTERN,
  validateImageFile,
} from '../../data-access/image-preview.util';
import { resolveApiAssetUrl } from '../../../../../core/config/resolve-api-asset-url';
import type { UploadedMediaFile } from '../../../data-access/admin-menu.models';
import type {
  RestaurantApiDto,
  RestaurantSettingsApiDto,
} from '../../../../public-menu/data-access/public-menu.dto';
import {
  PublicMenuApiService,
  type PublicMenuLoadError,
} from '../../../../public-menu/data-access/public-menu-api';
import { MOCK_PUBLIC_MENU } from '../../../../public-menu/data-access/public-menu-mock.data';
import type {
  PublicMenuCategory,
  PublicMenuItem,
} from '../../../../public-menu/models/public-menu.models';
import type {
  ProfilePreviewMenuState,
  RestaurantProfileFormValue,
  RestaurantProfilePreviewData,
  RestaurantSettingsSnapshot,
} from '../../models/restaurant-profile.models';
import { IconButton } from '../../../../../shared/ui/icon-button/icon-button';

type PageLoadState = 'loading' | 'ready' | 'settings-error' | 'demo';
type ProfileSavePhase = 'idle' | 'uploading-logo' | 'uploading-cover' | 'saving';
type WorkspaceTab = 'identity' | 'localization' | 'languages' | 'contact' | 'delivery';

const WORKSPACE_TABS: WorkspaceTab[] = ['identity', 'localization', 'languages', 'contact', 'delivery'];

const CURRENCY_CODE_PATTERN = /^[A-Za-z]{3}$/;

const PROFILE_CONTROL_NAMES = [
  'profileContent',
  'slug',
  'countryCode',
  'defaultLocale',
  'supportedLocales',
  'phoneCountryCode',
  'phoneNumber',
  'whatsAppNumber',
  'email',
  'city',
] as const;

/** The Localization section also persists the time zone (a restaurant setting). */
const LOCALIZATION_CONTROL_NAMES = [...PROFILE_CONTROL_NAMES, 'timeZone'] as const;

const SETTINGS_CONTROL_NAMES = [
  'currencyCode',
  'timeZone',
  'isPickupEnabled',
  'isDeliveryEnabled',
  'deliveryFee',
  'minimumOrderAmount',
  'taxRate',
] as const;

function orderingMethodsValidator(control: AbstractControl): ValidationErrors | null {
  const pickup = control.get('isPickupEnabled')?.value === true;
  const delivery = control.get('isDeliveryEnabled')?.value === true;
  return pickup || delivery ? null : { orderingMethodRequired: true };
}

import { ErrorState } from '../../../../../shared/ui/error-state/error-state';

@Component({
  selector: 'app-restaurant-profile-setup-page',
  imports: [ErrorState, 
    IconButton,
    ReactiveFormsModule,
    RestaurantLivePreview,
    RestaurantLocaleSettingsPanel,
    FloatingNotificationPill,
  ],
  templateUrl: './restaurant-profile-setup-page.html',
  styleUrls: [
    './restaurant-profile-setup-page.scss',
    './restaurant-profile-setup-page.identity.scss',
    './restaurant-profile-setup-page.media.scss',
    './restaurant-profile-setup-page.settings.scss',
  ],
})
export class RestaurantProfileSetupPage {
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly profileApi = inject(RestaurantProfileApiService);
  private readonly localeApi = inject(LocaleApiService);
  private readonly publicMenuApi = inject(PublicMenuApiService);
  private readonly authService = inject(AuthService);
  private readonly branding = inject(AdminBrandingService);
  protected readonly localeService = inject(LocaleService);
  private readonly themeService = inject(RestaurantThemeService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly pageState = signal<PageLoadState>('loading');
  protected readonly profileSaveNotice = signal<string | null>(null);
  protected readonly settingsSaveNotice = signal<string | null>(null);
  protected readonly savingProfile = signal(false);
  protected readonly savingSettings = signal(false);
  protected readonly profileSavePhase = signal<ProfileSavePhase>('idle');
  protected readonly logoFileName = signal<string | null>(null);
  protected readonly coverFileName = signal<string | null>(null);
  protected readonly linkCopyNotice = signal<string | null>(null);
  /** Tone of each notice (the messages themselves stay in the signals above). */
  protected readonly profileNoticeTone = signal<FloatingNotificationTone>('success');
  protected readonly settingsNoticeTone = signal<FloatingNotificationTone>('success');
  protected readonly linkNoticeTone = signal<FloatingNotificationTone>('success');

  /**
   * ONE floating toast for every page-level notice (profile save, ordering settings, link copy), so two
   * of them can never be on screen at once or overlap. Priority: profile > settings > link copy.
   */
  protected readonly activeToast = computed<{
    source: 'profile' | 'settings' | 'link';
    message: string;
    tone: FloatingNotificationTone;
  } | null>(() => {
    const profile = this.profileSaveNotice();
    if (profile) {
      return { source: 'profile', message: profile, tone: this.profileNoticeTone() };
    }
    const settings = this.settingsSaveNotice();
    if (settings) {
      return { source: 'settings', message: settings, tone: this.settingsNoticeTone() };
    }
    const link = this.linkCopyNotice();
    return link ? { source: 'link', message: link, tone: this.linkNoticeTone() } : null;
  });
  protected readonly logoPreviewUrl = signal<string | null>(null);
  protected readonly coverPreviewUrl = signal<string | null>(null);
  private readonly pendingLogoFile = signal<File | null>(null);
  private readonly pendingCoverFile = signal<File | null>(null);
  private readonly uploadedLogoMedia = signal<UploadedMediaFile | null>(null);
  private readonly uploadedCoverMedia = signal<UploadedMediaFile | null>(null);
  private readonly persistedLogoFileId = signal<string | null>(null);
  private profileSnapshot: RestaurantProfileFormValue | null = null;

  private readonly settingsSnapshot = signal<RestaurantSettingsSnapshot>({
    workingHoursJson: null,
  });

  private readonly catalogSlug = signal('');

  protected readonly localeSettings = signal<RestaurantLocaleSettings | null>(null);
  protected readonly profileContentWarning = signal(false);

  protected readonly primaryLanguageLabel = computed(() => {
    const settings = this.localeSettings();
    if (!settings) {
      return this.localeService.locale() === 'ar' ? 'العربية' : 'English';
    }

    return formatPrimaryLanguageLabel(settings);
  });

  protected readonly primaryLocaleCode = computed(
    () => this.localeSettings()?.defaultLocale?.trim().toLowerCase() ?? 'ar',
  );

  protected readonly previewMenuState = signal<ProfilePreviewMenuState>('idle');
  protected readonly previewMenuCategories = signal<PublicMenuCategory[]>([]);
  protected readonly previewMenuItems = signal<PublicMenuItem[]>([]);
  protected readonly previewMenuResolved = signal<{
    name?: string | null;
    description?: string | null;
    address?: string | null;
  } | null>(null);

  private lastPreviewMenuRequestKey: string | null = null;

  protected readonly activeWorkspaceTab = signal<WorkspaceTab>('identity');
  /** No backend publish endpoint exists in the current API surface. */
  protected readonly publishAvailable = false;

  protected readonly hasUnsavedProfileChanges = computed(() => {
    this.formRevision();
    return (
      this.form.dirty ||
      this.pendingLogoFile() !== null ||
      this.pendingCoverFile() !== null ||
      this.uploadedLogoMedia() !== null ||
      this.uploadedCoverMedia() !== null
    );
  });

  protected readonly previewSyncStatus = computed<'synced' | 'unsaved'>(() =>
    this.hasUnsavedProfileChanges() ? 'unsaved' : 'synced',
  );

  protected readonly publicMenuBaseUrl = computed(() => {
    if (typeof window === 'undefined') {
      return '/r/';
    }

    return `${publicRestaurantOrigin()}/r/`;
  });

  protected readonly publicMenuUrl = computed(() => {
    this.formRevision();
    const slug = normalizeSlugInput(this.form.controls.slug.value);
    return `${this.publicMenuBaseUrl()}${slug}/menu`;
  });

  protected readonly canSaveSettings = computed(
    () => this.pageState() === 'ready' || this.pageState() === 'demo',
  );

  protected readonly settingsLoadFailed = computed(
    () => this.pageState() === 'settings-error',
  );

  protected readonly workspaceTabs = WORKSPACE_TABS;

  protected dismissToast(): void {
    switch (this.activeToast()?.source) {
      case 'profile':
        this.profileSaveNotice.set(null);
        break;
      case 'settings':
        this.settingsSaveNotice.set(null);
        break;
      case 'link':
        this.linkCopyNotice.set(null);
        break;
    }
  }

  private notifyProfile(message: string, tone: FloatingNotificationTone): void {
    this.profileNoticeTone.set(tone);
    this.profileSaveNotice.set(message);
  }

  private notifySettings(message: string, tone: FloatingNotificationTone): void {
    this.settingsNoticeTone.set(tone);
    this.settingsSaveNotice.set(message);
  }

  private notifyLink(message: string, tone: FloatingNotificationTone): void {
    this.linkNoticeTone.set(tone);
    this.linkCopyNotice.set(message);
  }

  protected workspaceTabLabel(tab: WorkspaceTab): string {
    switch (tab) {
      case 'identity':
        return this.localeService.uiText('profileTabIdentity');
      case 'localization':
        return this.localeService.uiText('profileTabLocalization');
      case 'languages':
        return this.localeService.uiText('profileTabLanguages');
      case 'contact':
        return this.localeService.uiText('profileTabContact');
      case 'delivery':
        return this.localeService.uiText('profileTabDelivery');
    }
  }

  protected workspaceTabPanelId(tab: WorkspaceTab): string {
    return `profile-tabpanel-${tab}`;
  }

  protected selectWorkspaceTab(tab: WorkspaceTab): void {
    this.activeWorkspaceTab.set(tab);
  }

  protected onWorkspaceTabKeydown(event: KeyboardEvent, tab: WorkspaceTab, index: number): void {
    const tabs = WORKSPACE_TABS;
    let nextIndex = index;

    switch (event.key) {
      case 'ArrowRight': {
        const step = this.localeService.direction() === 'rtl' ? -1 : 1;
        nextIndex = (index + step + tabs.length) % tabs.length;
        break;
      }
      case 'ArrowLeft': {
        const step = this.localeService.direction() === 'rtl' ? 1 : -1;
        nextIndex = (index + step + tabs.length) % tabs.length;
        break;
      }
      case 'Home':
        nextIndex = 0;
        break;
      case 'End':
        nextIndex = tabs.length - 1;
        break;
      default:
        return;
    }

    event.preventDefault();
    this.selectWorkspaceTab(tabs[nextIndex]);
    const nextTabId = `profile-tab-${tabs[nextIndex]}`;
    document.getElementById(nextTabId)?.focus();
  }

  protected isUploadingBranding(): boolean {
    const phase = this.profileSavePhase();
    return phase === 'uploading-logo' || phase === 'uploading-cover';
  }

  /**
   * Backend validation and ownership enforcement are required when wiring real saves.
   * Frontend validators below are UX-only.
   */
  readonly form = this.fb.group(
    {
      profileContent: this.fb.group({
        name: this.fb.control(MOCK_PUBLIC_MENU.restaurant.nameAr, [
          Validators.required,
          Validators.maxLength(120),
        ]),
        description: this.fb.control(MOCK_PUBLIC_MENU.restaurant.descriptionAr ?? '', [
          Validators.maxLength(500),
        ]),
        address: this.fb.control(MOCK_PUBLIC_MENU.restaurant.addressAr ?? '', [
          Validators.maxLength(200),
        ]),
      }),
      nameAr: this.fb.control(MOCK_PUBLIC_MENU.restaurant.nameAr, [Validators.maxLength(120)]),
      nameEn: this.fb.control(MOCK_PUBLIC_MENU.restaurant.nameEn ?? '', [Validators.maxLength(120)]),
      descriptionAr: this.fb.control(MOCK_PUBLIC_MENU.restaurant.descriptionAr ?? '', [
        Validators.maxLength(500),
      ]),
      descriptionEn: this.fb.control(MOCK_PUBLIC_MENU.restaurant.descriptionEn ?? '', [
        Validators.maxLength(500),
      ]),
      slug: this.fb.control(MOCK_PUBLIC_MENU.restaurant.slug, [
        Validators.required,
        Validators.minLength(3),
        Validators.maxLength(80),
        Validators.pattern(SLUG_PATTERN),
      ]),
      primaryAccentColor: this.fb.control(
        MOCK_PUBLIC_MENU.restaurant.primaryAccentColor ?? DEFAULT_RESTAURANT_ACCENT,
        [Validators.required, Validators.pattern(RESTAURANT_ACCENT_HEX_PATTERN)],
      ),
      countryCode: this.fb.control(MOCK_PUBLIC_MENU.restaurant.countryCode, [
        Validators.required,
        Validators.maxLength(2),
      ]),
      defaultLocale: this.fb.control<'ar' | 'en'>('ar', Validators.required),
      supportedLocales: this.fb.control<SupportedLocale[]>(
        ['ar', 'en'] as SupportedLocale[],
        Validators.required,
      ),
      currencyCode: this.fb.control(MOCK_PUBLIC_MENU.orderSettings.currencyCode, [
        Validators.required,
        Validators.pattern(CURRENCY_CODE_PATTERN),
      ]),
      timeZone: this.fb.control(MOCK_PUBLIC_MENU.restaurant.timeZone ?? 'Asia/Riyadh', [
        Validators.required,
        Validators.maxLength(80),
      ]),
      phoneCountryCode: this.fb.control('+966', [Validators.required, Validators.maxLength(5)]),
      phoneNumber: this.fb.control(MOCK_PUBLIC_MENU.restaurant.phoneNumber ?? '', [
        Validators.required,
        Validators.minLength(8),
        Validators.maxLength(20),
      ]),
      whatsAppNumber: this.fb.control(MOCK_PUBLIC_MENU.restaurant.whatsAppNumber ?? '', [
        Validators.maxLength(20),
      ]),
      email: this.fb.control('', [Validators.email, Validators.maxLength(120)]),
      city: this.fb.control('', [Validators.maxLength(80)]),
      addressAr: this.fb.control(MOCK_PUBLIC_MENU.restaurant.addressAr ?? '', [
        Validators.maxLength(200),
      ]),
      addressEn: this.fb.control(MOCK_PUBLIC_MENU.restaurant.addressEn ?? '', [
        Validators.maxLength(200),
      ]),
      isPickupEnabled: this.fb.control(MOCK_PUBLIC_MENU.orderSettings.isPickupEnabled),
      isDeliveryEnabled: this.fb.control(MOCK_PUBLIC_MENU.orderSettings.isDeliveryEnabled),
      deliveryFee: this.fb.control(MOCK_PUBLIC_MENU.orderSettings.deliveryFee, [
        Validators.min(0),
      ]),
      minimumOrderAmount: this.fb.control(MOCK_PUBLIC_MENU.orderSettings.minimumOrderAmount, [
        Validators.min(0),
      ]),
      taxRate: this.fb.control(MOCK_PUBLIC_MENU.orderSettings.taxRate, [
        Validators.min(0),
        Validators.max(100),
      ]),
    },
    { validators: [orderingMethodsValidator] },
  );

  private readonly formRevision = signal(0);

  protected readonly previewData = computed<RestaurantProfilePreviewData>(() => {
    this.formRevision();
    this.previewMenuResolved();
    const value = this.form.getRawValue();
    const profileContent = value.profileContent;
    const primaryLocale = this.primaryLocaleCode();
    const legacy = syncLegacyFromProfileContent(primaryLocale, profileContent, {
      nameAr: value.nameAr,
      nameEn: value.nameEn,
      descriptionAr: value.descriptionAr,
      descriptionEn: value.descriptionEn,
      addressAr: value.addressAr,
      addressEn: value.addressEn,
    });

    const resolved = this.previewMenuResolved();

    return {
      slug: normalizeSlugInput(value.slug),
      primaryLocale,
      primaryName: profileContent.name.trim() || null,
      primaryDescription: profileContent.description.trim() || null,
      primaryAddress: profileContent.address.trim() || null,
      nameAr: legacy.nameAr?.trim() || '',
      nameEn: legacy.nameEn?.trim() || null,
      descriptionAr: legacy.descriptionAr?.trim() || null,
      descriptionEn: legacy.descriptionEn?.trim() || null,
      logoUrl: this.logoPreviewUrl(),
      coverImageUrl: this.coverPreviewUrl(),
      primaryAccentColor: value.primaryAccentColor.trim(),
      countryCode: value.countryCode.trim().toUpperCase(),
      currencyCode: value.currencyCode.trim().toUpperCase(),
      timeZone: value.timeZone.trim(),
      phoneNumber: value.phoneNumber.trim(),
      whatsAppNumber: value.whatsAppNumber.trim() || null,
      addressAr: legacy.addressAr?.trim() || null,
      addressEn: legacy.addressEn?.trim() || null,
      resolvedName: resolved?.name ?? null,
      resolvedDescription: resolved?.description ?? null,
      resolvedAddress: resolved?.address ?? null,
    };
  });

  constructor() {
    this.form.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      this.formRevision.update((value) => value + 1);
    });

    effect(() => {
      this.themeService.applyAccent(this.previewData().primaryAccentColor);
    });

    effect(() => {
      const slug = this.catalogSlug().trim();
      const lang = this.localeService.contentLocale();
      const state = this.pageState();
      if (!slug || state === 'demo' || state === 'loading' || state === 'settings-error') {
        return;
      }

      this.loadPreviewMenu(slug, lang);
    });

    effect(() => {
      const data = this.previewData();
      this.branding.updateBranding({
        logoUrl: data.logoUrl ?? null,
        coverImageUrl: data.coverImageUrl ?? null,
        nameAr: data.nameAr,
        nameEn: data.nameEn ?? null,
      });
    });

    this.destroyRef.onDestroy(() => {
      revokeImagePreviewUrl(this.logoPreviewUrl());
      revokeImagePreviewUrl(this.coverPreviewUrl());
      document.body.style.overflow = '';
    });

    this.loadProfile();
  }

  protected retryLoadSettings(): void {
    this.loadProfile();
  }

  protected refreshPreviewMenu(): void {
    if (this.pageState() === 'demo') {
      this.applyDemoPreviewCatalog();
      return;
    }

    const slug = this.catalogSlug().trim();
    if (slug) {
      this.loadPreviewMenu(slug, this.localeService.contentLocale(), true);
    }
  }

  protected onSlugBlur(): void {
    const control = this.form.controls.slug;
    control.setValue(normalizeSlugInput(control.value));
  }

  protected async copyPublicMenuUrl(): Promise<void> {
    const url = this.publicMenuUrl();

    try {
      if (navigator.clipboard?.writeText) {
        await navigator.clipboard.writeText(url);
      } else {
        const textArea = document.createElement('textarea');
        textArea.value = url;
        textArea.setAttribute('readonly', '');
        textArea.style.position = 'fixed';
        textArea.style.opacity = '0';
        document.body.appendChild(textArea);
        textArea.select();
        const copied = document.execCommand('copy');
        textArea.remove();
        if (!copied) {
          throw new Error('Copy command failed');
        }
      }

      this.notifyLink(this.localeService.uiText('profileLinkCopied'), 'success');
    } catch {
      this.notifyLink(this.localeService.uiText('profileLinkCopyFailed'), 'error');
    }
  }

  protected onLogoSelected(event: Event): void {
    this.handleImageSelection(event, 'logo', (url, fileName) => {
      revokeImagePreviewUrl(this.logoPreviewUrl());
      this.logoPreviewUrl.set(url);
      this.logoFileName.set(fileName);
    });
  }

  protected onCoverSelected(event: Event): void {
    this.handleImageSelection(event, 'cover', (url, fileName) => {
      revokeImagePreviewUrl(this.coverPreviewUrl());
      this.coverPreviewUrl.set(url);
      this.coverFileName.set(fileName);
    });
  }

  protected removePendingLogo(): void {
    if (!this.pendingLogoFile()) {
      return;
    }

    revokeImagePreviewUrl(this.logoPreviewUrl());
    this.pendingLogoFile.set(null);
    this.uploadedLogoMedia.set(null);
    this.logoFileName.set(null);
    this.logoPreviewUrl.set(this.profileSnapshot?.logoUrl ?? null);
    this.profileSaveNotice.set(null);
  }

  protected resetProfileChanges(): void {
    const snapshot = this.profileSnapshot;
    if (!snapshot || this.savingProfile()) {
      return;
    }

    revokeImagePreviewUrl(this.logoPreviewUrl());
    revokeImagePreviewUrl(this.coverPreviewUrl());

    const { logoUrl, coverImageUrl, ...formValue } = structuredClone(snapshot);
    this.form.reset(formValue);
    this.logoPreviewUrl.set(logoUrl);
    this.coverPreviewUrl.set(coverImageUrl);
    this.logoFileName.set(null);
    this.coverFileName.set(null);
    this.pendingLogoFile.set(null);
    this.pendingCoverFile.set(null);
    this.uploadedLogoMedia.set(null);
    this.uploadedCoverMedia.set(null);
    this.notifyProfile(this.localeService.uiText('profileChangesCancelled'), 'warning');
    this.linkCopyNotice.set(null);
    this.form.markAsPristine();
    this.form.markAsUntouched();
  }

  protected profileSaveLabel(): string {
    switch (this.profileSavePhase()) {
      case 'uploading-logo':
        return this.localeService.uiText('profileUploadingLogo');
      case 'uploading-cover':
        return this.localeService.uiText('profileUploadingCoverImage');
      case 'saving':
        return this.localeService.uiText('profileSavingRestaurant');
      default:
        return this.savingProfile()
          ? this.localeService.uiText('profileSavingRestaurant')
          : this.localeService.uiText('profileSaveRestaurant');
    }
  }

  protected fieldError(controlName: keyof typeof this.form.controls): string | null {
    const control = this.form.controls[controlName];
    if (!control.touched && !this.form.touched) {
      return null;
    }

    if (controlName === 'taxRate' && (control.hasError('min') || control.hasError('max'))) {
      return this.localeService.uiText('profileValidationTaxRate');
    }

    if (
      (controlName === 'deliveryFee' || controlName === 'minimumOrderAmount') &&
      control.hasError('min')
    ) {
      return this.localeService.uiText('profileValidationNonNegative');
    }

    if (controlName === 'currencyCode' && control.invalid) {
      const raw = String(control.value ?? '');
      if (/[$€£¥]/.test(raw) || /[^A-Za-z]/.test(raw.trim())) {
        return this.localeService.uiText('profileValidationCurrencySymbol');
      }

      return this.localeService.uiText('profileValidationCurrency');
    }

    return null;
  }

  protected orderingMethodError(): boolean {
    return this.form.hasError('orderingMethodRequired');
  }

  /** Localization section: saves the restaurant profile *and* the time zone it displays. */
  protected saveLocalization(): void {
    this.saveRestaurantProfile(true);
  }

  protected saveRestaurantProfile(includeTimeZone = false): void {
    const controlNames = includeTimeZone ? LOCALIZATION_CONTROL_NAMES : PROFILE_CONTROL_NAMES;
    this.markControlsTouched(controlNames);

    if (!this.canSaveSettings() || !this.isControlGroupValid(controlNames)) {
      return;
    }

    const payload = this.buildFormValue();
    const restaurantId = this.authService.restaurantId();
    if (!restaurantId) {
      this.profileApi
        .saveRestaurantProfile(payload)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: () => {
            this.notifyProfile(this.localeService.uiText('demoSaveNotice'), 'warning');
          },
        });
      return;
    }

    let profileSaved = false;
    this.savingProfile.set(true);
    this.profileSavePhase.set(
      this.pendingLogoFile() ? 'uploading-logo' : this.pendingCoverFile() ? 'uploading-cover' : 'saving',
    );
    this.profileSaveNotice.set(null);

    this.ensureLogoUploaded(restaurantId)
      .pipe(
        switchMap((uploadedLogo) =>
          this.ensureCoverUploaded(restaurantId).pipe(
            map((uploadedCover) => ({ uploadedLogo, uploadedCover })),
          ),
        ),
        switchMap(({ uploadedLogo, uploadedCover }) => {
          this.profileSavePhase.set('saving');
          const payload = this.buildFormValue();
          return this.profileApi
            .updateProfileContent(restaurantId, this.profileApi.toProfileUpdateRequest(payload))
            .pipe(
              catchError((error: unknown) =>
                throwError(() => this.mapProfileContentSaveError(error)),
              ),
              switchMap((restaurant) => {
              profileSaved = true;
              const logoLink$ = uploadedLogo
                ? this.profileApi.setRestaurantLogo(restaurantId, uploadedLogo.id)
                : of(restaurant);
              return logoLink$.pipe(
                switchMap((afterLogo) => {
                  if (!uploadedCover) {
                    return of({ restaurant: afterLogo, uploadedLogo, uploadedCover });
                  }

                  return this.profileApi
                    .setRestaurantCoverImage(restaurantId, uploadedCover.id)
                    .pipe(
                      map((afterCover) => ({
                        restaurant: afterCover,
                        uploadedLogo,
                        uploadedCover,
                      })),
                    );
                }),
              );
            }),
          );
        }),
        // The time zone is a restaurant *setting* (not part of the restaurant PUT). Only the
        // Localization section saves it, so identity/contact saves stay independent of settings.
        switchMap((result) =>
          includeTimeZone
            ? this.persistTimeZone(restaurantId, this.buildFormValue().timeZone).pipe(map(() => result))
            : of(result),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (result) => {
          if (result.uploadedLogo) {
            this.uploadedLogoMedia.set(result.uploadedLogo);
            this.pendingLogoFile.set(null);
          }
          if (result.uploadedCover) {
            this.uploadedCoverMedia.set(result.uploadedCover);
            this.pendingCoverFile.set(null);
          }

          this.applyBrandingAfterSave(result);
          this.catalogSlug.set(payload.slug);
          this.savingProfile.set(false);
          this.profileSavePhase.set('idle');
          this.form.markAsPristine();
          this.uploadedLogoMedia.set(null);
          this.uploadedCoverMedia.set(null);
          this.captureProfileSnapshot();
          this.notifyProfile(this.localeService.uiText('profileRestaurantSaved'), 'success');
          this.reloadProfileAfterSave(payload.slug);
        },
        error: (error: { type?: BrandingSaveError; detail?: string | null }) => {
          this.savingProfile.set(false);
          this.profileSavePhase.set('idle');
          if (profileSaved) {
            this.catalogSlug.set(payload.slug);
            this.notifyProfile(this.localeService.uiText('profilePartiallySaved'), 'warning');
          } else {
            this.notifyProfile(this.brandingErrorMessage(error?.type, error?.detail), 'error');
          }
        },
      });
  }

  /**
   * Saves only the time zone, merged into the *persisted* ordering settings so unrelated settings
   * (fees, tax, currency, service toggles) that may have unsaved edits in the form are never written.
   */
  private persistTimeZone(restaurantId: string, timeZone: string): Observable<unknown> {
    const nextTimeZone = timeZone.trim();

    return this.profileApi.getSettings(restaurantId).pipe(
      switchMap((settings) => {
        if (settings.timeZone === nextTimeZone) {
          return of(settings);
        }

        return this.profileApi.updateSettings(
          restaurantId,
          buildUpdateSettingsRequest(
            { ...mapSettingsDtoToFormPatch(settings), timeZone: nextTimeZone },
            createSettingsSnapshot(settings),
          ),
        );
      }),
      catchError(() => throwError(() => ({ type: 'timezone-save' satisfies BrandingSaveError }))),
    );
  }

  private ensureLogoUploaded(restaurantId: string): Observable<UploadedMediaFile | null> {
    const cached = this.uploadedLogoMedia();
    if (cached) {
      return of(cached);
    }

    const pending = this.pendingLogoFile();
    if (!pending) {
      return of(null);
    }

    this.profileSavePhase.set('uploading-logo');
    return this.profileApi.uploadMedia(restaurantId, pending).pipe(
      tap((media) => this.uploadedLogoMedia.set(media)),
      catchError(() => throwError(() => ({ type: 'logo-upload' satisfies BrandingSaveError }))),
    );
  }

  private ensureCoverUploaded(restaurantId: string): Observable<UploadedMediaFile | null> {
    const cached = this.uploadedCoverMedia();
    if (cached) {
      return of(cached);
    }

    const pending = this.pendingCoverFile();
    if (!pending) {
      return of(null);
    }

    this.profileSavePhase.set('uploading-cover');
    return this.profileApi.uploadMedia(restaurantId, pending).pipe(
      tap((media) => this.uploadedCoverMedia.set(media)),
      catchError(() => throwError(() => ({ type: 'cover-upload' satisfies BrandingSaveError }))),
    );
  }

  private brandingErrorMessage(type?: BrandingSaveError, detail?: string | null): string {
    switch (type) {
      case 'logo-upload':
        return this.localeService.uiText('profileLogoUploadFailed');
      case 'cover-upload':
        return this.localeService.uiText('profileCoverUploadFailed');
      case 'profile-content-save':
        return this.profileContentSaveErrorMessage(detail);
      case 'timezone-save':
        return this.localeService.uiText('profileTimeZoneSaveFailed');
      default:
        return this.localeService.uiText('adminMenuErrorGeneric');
    }
  }

  private mapProfileContentSaveError(
    error: unknown,
  ): { type: BrandingSaveError; detail?: string | null } {
    if (error && typeof error === 'object' && 'type' in error) {
      return error as { type: BrandingSaveError; detail?: string | null };
    }

    return { type: 'profile-content-save', detail: this.extractProfileContentErrorDetail(error) };
  }

  private profileContentSaveErrorMessage(detail?: string | null): string {
    return detail?.trim() || this.localeService.uiText('adminMenuErrorGeneric');
  }

  private extractProfileContentErrorDetail(error: unknown): string | null {
    if (!(error instanceof HttpErrorResponse)) {
      return null;
    }

    const body = error.error;
    if (!body || typeof body !== 'object') {
      return null;
    }

    const record = body as Record<string, unknown>;
    if (typeof record['detail'] === 'string' && record['detail'].trim()) {
      return record['detail'];
    }

    const errors = record['errors'];
    if (errors && typeof errors === 'object') {
      const messages = Object.values(errors as Record<string, unknown>)
        .flatMap((value) => (Array.isArray(value) ? value : []))
        .filter((value): value is string => typeof value === 'string' && value.trim().length > 0);
      if (messages.length > 0) {
        return messages.join(' · ');
      }
    }

    return null;
  }

  private applyBrandingAfterSave(
    result: {
      restaurant: RestaurantApiDto;
      uploadedLogo: UploadedMediaFile | null;
      uploadedCover: UploadedMediaFile | null;
    },
  ): void {
    this.applyBrandingFromRestaurant(result.restaurant);
  }

  private reloadProfileAfterSave(slug: string): void {
    const restaurantId = this.authService.restaurantId();
    if (!restaurantId) {
      return;
    }

    forkJoin({
      profile: this.profileApi.loadProfile(restaurantId),
      localeSettings: this.localeApi
        .getRestaurantLocaleSettings(restaurantId)
        .pipe(catchError(() => of(null))),
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ profile, localeSettings }) => {
          this.localeSettings.set(localeSettings);
          this.applyRestaurantToForm(profile.restaurant, profile.settings, localeSettings);
          this.settingsSnapshot.set(createSettingsSnapshot(profile.settings));
          this.applyBrandingFromRestaurant(profile.restaurant);
          this.form.markAsPristine();
          this.captureProfileSnapshot();
        },
        error: () => {
          this.notifyProfile(this.localeService.uiText('profileReloadFailed'), 'error');
        },
      });
  }

  protected saveOrderingSettings(): void {
    this.markControlsTouched(SETTINGS_CONTROL_NAMES);

    if (!this.canSaveSettings() || this.pageState() === 'settings-error') {
      return;
    }

    if (!this.isControlGroupValid(SETTINGS_CONTROL_NAMES) || this.orderingMethodError()) {
      return;
    }

    const payload = this.buildFormValue();
    if (!isCurrencyCodeValid(payload.currencyCode)) {
      return;
    }

    this.savingSettings.set(true);
    this.settingsSaveNotice.set(null);

    this.profileApi
      .saveOrderingSettings(payload, this.settingsSnapshot())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.savingSettings.set(false);
          this.notifySettings(
            result.mode === 'api'
              ? this.localeService.uiText('profileSettingsSaved')
              : this.localeService.uiText('demoSaveNotice'),
            result.mode === 'api' ? 'success' : 'warning',
          );
        },
        error: () => {
          this.savingSettings.set(false);
          this.notifySettings(this.localeService.uiText('adminMenuErrorGeneric'), 'error');
        },
      });
  }

  private markControlsTouched(controlNames: readonly (keyof typeof this.form.controls)[]): void {
    for (const name of controlNames) {
      if (name === 'profileContent') {
        this.form.controls.profileContent.markAllAsTouched();
        continue;
      }

      this.form.controls[name].markAsTouched();
    }
  }

  private isControlGroupValid(
    controlNames: readonly (keyof typeof this.form.controls)[],
  ): boolean {
    if (controlNames.includes('profileContent') && this.form.controls.profileContent.invalid) {
      return false;
    }

    return controlNames
      .filter((name) => name !== 'profileContent')
      .every((name) => this.form.controls[name].valid);
  }

  private applyRestaurantToForm(
    restaurant: RestaurantApiDto,
    settings: RestaurantSettingsApiDto,
    localeSettings: RestaurantLocaleSettings | null,
  ): void {
    const defaultLocale = localeSettings?.defaultLocale?.trim().toLowerCase() ?? restaurant.primaryLocale ?? 'ar';
    const resolved = restaurant.primaryLocale === defaultLocale
      ? {
          content: {
            name: restaurant.primaryName ?? '',
            description: restaurant.primaryDescription ?? '',
            address: restaurant.primaryAddress ?? '',
          },
          missingPrimaryLocale: !restaurant.primaryName?.trim(),
        }
      : resolvePrimaryProfileContent(defaultLocale, {
      nameAr: restaurant.nameAr,
      nameEn: restaurant.nameEn,
      descriptionAr: restaurant.descriptionAr,
      descriptionEn: restaurant.descriptionEn,
      addressAr: restaurant.addressAr,
      addressEn: restaurant.addressEn,
    });

    this.profileContentWarning.set(resolved.missingPrimaryLocale);

    this.form.patchValue({
      profileContent: resolved.content,
      nameAr: restaurant.nameAr,
      nameEn: restaurant.nameEn ?? '',
      descriptionAr: restaurant.descriptionAr ?? '',
      descriptionEn: restaurant.descriptionEn ?? '',
      slug: restaurant.slug,
      phoneNumber: restaurant.phoneNumber,
      whatsAppNumber: restaurant.whatsAppNumber ?? '',
      addressAr: restaurant.addressAr ?? '',
      addressEn: restaurant.addressEn ?? '',
      // Legacy rows have no stored value yet: keep the form's defaults instead of blanking required fields.
      ...(restaurant.countryCode ? { countryCode: restaurant.countryCode } : {}),
      ...(restaurant.phoneCountryCode ? { phoneCountryCode: restaurant.phoneCountryCode } : {}),
      email: restaurant.email ?? '',
      city: restaurant.city ?? '',
      ...mapSettingsDtoToFormPatch(settings),
    });
  }

  private loadProfile(): void {
    const restaurantId = this.authService.restaurantId();
    if (!restaurantId) {
      this.applyMockOrderingDefaults();
      this.localeSettings.set(null);
      this.profileContentWarning.set(false);
      this.form.patchValue({
        profileContent: {
          name: MOCK_PUBLIC_MENU.restaurant.nameAr,
          description: MOCK_PUBLIC_MENU.restaurant.descriptionAr ?? '',
          address: MOCK_PUBLIC_MENU.restaurant.addressAr ?? '',
        },
      });
      this.logoPreviewUrl.set(MOCK_PUBLIC_MENU.restaurant.logoUrl ?? null);
      this.coverPreviewUrl.set(MOCK_PUBLIC_MENU.restaurant.coverImageUrl ?? null);
      this.pageState.set('demo');
      this.applyDemoPreviewCatalog();
      this.captureProfileSnapshot();
      return;
    }

    this.pageState.set('loading');
    forkJoin({
      profile: this.profileApi.loadProfile(restaurantId),
      localeSettings: this.localeApi
        .getRestaurantLocaleSettings(restaurantId)
        .pipe(catchError(() => of(null))),
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ profile, localeSettings }) => {
          this.localeSettings.set(localeSettings);
          this.applyRestaurantToForm(profile.restaurant, profile.settings, localeSettings);
          this.settingsSnapshot.set(createSettingsSnapshot(profile.settings));
          this.catalogSlug.set(profile.restaurant.slug);
          this.applyBrandingFromRestaurant(profile.restaurant);
          this.pageState.set('ready');
          this.form.markAsPristine();
          this.captureProfileSnapshot();
        },
        error: () => {
          this.pageState.set('settings-error');
        },
      });
  }

  private loadPreviewMenu(slug: string, lang?: string | null, force = false): void {
    const normalized = slug.trim().toLowerCase();
    if (!normalized) {
      this.previewMenuState.set('idle');
      this.previewMenuCategories.set([]);
      this.previewMenuItems.set([]);
      this.previewMenuResolved.set(null);
      return;
    }

    const langKey = (lang ?? this.localeService.contentLocale()).trim().toLowerCase();
    const requestKey = `${normalized}|${langKey}`;
    const state = this.previewMenuState();

    if (
      !force &&
      this.lastPreviewMenuRequestKey === requestKey &&
      (state === 'loading' ||
        state === 'loaded' ||
        state === 'empty' ||
        state === 'error')
    ) {
      return;
    }

    this.lastPreviewMenuRequestKey = requestKey;
    this.previewMenuState.set('loading');

    this.publicMenuApi
      .getMenuBySlug(normalized, langKey)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (data) => {
          this.previewMenuCategories.set(data.categories);
          this.previewMenuItems.set(data.items);
          this.previewMenuResolved.set({
            name: data.restaurant.name ?? null,
            description: data.restaurant.description ?? null,
            address: data.restaurant.address ?? null,
          });
          this.previewMenuState.set(
            data.categories.length === 0 || data.items.length === 0 ? 'empty' : 'loaded',
          );
        },
        error: (error: { type?: PublicMenuLoadError }) => {
          this.previewMenuCategories.set([]);
          this.previewMenuItems.set([]);
          this.previewMenuResolved.set(null);
          this.previewMenuState.set('error');

          if (typeof ngDevMode !== 'undefined' && ngDevMode) {
            console.error('[RestaurantProfileSetupPage] Failed to load preview menu', error);
          }
        },
      });
  }

  private applyDemoPreviewCatalog(): void {
    this.previewMenuCategories.set(structuredClone(MOCK_PUBLIC_MENU.categories));
    this.previewMenuItems.set(structuredClone(MOCK_PUBLIC_MENU.items));
    this.previewMenuState.set('demo');
  }

  private applyMockOrderingDefaults(): void {
    this.form.patchValue({
      currencyCode: MOCK_PUBLIC_MENU.orderSettings.currencyCode,
      taxRate: MOCK_PUBLIC_MENU.orderSettings.taxRate,
      deliveryFee: MOCK_PUBLIC_MENU.orderSettings.deliveryFee,
      minimumOrderAmount: MOCK_PUBLIC_MENU.orderSettings.minimumOrderAmount,
      isDeliveryEnabled: MOCK_PUBLIC_MENU.orderSettings.isDeliveryEnabled,
      isPickupEnabled: MOCK_PUBLIC_MENU.orderSettings.isPickupEnabled,
    });
    this.settingsSnapshot.set({ workingHoursJson: null });
  }

  private buildFormValue(): RestaurantProfileFormValue {
    const value = this.form.getRawValue();
    const primaryLocale = this.primaryLocaleCode();
    const legacy = syncLegacyFromProfileContent(primaryLocale, value.profileContent, {
      nameAr: value.nameAr,
      nameEn: value.nameEn,
      descriptionAr: value.descriptionAr,
      descriptionEn: value.descriptionEn,
      addressAr: value.addressAr,
      addressEn: value.addressEn,
    });

    return {
      profileContent: {
        name: value.profileContent.name.trim(),
        description: value.profileContent.description.trim(),
        address: value.profileContent.address.trim(),
      },
      nameAr: legacy.nameAr?.trim() || '',
      nameEn: legacy.nameEn?.trim() || '',
      descriptionAr: legacy.descriptionAr?.trim() || '',
      descriptionEn: legacy.descriptionEn?.trim() || '',
      slug: normalizeSlugInput(value.slug),
      logoUrl: this.logoPreviewUrl(),
      coverImageUrl: this.coverPreviewUrl(),
      primaryAccentColor: value.primaryAccentColor.trim(),
      countryCode: value.countryCode.trim().toUpperCase(),
      defaultLocale: value.defaultLocale,
      supportedLocales: value.supportedLocales,
      currencyCode: value.currencyCode.trim().toUpperCase(),
      timeZone: value.timeZone.trim(),
      phoneCountryCode: value.phoneCountryCode.trim(),
      phoneNumber: value.phoneNumber.trim(),
      whatsAppNumber: value.whatsAppNumber.trim(),
      email: value.email.trim(),
      city: value.city.trim(),
      addressAr: legacy.addressAr?.trim() || '',
      addressEn: legacy.addressEn?.trim() || '',
      isPickupEnabled: value.isPickupEnabled,
      isDeliveryEnabled: value.isDeliveryEnabled,
      deliveryFee: Number(value.deliveryFee),
      minimumOrderAmount: Number(value.minimumOrderAmount),
      taxRate: Number(value.taxRate),
    };
  }

  private captureProfileSnapshot(): void {
    this.profileSnapshot = structuredClone(this.buildFormValue());
  }

  private applyBrandingFromRestaurant(restaurant: RestaurantApiDto): void {
    this.persistedLogoFileId.set(restaurant.logoFileId ?? null);

    if (!this.pendingLogoFile()) {
      revokeImagePreviewUrl(this.logoPreviewUrl());
      this.logoPreviewUrl.set(resolveApiAssetUrl(restaurant.logoUrl ?? null));
    }

    if (!this.pendingCoverFile()) {
      revokeImagePreviewUrl(this.coverPreviewUrl());
      this.coverPreviewUrl.set(resolveApiAssetUrl(restaurant.coverImageUrl ?? null));
    }

    if (restaurant.accentColor) {
      this.form.patchValue({ primaryAccentColor: restaurant.accentColor });
    }
  }

  private handleImageSelection(
    event: Event,
    kind: 'logo' | 'cover',
    assign: (url: string, fileName: string) => void,
  ): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];

    if (!file) {
      input.value = '';
      return;
    }

    const validation = validateImageFile(file);
    if (!validation.valid) {
      this.notifyProfile(
        validation.reason === 'size'
          ? this.localeService.uiText('profileImageTooLarge')
          : this.localeService.uiText('profileUnsupportedImageType'),
        'error',
      );
      input.value = '';
      return;
    }

    const previewUrl = createImagePreviewUrl(file);
    if (!previewUrl) {
      this.notifyProfile(this.localeService.uiText('profileUnsupportedImageType'), 'error');
      input.value = '';
      return;
    }

    if (kind === 'logo') {
      this.pendingLogoFile.set(file);
      this.uploadedLogoMedia.set(null);
    } else {
      this.pendingCoverFile.set(file);
      this.uploadedCoverMedia.set(null);
    }

    assign(previewUrl, file.name);
    input.value = '';
  }
}

declare const ngDevMode: boolean | undefined;
