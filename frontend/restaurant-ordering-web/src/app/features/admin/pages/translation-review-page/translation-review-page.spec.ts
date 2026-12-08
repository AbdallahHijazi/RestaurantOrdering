import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApplicationRoles } from '../../../../core/auth/application-roles';
import { AuthService } from '../../../../core/auth/auth.service';
import { AuthSessionService } from '../../../../core/auth/auth-session.service';
import { createTestSession } from '../../../../core/auth/test-jwt.util';
import { API_BASE_URL } from '../../../../core/config/api-config';
import { LocaleService } from '../../../../core/localization/locale';
import type { LanguagePreparation } from '../../../../core/localization/locale.types';
import type {
  TranslationManagementItem, TranslationManagementJob, TranslationReviewApiDto,
} from '../../data-access/translation-review-api.models';
import { TranslationReviewPage } from './translation-review-page';

const TENANT = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb';
const ROOT = `${API_BASE_URL}/api/v1/admin/restaurants/${TENANT}`;
const MANAGE = ROOT + '/translations/management';
const JOBS = ROOT + '/translations/jobs';
const DETAIL = ROOT + '/translations/11111111-1111-1111-1111-111111111111';
const UPDATED = '2026-06-13T10:00:00.000Z';
const AFTER_WRITE = '2026-06-13T10:00:01.000Z';
const EXCEPTION: TranslationManagementItem = {
  translationId: DETAIL.split('/').at(-1)!,
  entityType: 'MenuItem', entityId: '22222222-2222-2222-2222-222222222222',
  sourceLocale: 'he', locale: 'fr', sourceName: 'מרק', sourceDescription: 'מרק טרי', sourceAddress: null,
  attention: 'Review', publicationStatus: 'Unpublished', translatedName: 'Soupe', reasonCode: null,
  updatedAt: UPDATED, currentContentVersion: 2,
};
const PUBLICATION: TranslationManagementItem = { ...EXCEPTION, attention: 'Ready', publicationStatus: 'Current' };
const PUBLICATION_DETAIL: TranslationReviewApiDto = {
  translationId: PUBLICATION.translationId!, entityType: PUBLICATION.entityType, entityId: PUBLICATION.entityId,
  entityDisplayName: 'מרק', locale: 'fr', state: 'Published', publicationStatus: 'Current',
  managementPublicationStatus: 'Current', isJobOnly: false, canStartDraft: true, canWriteDraft: true,
  sourceLocale: 'he', sourceName: 'מרק', sourceDescription: 'מרק טרי', publishedSource: 'Machine',
  publishedName: 'Soupe', publishedDescription: 'Soupe fraîche', publishedAddress: null,
  draftStatus: null, draftSource: null, draftName: null, draftDescription: null, draftAddress: null,
  draftSourceVersion: null, currentContentVersion: 2, isStale: false, canApprove: false, canRetry: false,
  updatedAt: UPDATED,
};
const DRAFT: TranslationReviewApiDto = {
  ...PUBLICATION_DETAIL, canStartDraft: false, isProtected: true, canApprove: true,
  draftStatus: 'NeedsReview', draftSource: 'Manual', draftName: 'Potage',
  draftDescription: 'Soupe fraîche', draftSourceVersion: 2, updatedAt: AFTER_WRITE,
};
const LOCALES = {
  defaultLocale: 'he', translationMode: 'ValidatedAutoPublish', canManageLocales: true,
  supportedLocales: [{ code: 'fr', isEnabled: true, sortOrder: 1 }, { code: 'en', isEnabled: false, sortOrder: 2 }],
  availableLocales: [
    { code: 'he', nativeName: 'עברית', displayName: 'Hebrew', direction: 'rtl' },
    { code: 'fr', nativeName: 'Français', displayName: 'French', direction: 'ltr' },
    { code: 'en', nativeName: 'English', displayName: 'English', direction: 'ltr' },
  ],
};
const JOB: TranslationManagementJob = {
  id: 'failed-job', entityId: EXCEPTION.entityId, entityType: 'MenuItem', entityName: 'מרק',
  sourceLocale: 'he', targetLocale: 'fr', status: 'Failed', createdAt: UPDATED,
  claimedAt: null, completedAt: UPDATED, nextAttemptAt: null, attemptCount: 3,
  reasonCode: 'PROVIDER_FAILURE', canRetry: true,
};
const PREPARATIONS = ROOT + '/locales/preparations';
const FRENCH_ACTIVE: LanguagePreparation = {
  code: 'fr', state: 'Active', enabled: true, publiclyActive: true, sizesScanned: true,
  canActivate: false, canActivateWithFallback: false, canResume: false, lastScheduledAt: null, counts: null,
};
const ENGLISH_DISABLED: LanguagePreparation = { ...FRENCH_ACTIVE, code: 'en', state: 'Disabled', enabled: false, publiclyActive: false };
const ENGLISH_PREPARING: LanguagePreparation = {
  ...ENGLISH_DISABLED, state: 'Preparing', enabled: true, sizesScanned: false,
  counts: { total: 10, published: 1, original: 0, pending: 5, running: 1, review: 1, failed: 0, outdated: 0,
    missing: 2, safeFallback: 9 },
};

describe('TranslationReviewPage', () => {
  let fixture: ComponentFixture<TranslationReviewPage>;
  let http: HttpTestingController;
  let session: AuthSessionService;
  let previousLocale: string | null;
  let previousDirection: string;
  let previousLanguage: string;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [TranslationReviewPage],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    session = TestBed.inject(AuthSessionService);
    session.clearSession();
    session.saveSession(createTestSession(ApplicationRoles.RestaurantOwner, TENANT));
    TestBed.inject(AuthService).restoreSessionFromStorage();
    previousLocale = localStorage.getItem('restaurant-ordering.locale');
    previousDirection = document.documentElement.dir;
    previousLanguage = document.documentElement.lang;
    TestBed.inject(LocaleService).setLocale('en');
  });

  afterEach(() => {
    http.verify({ ignoreCancelled: true });
    session.clearSession();
    if (previousLocale === null) localStorage.removeItem('restaurant-ordering.locale');
    else localStorage.setItem('restaurant-ordering.locale', previousLocale);
    document.documentElement.dir = previousDirection;
    document.documentElement.lang = previousLanguage;
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  const root = () => fixture.nativeElement as HTMLElement;
  const query = <T extends Element>(selector: string) => root().querySelector<T>(selector)!;
  const contents = () => root().textContent ?? '';

  function setup(settings = LOCALES): void {
    fixture = TestBed.createComponent(TranslationReviewPage);
    fixture.detectChanges();
    const dialog = query<HTMLDialogElement>('dialog');
    Object.defineProperties(dialog, {
      showModal: { value: () => dialog.setAttribute('open', '') },
      close: { value: () => dialog.removeAttribute('open') },
    });
    http.expectOne(ROOT + '/locales').flush(settings);
  }

  function progress(rows: LanguagePreparation[] = []): void {
    http.expectOne(PREPARATIONS).flush(rows);
    fixture.detectChanges();
  }

  function list(items: TranslationManagementItem[] = [EXCEPTION], totalCount = items.length,
    permission = { canEdit: true, canApprove: true, canRetry: true }): void {
    const request = http.expectOne(req => req.url === MANAGE);
    request.flush({
      items, totalCount, page: Number(request.request.params.get('page')), pageSize: 20,
      summary: { ready: 12, review: 3, failed: 2, outdated: 1 }, permissions: permission,
    });
    fixture.detectChanges();
  }

  function button(label: string, within = root()): HTMLButtonElement {
    const found = Array.from(within.querySelectorAll('button')).find(btn => btn.textContent?.trim() === label);
    expect(found, label).toBeDefined();
    return found!;
  }

  function act(label: string, within = root()): void {
    button(label, within).click();
    fixture.detectChanges();
  }

  function edit(selector: string, value: string): void {
    const field = query<HTMLInputElement>(selector);
    field.value = value;
    field.dispatchEvent(new Event('input', { bubbles: true }));
    fixture.detectChanges();
  }

  function choose(selector: string, value: string): void {
    const field = query<HTMLSelectElement>(selector);
    field.value = value;
    field.dispatchEvent(new Event('change', { bubbles: true }));
    fixture.detectChanges();
  }

  function open(detail: TranslationReviewApiDto = PUBLICATION_DETAIL): void {
    query<HTMLButtonElement>('.result-row button').click();
    const request = http.expectOne(req => req.url === DETAIL);
    expect(request.request.params.get('includeSource')).toBe('true');
    request.flush(detail);
    fixture.detectChanges();
  }

  it('loads the default inbox and renders four server counts in the administration page', () => {
    setup();
    const request = http.expectOne(req => req.url === MANAGE && !req.params.has('search') && !req.params.has('attention'));
    request.flush({ items: [EXCEPTION], page: 1, pageSize: 20, totalCount: 1,
      summary: { ready: 12, review: 3, failed: 2, outdated: 1 }, permissions: {} });
    fixture.detectChanges();
    expect(contents()).toContain('Translation management');
    expect(Array.from(root().querySelectorAll('dd')).map(element => element.textContent)).toEqual(['12', '3', '2', '1']);
    expect(query('[aria-pressed="true"]').textContent).toContain('Exceptions inbox');
    expect(query('[role=table]').textContent).toContain('Needs review');
  });

  it('debounces search, cancels obsolete requests, and restores the inbox on clear', async () => {
    vi.useFakeTimers();
    setup();
    list();
    edit('input[type=search]', 'sou');
    await vi.advanceTimersByTimeAsync(300);
    const oldest = http.expectOne(req => req.url === MANAGE && req.params.get('search') === 'sou');
    edit('input[type=search]', 'soupe');
    expect(oldest.cancelled).toBe(true);
    await vi.advanceTimersByTimeAsync(299);
    http.expectNone(req => req.url === MANAGE);
    await vi.advanceTimersByTimeAsync(1);
    list([PUBLICATION]);
    expect(contents()).toContain('Published for customers');
    edit('input[type=search]', '');
    const restored = http.expectOne(req => req.url === MANAGE && !req.params.has('search'));
    restored.flush({ items: [], totalCount: 0, page: 1, pageSize: 20, summary: {}, permissions: {} });
    fixture.detectChanges();
    expect(contents()).toContain('No translations need your attention');
  });

  it('requests a status immediately and paginates on the server', () => {
    setup();
    list();
    choose('.toolbar select', 'Failed');
    const filter = http.expectOne(req => req.url === MANAGE && req.params.get('attention') === 'Failed');
    filter.flush({ items: [{ ...EXCEPTION, attention: 'Failed' }], totalCount: 35, page: 1, pageSize: 20,
      summary: {}, permissions: {} });
    fixture.detectChanges();
    act('Next');
    const next = http.expectOne(req => req.url === MANAGE && req.params.get('page') === '2');
    expect(next.request.params.get('attention')).toBe('Failed');
    next.flush({ items: [], totalCount: 35, page: 2, pageSize: 20, summary: {}, permissions: {} });
    fixture.detectChanges();
    expect(button('Next').disabled).toBe(true);
  });

  it('labels a clean inbox positively', () => {
    setup();
    list([]);
    expect(contents()).toContain('No translations need your attention');
  });

  it('reports a forbidden request and allows list retry', () => {
    setup();
    http.expectOne(req => req.url === MANAGE).flush({}, { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();
    expect(contents()).toContain('permission');
    act('Try again');
    list();
    expect(contents()).not.toContain('permission');
  });

  it('uses a native modal drawer and identifies source and target with their directions', () => {
    setup();
    list([PUBLICATION]);
    open();
    expect(query('dialog').hasAttribute('open')).toBe(true);
    expect(query('dialog').getAttribute('aria-labelledby')).toBe('translation-editor-title');
    expect(query('dialog [lang=he]').getAttribute('dir')).toBe('rtl');
    expect(query('dialog input[lang=fr]').getAttribute('dir')).toBe('ltr');
    expect(query<HTMLInputElement>('dialog input').value).toBe('Soupe');
  });

  it('renders Arabic RTL with safely escaped source and target content', () => {
    TestBed.inject(LocaleService).setLocale('ar');
    setup();
    list([{ ...PUBLICATION, sourceName: '<img src=x>' }]);
    expect(query('section.management').getAttribute('dir')).toBe('rtl');
    expect(contents()).toContain('إدارة الترجمات');
    expect(contents()).toContain('<img src=x>');
    expect(root().querySelector('img')).toBeNull();
  });

  it('saves a guarded manual draft without replacing the displayed publication', () => {
    setup();
    list([PUBLICATION]);
    open();
    edit('dialog input', 'Potage');
    act('Save as draft');
    const request = http.expectOne(DETAIL);
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({
      name: 'Potage', description: 'Soupe fraîche', startFromPublication: true,
      confirmSourceVersion: 2, expectedUpdatedAt: UPDATED,
      expectedSourceLocale: 'he',
    });
    request.flush(DRAFT);
    list();
    expect(query('dialog').textContent).toContain('Soupe');
    expect(query('dialog').textContent).toContain('protected from automatic replacement');
    http.expectNone(req => req.url.endsWith('/approve'));
  });

  it('publishes only after saving and uses the version and timestamp returned by the server', () => {
    setup();
    list([PUBLICATION]);
    open();
    edit('dialog input', 'Potage');
    act('Save and publish translation');
    http.expectNone(req => req.url.endsWith('/approve'));
    http.expectOne(DETAIL).flush(DRAFT);
    const request = http.expectOne(req => req.url === DETAIL + '/approve');
    expect(request.request.params.get('expectedUpdatedAt')).toBe(AFTER_WRITE);
    expect(request.request.params.get('expectedSourceVersion')).toBe('2');
    expect(request.request.params.get('expectedSourceLocale')).toBe('he');
    expect(query('dialog').textContent).not.toContain('Translation published.');
    request.flush({ ...PUBLICATION_DETAIL, publishedName: 'Potage', isProtected: true });
    list([]);
    expect(query('dialog').textContent).toContain('Translation published.');
  });

  it('keeps a saved draft and the previous publication when approval fails', () => {
    setup();
    list([PUBLICATION]);
    open();
    edit('dialog input', 'Potage');
    act('Save and publish translation');
    http.expectOne(DETAIL).flush(DRAFT);
    http.expectOne(req => req.url === DETAIL + '/approve').flush({}, { status: 409, statusText: 'Conflict' });
    list();
    expect(query<HTMLInputElement>('dialog input').value).toBe('Potage');
    expect(contents()).toContain('The draft was saved. The translation could not be published.');
    expect(contents()).toContain('Soupe');
  });

  it('retains in-progress text on 409 and requires explicit reload and save', () => {
    setup();
    list([PUBLICATION]);
    open();
    edit('dialog input', 'My edit');
    act('Save as draft');
    http.expectOne(DETAIL).flush({}, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(query<HTMLInputElement>('dialog input').value).toBe('My edit');
    expect(button('Save as draft').disabled).toBe(true);
    act('Load latest version');
    http.expectOne(req => req.url === DETAIL).flush({ ...PUBLICATION_DETAIL, currentContentVersion: 3,
      sourceName: 'חדש', updatedAt: AFTER_WRITE, canStartDraft: false });
    fixture.detectChanges();
    expect(query<HTMLInputElement>('dialog input').value).toBe('My edit');
    expect(contents()).toContain('חדש');
    act('Save as draft');
    const request = http.expectOne(DETAIL);
    expect(request.request.body).toMatchObject({ confirmSourceVersion: 3, reviewCurrentSource: true, name: 'My edit' });
    request.flush(DRAFT);
    list();
  });

  it('confirms Escape and cancel before discarding unsaved edits', () => {
    setup();
    list([PUBLICATION]);
    open();
    edit('dialog input', 'Unsaved');
    query('dialog').dispatchEvent(new Event('cancel', { cancelable: true }));
    fixture.detectChanges();
    expect(contents()).toContain('Discard your unsaved edits?');
    act('Keep editing');
    expect(query<HTMLInputElement>('dialog input').value).toBe('Unsaved');
    act('Cancel');
    act('Discard edits');
    expect(query('dialog').hasAttribute('open')).toBe(false);
  });

  it('shows historical content, validation and blocked publication separately', () => {
    setup();
    list([{ ...EXCEPTION, attention: 'Failed', publicationStatus: 'Outdated', reasonCode: 'VALIDATION_UNSAFE_TEXT' }]);
    open({ ...PUBLICATION_DETAIL, state: 'ValidationBlocked', canStartDraft: false,
      managementPublicationStatus: 'Outdated', reasonCode: 'VALIDATION_UNSAFE_TEXT' });
    expect(query('dialog').textContent).toContain('Blocked by validation');
    expect(query('dialog').textContent).toContain('Historical version excluded from display');
    act('Save as draft');
    expect(contents()).toContain('Check the name');
    http.expectNone(DETAIL);
  });

  it('shows actual locale settings with no write actions', () => {
    setup({ ...LOCALES, canManageLocales: false });
    list();
    act('Languages');
    progress([FRENCH_ACTIVE, ENGLISH_DISABLED]);
    expect(query('.settings').textContent).toContain('עברית');
    expect(query('.targets').textContent).toContain('Français');
    expect(query('.targets').textContent).toContain('Disabled');
    expect(contents()).not.toContain('Start preparing language');
    expect(contents()).not.toContain('Deactivate language');
  });

  it('starts preparing a new locale without suggesting it is public', () => {
    setup({ ...LOCALES, supportedLocales: [LOCALES.supportedLocales[0]] });
    list();
    act('Languages');
    progress([FRENCH_ACTIVE]);
    choose('.add-language select', 'en');
    act('Start preparing language');
    const request = http.expectOne(ROOT + '/locales/en/prepare');
    expect(request.request.method).toBe('POST');
    expect(contents()).not.toContain('The language status was updated.');
    request.flush(ENGLISH_PREPARING);
    http.expectOne(ROOT + '/locales').flush(LOCALES);
    progress([FRENCH_ACTIVE, ENGLISH_PREPARING]);
    list();
    expect(contents()).toContain('Preparing language');
    expect(contents()).toContain('Scanning existing sizes.');
    expect(query('.language-progress-card:last-child .progress-counts').textContent).toContain('10');
    expect(contents()).not.toContain('Make language available to customers');
  });

  it('asks for confirmation, requests fallback activation explicitly, and keeps server conflicts visible', () => {
    setup();
    list();
    act('Languages');
    const result: LanguagePreparation = { ...ENGLISH_PREPARING, state: 'Exceptions',
      sizesScanned: true, canResume: true, canActivateWithFallback: true };
    progress([result]);
    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValue(true);
    act('Activate with fallback text');
    http.expectNone(req => req.url.endsWith('/en/activate'));
    act('Activate with fallback text');
    expect(confirm).toHaveBeenLastCalledWith(expect.stringContaining('fallback text'));
    const activate = http.expectOne(req => req.url.endsWith('/en/activate'));
    expect(activate.request.params.get('allowFallback')).toBe('true');
    activate.flush({}, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(contents()).toContain('Readiness changed');
    expect(contents()).not.toContain('The language status was updated.');
    act('Activate with fallback text');
    http.expectOne(req => req.url.endsWith('/en/activate')).flush({ ...FRENCH_ACTIVE, code: 'en' });
    http.expectOne(ROOT + '/locales').flush(LOCALES);
    progress([{ ...FRENCH_ACTIVE, code: 'en' }]);
    list();
    expect(contents()).toContain('Available to customers');
    act('Deactivate language');
    expect(confirm).toHaveBeenLastCalledWith(expect.stringContaining('Stored translations will be retained'));
    http.expectOne(ROOT + '/locales/en/deactivate').flush(ENGLISH_DISABLED);
    http.expectOne(ROOT + '/locales').flush(LOCALES);
    progress([ENGLISH_DISABLED]);
    list();
    expect(contents()).toContain('Disabled');
  });

  it('shows preparation progress and opens the locale exception inbox from processing jobs in RTL', () => {
    setup();
    list();
    act('Processing jobs');
    http.expectOne(req => req.url === JOBS).flush({ items: [], page: 1, pageSize: 20, totalCount: 0 });
    progress([ENGLISH_PREPARING]);
    expect(contents()).toContain('Preparing language');
    act('View exceptions');
    const filtered = http.expectOne(req => req.url === MANAGE && req.params.get('locale') === 'en');
    filtered.flush({ items: [], totalCount: 0, page: 1, pageSize: 20, summary: {}, permissions: {} });
    TestBed.inject(LocaleService).setLocale('ar');
    fixture.detectChanges();
    expect(query('[aria-pressed=true]').textContent).toContain('صندوق الاستثناءات');
    expect(query('.management').getAttribute('dir')).toBe('rtl');
  });

  it('retries a failed translation without a draft in the editor', () => {
    setup();
    list([{ ...EXCEPTION, attention: 'Failed' }]);
    const failed = { ...PUBLICATION_DETAIL, isJobOnly: true, state: 'Failed', canRetry: true,
      canStartDraft: false, publishedName: null, managementPublicationStatus: 'Unpublished' } as const;
    open(failed);
    act('Retry AI translation');
    http.expectOne(DETAIL + '/retry').flush(failed);
    http.expectOne(MANAGE + `/${EXCEPTION.entityType}/${EXCEPTION.entityId}/${EXCEPTION.locale}`)
      .flush({ ...EXCEPTION, attention: 'Processing' });
    http.expectOne(req => req.url === DETAIL).flush({ ...failed, state: 'Processing', canRetry: false });
    list();
    expect(contents()).toContain('The job was queued for retry.');
  });

  it('honors server permissions for view-only users', () => {
    setup();
    list([PUBLICATION], 1, { canEdit: false, canApprove: false, canRetry: false });
    open({ ...DRAFT, canRetry: true });
    expect(query<HTMLInputElement>('dialog input').readOnly).toBe(true);
    expect(query('dialog .editor-footer').textContent).not.toContain('Save');
    expect(query('dialog .editor-footer').textContent).not.toContain('Retry');
  });

  it('lists processing jobs and retries only server-authorized failures', () => {
    setup();
    list();
    act('Processing jobs');
    progress();
    http.expectOne(req => req.url === JOBS).flush({ items: [JOB], page: 1, pageSize: 20, totalCount: 1 });
    fixture.detectChanges();
    expect(contents()).toContain('Attempts 3');
    act('Retry AI translation');
    http.expectOne(ROOT + '/translations/failed-job/retry').flush({});
    http.expectOne(req => req.url === JOBS).flush({ items: [{ ...JOB, status: 'Queued', canRetry: false }], page: 1, pageSize: 20, totalCount: 1 });
    list();
    expect(contents()).toContain('Queued');
    expect(contents()).not.toContain('Retry AI translation');
  });

  it('starts a real draft for missing content using the displayed source version', () => {
    setup();
    list([{ ...EXCEPTION, attention: 'Missing', translationId: null }]);
    query<HTMLButtonElement>('.result-row button').click();
    fixture.detectChanges();
    edit('dialog input', 'Potage');
    act('Save as draft');
    const request = http.expectOne(req => req.url.endsWith('/translations/draft'));
    expect(request.request.params.get('entityId')).toBe(EXCEPTION.entityId);
    expect(request.request.params.get('locale')).toBe('fr');
    expect(request.request.body.confirmSourceVersion).toBe(2);
    request.flush(DRAFT);
    list();
  });

  it('reloads a missing target by identity on conflict and keeps the unsaved draft', () => {
    setup();
    const missing = { ...EXCEPTION, attention: 'Missing', translationId: null } as const;
    list([missing]);
    query<HTMLButtonElement>('.result-row button').click();
    edit('dialog input', 'Keep this draft');
    act('Save as draft');
    http.expectOne(req => req.url.endsWith('/translations/draft'))
      .flush({}, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    act('Load latest version');
    http.expectOne(MANAGE + `/${EXCEPTION.entityType}/${EXCEPTION.entityId}/${EXCEPTION.locale}`)
      .flush({ ...missing, currentContentVersion: 3 });
    fixture.detectChanges();
    expect(query<HTMLInputElement>('dialog input').value).toBe('Keep this draft');
    act('Save as draft');
    const retry = http.expectOne(req => req.url.endsWith('/translations/draft'));
    expect(retry.request.body.confirmSourceVersion).toBe(3);
    retry.flush(DRAFT);
    list();
  });

  it('filters the workspace by size and locale and edits just the contextual size label', () => {
    setup();
    const size = { ...PUBLICATION, entityType: 'MenuItemSize', parentName: 'Parent dish', sourceName: 'כפול' } as const;
    list([size]);
    choose('.toolbar label:nth-of-type(3) select', 'MenuItemSize');
    const type = http.expectOne(req => req.url === MANAGE && req.params.get('entityType') === 'MenuItemSize');
    type.flush({ items: [], totalCount: 0, page: 1, pageSize: 20, summary: {}, permissions: {} });
    choose('.toolbar label:nth-of-type(4) select', 'fr');
    const filter = http.expectOne(req => req.url === MANAGE && req.params.get('locale') === 'fr');
    expect(filter.request.params.get('entityType')).toBe('MenuItemSize');
    filter.flush({ items: [size], totalCount: 1, page: 1, pageSize: 20, summary: {},
      permissions: { canEdit: true, canApprove: true, canRetry: true } });
    fixture.detectChanges();
    open({ ...PUBLICATION_DETAIL, entityType: 'MenuItemSize', parentName: 'Parent dish',
      sourceName: 'כפול', publishedName: 'Double', publishedDescription: null });
    expect(contents()).toContain('Meal size');
    expect(query('dialog').textContent).toContain('Parent dish');
    expect(query('dialog').textContent).toContain('Size label');
    expect(root().querySelector('dialog textarea')).toBeNull();
    edit('dialog input', 'Format double');
    act('Save as draft');
    const save = http.expectOne(DETAIL);
    expect(save.request.body).toEqual({ name: 'Format double', startFromPublication: true, confirmSourceVersion: 2,
      expectedSourceLocale: 'he', expectedUpdatedAt: UPDATED });
    save.flush({ ...DRAFT, entityType: 'MenuItemSize', draftName: 'Format double', draftDescription: null });
    list([size]);
  });
});
