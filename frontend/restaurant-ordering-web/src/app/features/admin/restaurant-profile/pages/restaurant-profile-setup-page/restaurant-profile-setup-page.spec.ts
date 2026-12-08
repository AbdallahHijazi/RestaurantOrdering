import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { describe, expect, it, beforeEach, afterEach, vi } from 'vitest';
import { API_BASE_URL } from '../../../../../core/config/api-config';
import { AuthService } from '../../../../../core/auth/auth.service';
import { LocaleService } from '../../../../../core/localization/locale';
import { RestaurantProfileSetupPage } from './restaurant-profile-setup-page';

const RESTAURANT_ID = 'aaaaaaaa-1111-1111-1111-111111111111';

const PREVIEW_LOCALE_SETTINGS = {
  defaultLocale: 'ar',
  translationMode: 'ManualOnly',
  supportedLocales: [
    { code: 'ar', isEnabled: true, sortOrder: 1 },
    { code: 'en', isEnabled: true, sortOrder: 2 },
  ],
  availableLocales: [
    { code: 'ar', displayName: 'Arabic', nativeName: 'العربية', direction: 'rtl' },
    { code: 'en', displayName: 'English', nativeName: 'English', direction: 'ltr' },
  ],
  canManageLocales: true,
};

const PROFILE_CONTROL_NAMES = [
  'profileContent',
  'nameAr',
  'nameEn',
  'descriptionAr',
  'descriptionEn',
  'slug',
  'primaryAccentColor',
  'countryCode',
  'defaultLocale',
  'supportedLocales',
  'phoneCountryCode',
  'phoneNumber',
  'whatsAppNumber',
  'email',
  'city',
  'addressAr',
  'addressEn',
] as const;

describe('RestaurantProfileSetupPage', () => {
  let fixture: ComponentFixture<RestaurantProfileSetupPage>;
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [RestaurantProfileSetupPage],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: AuthService,
          useValue: { restaurantId: () => RESTAURANT_ID },
        },
      ],
    }).compileComponents();

    TestBed.inject(LocaleService).setLocale('en');
    try {
      localStorage.removeItem('restaurant-ordering.content-locale');
    } catch {
      // ignore
    }
    TestBed.inject(LocaleService).selectContentLocale('ar', { persist: false });
    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(RestaurantProfileSetupPage);
    fixture.detectChanges();
  });

  afterEach(() => {
    flushPendingPreviewLocaleSettings();
    httpMock.verify();
    TestBed.resetTestingModule();
  });

  function flushLoadedSettings(menuDto?: Record<string, unknown>): void {
    const restaurantReq = httpMock.expectOne(
      `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}`,
    );
    restaurantReq.flush({
      id: RESTAURANT_ID,
      ownerId: 'o',
      slug: 'restaurant-a',
      nameAr: 'مطعم',
      nameEn: 'Restaurant',
      descriptionAr: 'وصف عربي',
      descriptionEn: 'English description',
      addressAr: 'الرياض',
      addressEn: 'Riyadh',
      phoneNumber: '+966500000000',
      isActive: true,
    });

    const settingsReq = httpMock.expectOne(
      `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}/settings`,
    );
    settingsReq.flush({
      id: 's',
      restaurantId: RESTAURANT_ID,
      currencyCode: 'SAR',
      timeZone: 'Asia/Riyadh',
      taxRate: 15,
      deliveryFee: 12,
      minimumOrderAmount: 25,
      isDeliveryEnabled: true,
      isPickupEnabled: false,
      workingHoursJson: '{"sat":"10-22"}',
    });

    flushPendingPreviewLocaleSettings();

    const menuReq = expectPreviewMenuRequest();
    menuReq.flush(
      menuDto ?? {
        id: RESTAURANT_ID,
        slug: 'restaurant-a',
        nameAr: 'مطعم',
        nameEn: 'Restaurant',
        phoneNumber: '+966500000000',
        categories: [],
      },
    );

    flushPendingPreviewLocaleSettings();

    fixture.detectChanges();
  }

  function flushPendingPreviewLocaleSettings(): void {
    const localeRequests = httpMock.match(
      `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}/locales`,
    );
    for (const req of localeRequests) {
      if (!req.cancelled) {
        req.flush(PREVIEW_LOCALE_SETTINGS);
      }
    }
  }

  function expectPreviewMenuRequest(expectedLang = TestBed.inject(LocaleService).contentLocale()) {
    fixture.detectChanges();

    return httpMock.expectOne(
      (req) =>
        req.url === `${API_BASE_URL}/api/v1/public/restaurants/restaurant-a/menu` &&
        req.params.get('lang') === expectedLang,
    );
  }

  function selectTab(tab: string): void {
    (
      fixture.nativeElement.querySelector(`[data-testid="profile-tab-${tab}"]`) as HTMLButtonElement
    ).click();
    fixture.detectChanges();
  }

  it('keeps all existing profile form controls', () => {
    flushLoadedSettings();
    for (const name of PROFILE_CONTROL_NAMES) {
      expect(fixture.componentInstance.form.controls[name]).toBeTruthy();
    }
  });

  it('loads settings into the form from GET', () => {
    flushLoadedSettings();
    expect(fixture.componentInstance.form.controls.taxRate.value).toBe(15);
    expect(fixture.componentInstance.form.controls.deliveryFee.value).toBe(12);
    expect(fixture.componentInstance.form.controls.minimumOrderAmount.value).toBe(25);
    expect(fixture.componentInstance.form.controls.isPickupEnabled.value).toBe(false);
  });

  it('shows profile console tabs without page header actions', () => {
    flushLoadedSettings();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-workspace-header"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-console-tabs"]')).toBeTruthy();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-tab-identity"]')).toBeTruthy();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-tab-localization"]')).toBeTruthy();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-tab-languages"]')).toBeTruthy();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-tab-contact"]')).toBeTruthy();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-tab-delivery"]')).toBeTruthy();
  });

  it('switches tab panels and updates aria-selected', () => {
    flushLoadedSettings();
    selectTab('delivery');
    const deliveryTab = fixture.nativeElement.querySelector(
      '[data-testid="profile-tab-delivery"]',
    ) as HTMLButtonElement;
    expect(deliveryTab.getAttribute('aria-selected')).toBe('true');
    expect(fixture.nativeElement.querySelector('[data-testid="profile-delivery-settings"]')).toBeTruthy();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-tabpanel-identity"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-tabpanel-localization"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-tabpanel-contact"]')).toBeNull();
  });

  it('shows identity panel by default and hides other panels', () => {
    flushLoadedSettings();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-tabpanel-identity"]')).toBeTruthy();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-tabpanel-localization"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-tabpanel-contact"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-delivery-settings"]')).toBeNull();
  });

  it('shows localization panel only when localization tab is selected', () => {
    flushLoadedSettings();
    selectTab('localization');
    expect(fixture.nativeElement.querySelector('[data-testid="profile-tabpanel-localization"]')).toBeTruthy();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-tabpanel-identity"]')).toBeNull();
  });

  it('shows contact panel only when contact tab is selected', () => {
    flushLoadedSettings();
    selectTab('contact');
    expect(fixture.nativeElement.querySelector('[data-testid="profile-tabpanel-contact"]')).toBeTruthy();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-tabpanel-identity"]')).toBeNull();
  });

  it('shows delivery settings toggles inside delivery tab', () => {
    flushLoadedSettings();
    selectTab('delivery');
    const section = fixture.nativeElement.querySelector(
      '[data-testid="profile-delivery-settings"]',
    ) as HTMLElement;
    expect(section).toBeTruthy();
    expect(section.textContent).toContain('Enable pickup');
  });

  it('shows preview studio with live preview component', () => {
    flushLoadedSettings();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-preview-studio"]')).toBeTruthy();
    expect(fixture.nativeElement.querySelector('app-restaurant-live-preview')).toBeTruthy();
  });

  it('shows preview sync status in preview studio', () => {
    flushLoadedSettings();
    expect(fixture.nativeElement.textContent).toContain('Live sync');
    expect(fixture.nativeElement.querySelector('[data-testid="live-preview-sync-status"]')).toBeTruthy();
    expect(fixture.nativeElement.querySelector('[data-testid="live-preview-refresh"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('[data-testid="live-preview-full"]')).toBeTruthy();
  });

  it('keeps preview locale when admin interface locale changes', () => {
    flushLoadedSettings({
      id: RESTAURANT_ID,
      slug: 'restaurant-a',
      nameAr: 'مطعم',
      nameEn: 'Restaurant',
      phoneNumber: '+966500000000',
      categories: [
        {
          id: 'cat-real',
          nameAr: 'تصنيف فعلي',
          nameEn: 'Real Category',
          displayOrder: 0,
          items: [
            {
              id: 'item-real',
              categoryId: 'cat-real',
              nameAr: 'وجبة فعلية',
              nameEn: 'Real Dish',
              price: 42,
              displayOrder: 0,
            },
          ],
        },
      ],
    });
    expect(fixture.nativeElement.textContent).toContain('وجبة فعلية');

    TestBed.inject(LocaleService).setLocale('ar');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('وجبة فعلية');
    expect(document.documentElement.dir).toBe('rtl');
  });

  it('marks unsaved changes when profile form is dirty', () => {
    flushLoadedSettings();
    fixture.componentInstance.form.controls.profileContent.controls.name.setValue('Updated name');
    fixture.componentInstance.form.markAsDirty();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Unsaved changes');
  });

  it('renders publish in the sticky action bar and keeps it disabled', () => {
    flushLoadedSettings();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-console-subheader"]')).toBeTruthy();
    const publishButton = fixture.nativeElement.querySelector(
      '[data-testid="profile-publish-live"]',
    ) as HTMLButtonElement;
    expect(publishButton.disabled).toBe(true);
    expect(publishButton.getAttribute('aria-disabled')).toBe('true');
    expect(fixture.nativeElement.querySelector('[data-testid="profile-publish-hint"]')).toBeTruthy();
  });

  it('does not send HTTP when disabled publish is clicked', () => {
    flushLoadedSettings();
    const publishButton = fixture.nativeElement.querySelector(
      '[data-testid="profile-publish-live"]',
    ) as HTMLButtonElement;
    publishButton.click();
    httpMock.expectNone(`${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}/publish`);
  });

  it('rejects negative delivery fee', () => {
    flushLoadedSettings();
    selectTab('delivery');
    fixture.componentInstance.form.controls.deliveryFee.setValue(-1);
    fixture.componentInstance.form.markAllAsTouched();
    fixture.detectChanges();
    expect(fixture.componentInstance.form.controls.deliveryFee.invalid).toBe(true);
  });

  it('rejects tax rate above 100', () => {
    flushLoadedSettings();
    selectTab('delivery');
    fixture.componentInstance.form.controls.taxRate.setValue(101);
    fixture.componentInstance.form.markAllAsTouched();
    expect(fixture.componentInstance.form.controls.taxRate.invalid).toBe(true);
  });

  it('rejects invalid currency code', () => {
    flushLoadedSettings();
    selectTab('delivery');
    fixture.componentInstance.form.controls.currencyCode.setValue('SA');
    fixture.componentInstance.form.markAllAsTouched();
    expect(fixture.componentInstance.form.controls.currencyCode.invalid).toBe(true);
  });

  it('blocks save when pickup and delivery are both disabled', () => {
    flushLoadedSettings();
    selectTab('delivery');
    fixture.componentInstance.form.patchValue({
      isPickupEnabled: false,
      isDeliveryEnabled: false,
    });
    fixture.componentInstance.form.markAllAsTouched();
    fixture.detectChanges();
    expect(fixture.componentInstance.form.invalid).toBe(true);
    expect(fixture.nativeElement.textContent).toContain(
      'At least one ordering method must be enabled',
    );
  });

  it('shows settings load error and retry without using defaults', () => {
    const restaurantReq = httpMock.expectOne(
      `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}`,
    );
    restaurantReq.flush({
      id: RESTAURANT_ID,
      ownerId: 'o',
      slug: 'restaurant-a',
      nameAr: 'مطعم',
      phoneNumber: '+966500000000',
      isActive: true,
    });

    const settingsReq = httpMock.expectOne(
      `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}/settings`,
    );
    settingsReq.flush('error', { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Could not load restaurant settings');
    selectTab('delivery');
    const settingsSaveButton = fixture.nativeElement.querySelector(
      '[data-testid="profile-save-ordering-settings"]',
    ) as HTMLButtonElement;
    expect(settingsSaveButton.disabled).toBe(true);
  });

  it('saves restaurant profile independently from ordering settings', () => {
    flushLoadedSettings();
    fixture.componentInstance.form.controls.profileContent.controls.name.setValue('مطعم محدث');
    fixture.componentInstance.form.markAsDirty();
    (
      fixture.nativeElement.querySelector(
        '[data-testid="profile-save-identity"]',
      ) as HTMLButtonElement
    ).click();
    fixture.detectChanges();

    const profileContentReq = httpMock.expectOne(
      `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}/catalog/profile-content`,
    );
    expect(profileContentReq.request.method).toBe('PUT');
    expect(profileContentReq.request.body).toMatchObject({
      name: 'مطعم محدث',
      description: 'وصف عربي',
      address: 'الرياض',
      profile: { slug: 'restaurant-a', phoneNumber: '+966500000000' },
    });
    expect(profileContentReq.request.body).not.toHaveProperty('nameAr');
    expect(profileContentReq.request.body).not.toHaveProperty('nameEn');
    profileContentReq.flush({
      id: RESTAURANT_ID,
      ownerId: 'o',
      slug: 'restaurant-a',
      nameAr: 'مطعم محدث',
      phoneNumber: '+966500000000',
      isActive: true,
    });
    fixture.detectChanges();

    httpMock.expectNone(req => req.method === 'PUT' && req.url.endsWith('/'+RESTAURANT_ID));

    const reloadRestaurantReq = httpMock.expectOne(
      `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}`,
    );
    reloadRestaurantReq.flush({
      id: RESTAURANT_ID,
      ownerId: 'o',
      slug: 'restaurant-a',
      nameAr: 'مطعم محدث',
      phoneNumber: '+966500000000',
      isActive: true,
    });

    const reloadSettingsReq = httpMock.expectOne(
      `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}/settings`,
    );
    reloadSettingsReq.flush({
      id: 's',
      restaurantId: RESTAURANT_ID,
      currencyCode: 'SAR',
      timeZone: 'Asia/Riyadh',
      taxRate: 15,
      deliveryFee: 12,
      minimumOrderAmount: 25,
      isDeliveryEnabled: true,
      isPickupEnabled: false,
      workingHoursJson: '{"sat":"10-22"}',
    });

    flushPendingPreviewLocaleSettings();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Restaurant profile saved successfully');
    httpMock.expectNone(
      `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}/settings`,
    );
  });

  it('shows profile save button in identity panel', () => {
    flushLoadedSettings();
    const saveButton = fixture.nativeElement.querySelector('[data-testid="profile-save-identity"]');
    expect(saveButton).toBeTruthy();
    // icon-only (UX-008): the action name lives in the localized aria-label / tooltip
    expect(saveButton?.getAttribute('aria-label')).toContain('Save identity changes');
    expect(saveButton?.querySelector('svg')).toBeTruthy();
  });

  it('saves ordering settings independently from restaurant profile', () => {
    flushLoadedSettings();
    selectTab('delivery');
    fixture.componentInstance.form.controls.taxRate.setValue(9);
    (
      fixture.nativeElement.querySelector(
        '[data-testid="profile-save-ordering-settings"]',
      ) as HTMLButtonElement
    ).click();
    fixture.detectChanges();

    const settingsReq = httpMock.expectOne(
      `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}/settings`,
    );
    expect(settingsReq.request.method).toBe('PUT');
    expect(settingsReq.request.body.taxRate).toBe(9);
    settingsReq.flush({
      id: 's',
      restaurantId: RESTAURANT_ID,
      currencyCode: 'SAR',
      timeZone: 'Asia/Riyadh',
      taxRate: 9,
      deliveryFee: 12,
      minimumOrderAmount: 25,
      isDeliveryEnabled: true,
      isPickupEnabled: false,
      workingHoursJson: '{"sat":"10-22"}',
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain(
      'Delivery and ordering settings saved successfully',
    );
    httpMock.expectNone(`${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}`);
  });

  it('uses RTL labels in Arabic locale', () => {
    flushLoadedSettings();
    TestBed.inject(LocaleService).setLocale('ar');
    fixture.detectChanges();
    expect(document.documentElement.dir).toBe('rtl');
    selectTab('delivery');
    expect(
      fixture.nativeElement.querySelector('[data-testid="profile-save-ordering-settings"]')?.getAttribute('aria-label'),
    ).toContain('إعدادات التوصيل والطلبات');
  });

  it('supports keyboard tab navigation with Home and End', () => {
    flushLoadedSettings();
    const contactTab = fixture.nativeElement.querySelector(
      '[data-testid="profile-tab-contact"]',
    ) as HTMLButtonElement;
    contactTab.focus();
    contactTab.dispatchEvent(new KeyboardEvent('keydown', { key: 'Home', bubbles: true }));
    fixture.detectChanges();
    expect(
      (
        fixture.nativeElement.querySelector('[data-testid="profile-tab-identity"]') as HTMLButtonElement
      ).getAttribute('aria-selected'),
    ).toBe('true');

    contactTab.dispatchEvent(new KeyboardEvent('keydown', { key: 'End', bubbles: true }));
    fixture.detectChanges();
    expect(
      (
        fixture.nativeElement.querySelector('[data-testid="profile-tab-delivery"]') as HTMLButtonElement
      ).getAttribute('aria-selected'),
    ).toBe('true');
  });

  function flushLocaleSettingsRequest(): void {
    const localeReq = httpMock.match(
      `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}/locales`,
    );
    if (localeReq.length > 0) {
      localeReq[0]?.flush({
        defaultLocale: 'ar',
        translationMode: 'ManualOnly',
        supportedLocales: [{ code: 'ar', isEnabled: true, sortOrder: 1 }],
        availableLocales: [
          { code: 'ar', displayName: 'Arabic', nativeName: 'العربية', direction: 'rtl' },
        ],
        canManageLocales: true,
      });
      fixture.detectChanges();
    }
  }

  it('supports keyboard tab navigation with ArrowLeft and ArrowRight', () => {
    flushLoadedSettings();
    selectTab('localization');
    const localizationTab = fixture.nativeElement.querySelector(
      '[data-testid="profile-tab-localization"]',
    ) as HTMLButtonElement;
    localizationTab.focus();
    localizationTab.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }));
    fixture.detectChanges();
    flushLocaleSettingsRequest();
    expect(
      (
        fixture.nativeElement.querySelector('[data-testid="profile-tab-languages"]') as HTMLButtonElement
      ).getAttribute('aria-selected'),
    ).toBe('true');

    localizationTab.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowLeft', bubbles: true }));
    fixture.detectChanges();
    expect(
      (
        fixture.nativeElement.querySelector('[data-testid="profile-tab-identity"]') as HTMLButtonElement
      ).getAttribute('aria-selected'),
    ).toBe('true');
  });

  it('reverses ArrowLeft and ArrowRight tab navigation in RTL', () => {
    flushLoadedSettings();
    TestBed.inject(LocaleService).setLocale('ar');
    fixture.detectChanges();
    selectTab('localization');
    const localizationTab = fixture.nativeElement.querySelector(
      '[data-testid="profile-tab-localization"]',
    ) as HTMLButtonElement;
    localizationTab.focus();
    localizationTab.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }));
    fixture.detectChanges();
    expect(
      (
        fixture.nativeElement.querySelector('[data-testid="profile-tab-identity"]') as HTMLButtonElement
      ).getAttribute('aria-selected'),
    ).toBe('true');

    localizationTab.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowLeft', bubbles: true }));
    fixture.detectChanges();
    flushLocaleSettingsRequest();
    expect(
      (
        fixture.nativeElement.querySelector('[data-testid="profile-tab-languages"]') as HTMLButtonElement
      ).getAttribute('aria-selected'),
    ).toBe('true');
  });

  it('exposes editor and preview studio regions for desktop layout', () => {
    flushLoadedSettings();
    expect(fixture.nativeElement.querySelector('.profile-console__workspace')).toBeTruthy();
    expect(fixture.nativeElement.querySelector('[data-testid="profile-preview-studio"]')).toBeTruthy();
    expect(fixture.nativeElement.querySelector('.profile-console__editor')).toBeTruthy();
    const previewStudio = fixture.nativeElement.querySelector(
      '[data-testid="profile-preview-studio"]',
    ) as HTMLElement;
    expect(previewStudio.classList.contains('profile-console__preview-studio')).toBe(true);
    expect(fixture.nativeElement.querySelector('[data-testid="profile-console-main"]')).toBeTruthy();
  });

  it('keeps the public slug LTR and does not render accent-color editing', () => {
    flushLoadedSettings();
    TestBed.inject(LocaleService).setLocale('ar');
    fixture.detectChanges();
    const slugInput = fixture.nativeElement.querySelector('[formcontrolname="slug"]') as HTMLElement;
    expect(slugInput.closest('[dir="ltr"]')).toBeTruthy();
    expect(fixture.nativeElement.querySelector('[formcontrolname="primaryAccentColor"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('input[type="color"]')).toBeNull();
  });

  it('builds the public menu URL from the current origin and loaded slug', () => {
    flushLoadedSettings();
    const slugInput = fixture.nativeElement.querySelector(
      '[data-testid="profile-public-url"]',
    ) as HTMLInputElement;
    const prefix = fixture.nativeElement.querySelector('.profile-console__slug-prefix') as HTMLElement;
    expect(prefix.textContent?.trim()).toBe(`${window.location.origin}/r/`);
    expect(slugInput.value).toBe('restaurant-a');
  });

  it('copies the database-driven public menu URL', async () => {
    flushLoadedSettings();
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', {
      configurable: true,
      value: { writeText },
    });

    const copyButton = fixture.nativeElement.querySelector(
      '.profile-console__copy-button',
    ) as HTMLButtonElement;
    copyButton.click();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(writeText).toHaveBeenCalledWith(`${window.location.origin}/r/restaurant-a/menu`);
    expect(fixture.nativeElement.textContent).toContain('Restaurant link copied');
  });

  it('cancels unsaved identity changes using the loaded profile snapshot', () => {
    flushLoadedSettings();
    fixture.componentInstance.form.controls.profileContent.controls.name.setValue('Updated name');
    fixture.componentInstance.form.markAsDirty();
    fixture.detectChanges();

    const cancelButton = fixture.nativeElement.querySelector(
      '[data-testid="profile-cancel-identity"]',
    ) as HTMLButtonElement;
    expect(cancelButton.disabled).toBe(false);
    cancelButton.click();
    fixture.detectChanges();

    expect(fixture.componentInstance.form.controls.profileContent.controls.name.value).toBe('مطعم');
    expect(fixture.componentInstance.form.pristine).toBe(true);
    expect(fixture.nativeElement.textContent).toContain('Unsaved changes were reverted');
  });

  // ───────────────────────── BUG-006: profile fields are really persisted ─────────────────────────

  const RESTAURANT_URL = `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}`;
  const SETTINGS_URL = `${RESTAURANT_URL}/settings`;
  const SETTINGS_DTO = {
    id: 's',
    restaurantId: RESTAURANT_ID,
    currencyCode: 'SAR',
    timeZone: 'Asia/Riyadh',
    taxRate: 15,
    deliveryFee: 12,
    minimumOrderAmount: 25,
    isDeliveryEnabled: true,
    isPickupEnabled: false,
    workingHoursJson: '{"sat":"10-22"}',
  };
  const SAVED_RESTAURANT = {
    id: RESTAURANT_ID,
    ownerId: 'o',
    slug: 'restaurant-a',
    nameAr: 'مطعم',
    phoneNumber: '+966500000000',
    countryCode: 'JO',
    phoneCountryCode: '+962',
    email: 'info@example.test',
    city: 'Amman',
    isActive: true,
  };

  function clickSave(testId: string): void {
    (fixture.nativeElement.querySelector(`[data-testid="${testId}"]`) as HTMLButtonElement).click();
    fixture.detectChanges();
  }

  function flushProfilePut(): { restaurantPutBody: Record<string, unknown> } {
    const put = httpMock.expectOne(`${RESTAURANT_URL}/catalog/profile-content`);
    const restaurantPutBody = put.request.body.profile as Record<string, unknown>;
    put.flush({ ...SAVED_RESTAURANT });
    fixture.detectChanges();
    httpMock.expectNone((req) => req.url === RESTAURANT_URL && req.method === 'PUT');
    return { restaurantPutBody };
  }

  function flushReload(restaurant: Record<string, unknown> = SAVED_RESTAURANT, settings = SETTINGS_DTO): void {
    httpMock.expectOne((req) => req.url === RESTAURANT_URL && req.method === 'GET').flush(restaurant);
    httpMock.expectOne((req) => req.url === SETTINGS_URL && req.method === 'GET').flush(settings);
    flushPendingPreviewLocaleSettings();
    fixture.detectChanges();
  }

  it('sends country, phone code, email and city with the restaurant save and shows what the server stored (BUG-006)', () => {
    flushLoadedSettings();
    const controls = fixture.componentInstance.form.controls;
    controls.countryCode.setValue('jo');
    controls.phoneCountryCode.setValue('+962');
    controls.email.setValue('info@example.test');
    controls.city.setValue('Amman');
    fixture.componentInstance.form.markAsDirty();

    clickSave('profile-save-identity');
    const { restaurantPutBody } = flushProfilePut();

    expect(restaurantPutBody).toMatchObject({
      countryCode: 'JO',
      phoneCountryCode: '+962',
      email: 'info@example.test',
      city: 'Amman',
    });

    // reload returns the persisted values — the form shows exactly them
    flushReload({ ...SAVED_RESTAURANT, countryCode: 'JO', city: 'Amman' });
    expect(controls.countryCode.value).toBe('JO');
    expect(controls.phoneCountryCode.value).toBe('+962');
    expect(controls.email.value).toBe('info@example.test');
    expect(controls.city.value).toBe('Amman');
  });

  it('sends an empty string (not null) so a cleared email or city is really cleared (BUG-006)', () => {
    flushLoadedSettings();
    const controls = fixture.componentInstance.form.controls;
    controls.email.setValue('');
    controls.city.setValue('');
    fixture.componentInstance.form.markAsDirty();

    selectTab('contact');
    clickSave('profile-save-contact');
    const { restaurantPutBody } = flushProfilePut();

    expect(restaurantPutBody['email']).toBe('');
    expect(restaurantPutBody['city']).toBe('');
    flushReload({ ...SAVED_RESTAURANT, email: null, city: null });
    expect(controls.email.value).toBe('');
  });

  it('localization save also persists a changed time zone without touching other settings (BUG-006)', () => {
    flushLoadedSettings();
    selectTab('localization');
    const controls = fixture.componentInstance.form.controls;
    controls.timeZone.setValue('Asia/Amman');
    controls.taxRate.setValue(99); // unsaved edit from another tab: must NOT be written
    fixture.componentInstance.form.markAsDirty();

    clickSave('profile-save-localization');
    flushProfilePut();

    httpMock.expectOne((req) => req.url === SETTINGS_URL && req.method === 'GET').flush(SETTINGS_DTO);
    const put = httpMock.expectOne((req) => req.url === SETTINGS_URL && req.method === 'PUT');
    expect(put.request.body.timeZone).toBe('Asia/Amman');
    expect(put.request.body.taxRate).toBe(15);
    expect(put.request.body.deliveryFee).toBe(12);
    expect(put.request.body.currencyCode).toBe('SAR');
    expect(put.request.body.workingHoursJson).toBe('{"sat":"10-22"}');
    put.flush({ ...SETTINGS_DTO, timeZone: 'Asia/Amman' });
    fixture.detectChanges();

    flushReload(SAVED_RESTAURANT, { ...SETTINGS_DTO, timeZone: 'Asia/Amman' });
    expect(controls.timeZone.value).toBe('Asia/Amman');
    expect(fixture.componentInstance['profileSaveNotice']()).toContain(
      'Restaurant profile saved successfully',
    );
  });

  it('localization save does not write settings when the time zone is unchanged (BUG-006)', () => {
    flushLoadedSettings();
    selectTab('localization');

    clickSave('profile-save-localization');
    flushProfilePut();

    httpMock.expectOne((req) => req.url === SETTINGS_URL && req.method === 'GET').flush(SETTINGS_DTO);
    httpMock.expectNone((req) => req.url === SETTINGS_URL && req.method === 'PUT');
    flushReload();
  });

  it('tells the user when the time zone itself could not be saved instead of failing silently (BUG-006)', () => {
    flushLoadedSettings();
    selectTab('localization');
    fixture.componentInstance.form.controls.timeZone.setValue('Mars/Olympus');

    clickSave('profile-save-localization');
    flushProfilePut();

    httpMock.expectOne((req) => req.url === SETTINGS_URL && req.method === 'GET').flush(SETTINGS_DTO);
    httpMock
      .expectOne((req) => req.url === SETTINGS_URL && req.method === 'PUT')
      .flush({ title: 'invalid' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();

    expect(fixture.componentInstance['profileSaveNotice']()).toContain('Profile content and contact details were saved');
    expect(fixture.componentInstance['profileSaveNotice']()).not.toContain(
      'Restaurant profile saved successfully',
    );
  });

  it('shows a partial-save warning when linking media fails after the profile was saved', () => {
    flushLoadedSettings();
    fixture.componentInstance['pendingLogoFile'].set(new File(['png'], 'logo.png', { type: 'image/png' }));
    clickSave('profile-save-identity');

    httpMock.expectOne({ url: `${RESTAURANT_URL}/media`, method: 'POST' }).flush({ id: 'new-logo' });
    flushProfilePut();
    const link = httpMock.expectOne({ url: `${RESTAURANT_URL}/logo`, method: 'PUT' });
    expect(link.request.body).toEqual({ mediaFileId: 'new-logo' });
    link.flush({ title: 'Could not link logo' }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();

    expect(fixture.componentInstance['profileSaveNotice']()).toContain(
      'Profile content and contact details were saved',
    );
  });

  it('identity save stays independent from ordering settings (no settings request)', () => {
    flushLoadedSettings();

    clickSave('profile-save-identity');
    flushProfilePut();

    httpMock.expectNone((req) => req.url === SETTINGS_URL && req.method === 'PUT');
    flushReload();
  });
  it('shows every page-level notice as ONE shared floating toast, with tone, and no inline banner', () => {
    flushLoadedSettings();
    const page = fixture.componentInstance as unknown as {
      notifyProfile(message: string, tone: 'success' | 'error' | 'warning'): void;
      notifyLink(message: string, tone: 'success' | 'error' | 'warning'): void;
      notifySettings(message: string, tone: 'success' | 'error' | 'warning'): void;
    };

    page.notifyProfile('Saved', 'success');
    page.notifySettings('Settings error', 'error');
    page.notifyLink('Copied', 'success');
    fixture.detectChanges();

    // Three notices at once -> still a single pill (profile > settings > link), never overlapping ones.
    const pills = fixture.nativeElement.querySelectorAll('app-floating-notification-pill');
    expect(pills).toHaveLength(1);
    expect(pills[0].textContent).toContain('Saved');
    expect(pills[0].querySelector('.floating-notification-pill--error')).toBeNull();
    expect(fixture.nativeElement.querySelector('.profile-console__notice, .profile-console__copy-notice')).toBeNull();

    // Manual dismissal reveals the next pending notice.
    pills[0].querySelector('.floating-notification-pill__close').click();
    fixture.detectChanges();
    const next = fixture.nativeElement.querySelector('app-floating-notification-pill');
    expect(next.textContent).toContain('Settings error');
    expect(next.querySelector('.floating-notification-pill--error')).toBeTruthy();
  });

});

describe('RestaurantProfileSetupPage primary-locale identity (7A.19.1)', () => {
  let fixture: ComponentFixture<RestaurantProfileSetupPage>;
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [RestaurantProfileSetupPage],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: AuthService,
          useValue: { restaurantId: () => RESTAURANT_ID },
        },
      ],
    }).compileComponents();

    TestBed.inject(LocaleService).setLocale('en');
    try {
      localStorage.removeItem('restaurant-ordering.content-locale');
    } catch {
      // ignore
    }
    TestBed.inject(LocaleService).selectContentLocale('ar', { persist: false });
    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(RestaurantProfileSetupPage);
    fixture.detectChanges();
  });

  afterEach(() => {
    flushPendingPreviewLocaleSettings(httpMock);
    httpMock.verify();
    TestBed.resetTestingModule();
  });

  function flushPendingPreviewLocaleSettings(controller = httpMock): void {
    const localeRequests = controller.match(
      `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}/locales`,
    );
    for (const req of localeRequests) {
      if (!req.cancelled) {
        req.flush(PREVIEW_LOCALE_SETTINGS);
      }
    }
  }

  function expectPreviewMenuRequest(expectedLang = TestBed.inject(LocaleService).contentLocale()) {
    fixture.detectChanges();

    return httpMock.expectOne(
      (req) =>
        req.url === `${API_BASE_URL}/api/v1/public/restaurants/restaurant-a/menu` &&
        req.params.get('lang') === expectedLang,
    );
  }

  function flushWithLocaleSettings(
    localeSettings: typeof PREVIEW_LOCALE_SETTINGS,
    restaurantOverrides: Record<string, unknown> = {},
  ): void {
    const restaurantReq = httpMock.expectOne(
      `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}`,
    );
    restaurantReq.flush({
      id: RESTAURANT_ID,
      ownerId: 'o',
      slug: 'restaurant-a',
      nameAr: 'مطعم',
      nameEn: 'Restaurant',
      descriptionAr: 'وصف عربي',
      descriptionEn: 'English description',
      addressAr: 'الرياض',
      addressEn: 'Riyadh',
      phoneNumber: '+966500000000',
      isActive: true,
      ...restaurantOverrides,
    });

    const settingsReq = httpMock.expectOne(
      `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}/settings`,
    );
    settingsReq.flush({
      id: 's',
      restaurantId: RESTAURANT_ID,
      currencyCode: 'SAR',
      timeZone: 'Asia/Riyadh',
      taxRate: 15,
      deliveryFee: 12,
      minimumOrderAmount: 25,
      isDeliveryEnabled: true,
      isPickupEnabled: false,
      workingHoursJson: '{"sat":"10-22"}',
    });

    const localeRequests = httpMock.match(
      `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}/locales`,
    );
    for (const req of localeRequests) {
      req.flush(localeSettings);
    }

    const menuReq = expectPreviewMenuRequest();
    menuReq.flush({
      id: RESTAURANT_ID,
      slug: 'restaurant-a',
      nameAr: 'مطعم',
      nameEn: 'Restaurant',
      phoneNumber: '+966500000000',
      categories: [],
    });

    flushPendingPreviewLocaleSettings();
    fixture.detectChanges();
  }

  it('does not render bilingual identity field labels', () => {
    flushWithLocaleSettings(PREVIEW_LOCALE_SETTINGS);
    expect(fixture.nativeElement.textContent).not.toContain('Arabic name');
    expect(fixture.nativeElement.textContent).not.toContain('English name');
    expect(fixture.nativeElement.textContent).not.toContain('الاسم بالعربية');
    expect(fixture.nativeElement.textContent).not.toContain('الاسم بالإنجليزية');
  });

  it('renders single restaurant name field in identity tab', () => {
    flushWithLocaleSettings(PREVIEW_LOCALE_SETTINGS);
    expect(fixture.nativeElement.querySelector('[data-testid="profile-identity-name"]')).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Restaurant name');
  });

  it('shows primary language label from locale settings', () => {
    flushWithLocaleSettings(PREVIEW_LOCALE_SETTINGS);
    expect(fixture.nativeElement.querySelector('[data-testid="profile-identity-primary-language"]'))
      .toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Primary language: العربية');
  });

  it('fills profile content name from nameAr when defaultLocale is ar', () => {
    flushWithLocaleSettings(PREVIEW_LOCALE_SETTINGS);
    expect(fixture.componentInstance.form.controls.profileContent.controls.name.value).toBe('مطعم');
  });

  it('fills profile content name from nameEn when defaultLocale is en', () => {
    flushWithLocaleSettings({
      ...PREVIEW_LOCALE_SETTINGS,
      defaultLocale: 'en',
    });
    expect(fixture.componentInstance.form.controls.profileContent.controls.name.value).toBe(
      'Restaurant',
    );
  });

  it.each([
    ['ar', 'مطعم مركزي'],
    ['en', 'Canonical restaurant'],
    ['de', 'Kanonisches Restaurant'],
  ])('saves canonical %s content and contact details without a legacy request', (language, primaryName) => {
    flushWithLocaleSettings({
      ...PREVIEW_LOCALE_SETTINGS,
      defaultLocale: language,
    }, { primaryLocale: language, primaryName, primaryDescription: 'Description', primaryAddress: 'Address' });
    const controls = fixture.componentInstance.form.controls;
    expect(controls.profileContent.controls.name.value).toBe(primaryName);
    controls.email.setValue('phase-one@example.test');
    fixture.componentInstance.form.markAsDirty();
    (fixture.nativeElement.querySelector('[data-testid="profile-save-identity"]') as HTMLButtonElement).click();
    const put = httpMock.expectOne(
      `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}/catalog/profile-content`,
    );
    expect(put.request.body).toMatchObject({
      name: primaryName,
      profile: { email: 'phase-one@example.test' },
    });
    put.flush({ detail: 'Validation failed.' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();
    httpMock.expectNone(req => req.method === 'PUT' && req.url.endsWith('/'+RESTAURANT_ID));
    expect(fixture.componentInstance['profileSaveNotice']()).not.toContain('contact details were saved');
    expect(fixture.componentInstance['profileSaveNotice']()).toBeTruthy();
  });

  it('does not fill fr primary content from nameAr and shows warning', () => {
    flushWithLocaleSettings({
      ...PREVIEW_LOCALE_SETTINGS,
      defaultLocale: 'fr',
      supportedLocales: [
        { code: 'ar', isEnabled: true, sortOrder: 1 },
        { code: 'fr', isEnabled: true, sortOrder: 2 },
      ],
      availableLocales: [
        { code: 'ar', displayName: 'Arabic', nativeName: 'العربية', direction: 'rtl' },
        { code: 'fr', displayName: 'French', nativeName: 'Français', direction: 'ltr' },
      ],
    });

    expect(fixture.componentInstance.form.controls.profileContent.controls.name.value).toBe('');
    expect(fixture.componentInstance['profileContentWarning']()).toBe(true);
    expect(fixture.nativeElement.querySelector('[data-testid="profile-identity-missing-locale"]'))
      .toBeTruthy();
  });

  it('updates live preview from profile content fields', () => {
    flushWithLocaleSettings(PREVIEW_LOCALE_SETTINGS);
    fixture.componentInstance.form.controls.profileContent.patchValue({
      name: 'Preview Name',
      description: 'Preview Description',
      address: 'Preview Address',
    });
    fixture.detectChanges();
    expect(fixture.componentInstance['previewData']().primaryName).toBe('Preview Name');
    expect(fixture.componentInstance['previewData']().nameAr).toBe('Preview Name');
  });

  it('keeps legacy bilingual controls for read compatibility', () => {
    flushWithLocaleSettings(PREVIEW_LOCALE_SETTINGS);
    expect(fixture.componentInstance.form.controls.nameAr).toBeTruthy();
    expect(fixture.componentInstance.form.controls.nameEn).toBeTruthy();
    expect(fixture.componentInstance.form.controls.addressAr).toBeTruthy();
    expect(fixture.componentInstance.form.controls.addressEn).toBeTruthy();
  });

});
