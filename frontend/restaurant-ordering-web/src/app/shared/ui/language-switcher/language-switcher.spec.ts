import { vi } from 'vitest';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router } from '@angular/router';
import { API_BASE_URL } from '../../../core/config/api-config';
import { LocaleService } from '../../../core/localization/locale';
import { LanguageSwitcher } from './language-switcher';

const RESTAURANT_ID = 'aaaaaaaa-1111-1111-1111-111111111111';

const LOCALE_SETTINGS = {
  defaultLocale: 'ar',
  translationMode: 'ManualOnly',
  supportedLocales: [
    { code: 'ar', isEnabled: true, sortOrder: 1 },
    { code: 'en', isEnabled: true, sortOrder: 2 },
    { code: 'de', isEnabled: true, sortOrder: 3 },
  ],
  availableLocales: [
    { code: 'ar', displayName: 'Arabic', nativeName: 'العربية', direction: 'rtl' },
    { code: 'en', displayName: 'English', nativeName: 'English', direction: 'ltr' },
    { code: 'de', displayName: 'German', nativeName: 'Deutsch', direction: 'ltr' },
  ],
  canManageLocales: true,
};

function openMenu(fixture: ComponentFixture<LanguageSwitcher>) {
  const root: HTMLElement = fixture.nativeElement;
  const trigger = root.querySelector<HTMLButtonElement>('button[aria-haspopup="listbox"]')!;
  expect(trigger.getAttribute('aria-expanded')).toBe('false');
  trigger.click();
  fixture.detectChanges();
  expect(trigger.getAttribute('aria-expanded')).toBe('true');
  return { trigger, menu: root.querySelector<HTMLElement>('[role="listbox"]')! };
}

function chooseLanguage(fixture: ComponentFixture<LanguageSwitcher>, code: string) {
  const { trigger, menu } = openMenu(fixture);
  menu.querySelector<HTMLButtonElement>(`[data-testid="language-switcher-${code}"]`)!.click();
  fixture.detectChanges();
  expect(trigger.getAttribute('aria-expanded')).toBe('false');
  expect(menu.isConnected).toBe(false);
  return trigger;
}

describe('LanguageSwitcher', () => {
  let fixture: ComponentFixture<LanguageSwitcher>;
  let httpMock: HttpTestingController;
  let localeService: LocaleService;
  let navigate: ReturnType<typeof vi.fn>;

  beforeEach(async () => {
    navigate = vi.fn().mockResolvedValue(true);

    await TestBed.configureTestingModule({
      imports: [LanguageSwitcher],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: Router,
          useValue: { navigate },
        },
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: { queryParamMap: { get: () => 'ar' } },
          },
        },
      ],
    }).compileComponents();

    localeService = TestBed.inject(LocaleService);
    localeService.setLocale('en');
    localeService.selectContentLocale('ar', { persist: false });

    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(LanguageSwitcher);
    fixture.componentRef.setInput('restaurantId', RESTAURANT_ID);
    fixture.detectChanges();

    const req = httpMock.expectOne(
      `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}/locales`,
    );
    req.flush(LOCALE_SETTINGS);
    fixture.detectChanges();
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('shows the chosen language on the trigger and marks it selected on reopening', () => {
    const trigger = chooseLanguage(fixture, 'de');
    expect(localeService.contentLocale()).toBe('de');
    expect(trigger.textContent).toContain('Deutsch');
    const { menu } = openMenu(fixture);
    expect(menu.querySelector('[aria-selected="true"]')?.getAttribute('data-testid')).toBe(
      'language-switcher-de',
    );
  });

  it('renders option labels with native name only (no RTL/LTR in option text)', () => {
    const { menu } = openMenu(fixture);
    const german = menu.querySelector('[data-testid="language-switcher-de"] .language-switcher__option-name');
    expect(german?.textContent?.trim()).toBe('Deutsch');
  });

  it('dismisses the popup with Escape without changing the locale', () => {
    const previous = localeService.contentLocale();
    const { trigger, menu } = openMenu(fixture);
    menu.querySelector('[role="option"]')!.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }),
    );
    fixture.detectChanges();
    expect(trigger.getAttribute('aria-expanded')).toBe('false');
    expect(menu.isConnected).toBe(false);
    expect(localeService.contentLocale()).toBe(previous);
  });

  it('selecting de updates content locale without changing admin UI locale', () => {
    localeService.setLocale('en');

    chooseLanguage(fixture, 'de');

    expect(localeService.contentLocale()).toBe('de');
    expect(localeService.locale()).toBe('en');
  });

  it('selecting ar updates both content locale and admin UI locale', () => {
    localeService.setLocale('en');

    chooseLanguage(fixture, 'ar');

    expect(localeService.contentLocale()).toBe('ar');
    expect(localeService.locale()).toBe('ar');
  });

  it('updates query param when syncQueryParam is enabled', () => {
    fixture.componentRef.setInput('syncQueryParam', true);
    fixture.detectChanges();

    chooseLanguage(fixture, 'de');

    expect(navigate).toHaveBeenCalledWith([], {
      relativeTo: expect.anything(),
      queryParams: { lang: 'de' },
      queryParamsHandling: 'merge',
    });
  });

  it('falls back to ar/en when locale API fails', async () => {
    httpMock.verify();
    TestBed.resetTestingModule();

    await TestBed.configureTestingModule({
      imports: [LanguageSwitcher],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Router, useValue: { navigate: vi.fn() } },
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: { get: () => null } } } },
      ],
    }).compileComponents();

    const failedHttp = TestBed.inject(HttpTestingController);
    const failedFixture = TestBed.createComponent(LanguageSwitcher);
    failedFixture.componentRef.setInput('restaurantId', RESTAURANT_ID);
    failedFixture.detectChanges();

    const req = failedHttp.expectOne(
      `${API_BASE_URL}/api/v1/admin/restaurants/${RESTAURANT_ID}/locales`,
    );
    req.flush('Server error', { status: 500, statusText: 'Server Error' });
    failedFixture.detectChanges();

    const { menu } = openMenu(failedFixture);
    const options = Array.from(menu.querySelectorAll('[role="option"]'));
    expect(options.map((option) => option.getAttribute('data-testid'))).toEqual([
      'language-switcher-ar',
      'language-switcher-en',
    ]);

    failedHttp.verify();
  });
});
