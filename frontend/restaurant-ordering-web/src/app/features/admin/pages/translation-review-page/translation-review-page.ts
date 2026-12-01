import { HttpErrorResponse } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import {
  ChangeDetectorRef, Component, DestroyRef, ElementRef, HostListener, computed, inject, signal, viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { EMPTY, Subject, catchError, finalize, of, switchMap, tap, timer } from 'rxjs';
import { AuthService } from '../../../../core/auth/auth.service';
import { DirectionService } from '../../../../core/localization/direction.service';
import { LocaleApiService } from '../../../../core/localization/locale-api.service';
import { LocaleService, type UiTextKey } from '../../../../core/localization/locale';
import type {
  LanguagePreparation, LanguagePreparationAction, LanguagePreparationState, RestaurantLocaleSettings,
} from '../../../../core/localization/locale.types';
import { AppIcon } from '../../../../shared/ui/icon/app-icon';
import type {
  TranslatableEntityType, TranslationAttention, TranslationDraftSource, TranslationJobFilter,
  TranslationManagementItem, TranslationManagementJob, TranslationManagementPage,
  TranslationManagementFilters,
  TranslationManagementPermissions, TranslationManagementResult, TranslationManagementSummary,
  TranslationPublicationStatus, TranslationReviewApiDto,
} from '../../data-access/translation-review-api.models';
import { TranslationReviewApiService } from '../../data-access/translation-review-api.service';
import { TRANSLATION_MANAGEMENT_TEXT } from './translation-management.text';
import { createDraftFormState, formatTranslationUpdatedAt } from './translation-review-page.util';

type TextKey = keyof typeof TRANSLATION_MANAGEMENT_TEXT;
type Draft = ReturnType<typeof createDraftFormState>;
type Tab = 'inbox' | 'languages' | 'jobs';
type Load<T> = { state: 'loading' } | { state: 'error'; error: string } | { state: 'ready'; value: T };
type DetailRequest = { id: string; preserve: boolean } | { target: TranslationManagementItem; preserve: boolean };

const ATTENTION_LABELS: Record<TranslationAttention, TextKey> = {
  Ready: 'ready', Review: 'review', Failed: 'failed', Outdated: 'outdated', Missing: 'missing',
  Processing: 'processing', Unpublished: 'unpublished',
};

const PUBLICATION_LABELS: Record<TranslationPublicationStatus, TextKey> = {
  Current: 'current', Outdated: 'historical', Unavailable: 'unavailable', Hidden: 'hidden',
  Compatibility: 'compatibility', Unpublished: 'unpublished', PreparingLanguage: 'languageHidden',
};

const LANGUAGE_STATES: Record<LanguagePreparationState, TextKey> = {
  Active: 'languageActive', Preparing: 'languagePreparing', Ready: 'languageReady', Exceptions: 'languageExceptions',
  Unavailable: 'languageUnavailable', Interrupted: 'languageInterrupted', Disabled: 'disabled',
};

const JOB_LABELS: Record<TranslationManagementJob['status'], TextKey> = {
  Queued: 'queued', Running: 'running', Succeeded: 'completed', Skipped: 'skipped', Failed: 'failed',
};

const ORIGIN_LABELS: Record<TranslationDraftSource, TextKey> = {
  Original: 'original', Machine: 'machine', Manual: 'manual', TranslationMemory: 'memory',
};

const REASON_LABELS: Readonly<Partial<Record<string, UiTextKey>>> = {
  REVIEW_FOOD_SAFETY: 'translationReviewFoodSafety',
  REVIEW_MEANING_CHANGED: 'translationReviewMeaningChanged',
  REVIEW_UNCERTAIN: 'translationReviewUncertain',
  REVIEW_SOURCE_UNCHANGED: 'translationReviewSourceUnchanged',
  REVIEW_ASSESSMENT_UNAVAILABLE: 'translationReviewAssessmentUnavailable',
  REVIEW_PROTECTED_MANUAL: 'translationReviewProtectedManual',
  PROVIDER_UNAUTHORIZED: 'translationReviewProviderCredentials',
  PROVIDER_NOT_CONFIGURED: 'translationReviewProviderCredentials',
  PROVIDER_QUOTA: 'translationReviewProviderCredentials',
  PROVIDER_TIMEOUT: 'translationReviewProviderBusy',
  PROVIDER_THROTTLED: 'translationReviewProviderBusy',
};

const EMPTY_DRAFT: Draft = { name: '', description: '', address: '' };

@Component({
  selector: 'app-translation-review-page',
  imports: [AppIcon, NgTemplateOutlet],
  templateUrl: './translation-review-page.html',
  styleUrl: './translation-review-page.scss',
})
export class TranslationReviewPage {
  private readonly api = inject(TranslationReviewApiService);
  private readonly localeApi = inject(LocaleApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly changeDetector = inject(ChangeDetectorRef);

  protected readonly locale = inject(LocaleService);
  protected readonly direction = inject(DirectionService);
  protected readonly drawer = viewChild<ElementRef<HTMLDialogElement>>('editor');
  protected readonly tabs: readonly Tab[] = ['inbox', 'languages', 'jobs'];
  protected readonly tab = signal<Tab>('inbox');
  protected readonly search = signal('');
  protected readonly attention = signal<TranslationAttention | ''>('');
  protected readonly entityFilter = signal<TranslatableEntityType | ''>('');
  protected readonly localeFilter = signal('');
  protected readonly entityTypes: readonly TranslatableEntityType[] = ['Restaurant', 'Category', 'MenuItem', 'MenuItemSize'];
  protected readonly jobStatus = signal<TranslationJobFilter | ''>('');
  protected readonly page = signal(1);
  protected readonly jobPage = signal(1);
  protected readonly inbox = signal<Load<TranslationManagementResult>>({ state: 'loading' });
  protected readonly jobs = signal<Load<TranslationManagementPage<TranslationManagementJob>>>({ state: 'loading' });
  protected readonly languages = signal<Load<RestaurantLocaleSettings>>({ state: 'loading' });
  protected readonly preparations = signal<Load<LanguagePreparation[]>>({ state: 'loading' });
  protected readonly newLanguage = signal('');
  protected readonly languageBusy = signal(false);
  protected readonly languageMessage = signal<{ success: boolean; message: string } | null>(null);
  protected readonly summary = signal<TranslationManagementSummary | null>(null);
  protected readonly feedback = signal<{ success: boolean; message: string } | null>(null);
  protected readonly jobRetry = signal<string | null>(null);

  protected readonly selection = signal<TranslationManagementItem | null>(null);
  protected readonly detail = signal<TranslationReviewApiDto | null>(null);
  protected readonly detailLoading = signal(false);
  protected readonly detailFailed = signal(false);
  protected readonly busy = signal(false);
  protected readonly draft = signal<Draft>(EMPTY_DRAFT);
  protected readonly editorError = signal<string | null>(null);
  protected readonly editorFeedback = signal<string | null>(null);
  protected readonly conflict = signal(false);
  protected readonly discardOpen = signal(false);

  private readonly permissions = signal<TranslationManagementPermissions | null>(null);
  private readonly originalDraft = signal<Draft>(EMPTY_DRAFT);
  private readonly inboxRequests = new Subject<boolean>();
  private readonly jobsRequests = new Subject<void>();
  private readonly languageRequests = new Subject<void>();
  private readonly preparationRequests = new Subject<void>();
  private readonly detailRequests = new Subject<DetailRequest | null>();

  private readonly dirty = computed(() => {
    const draft = this.draft();
    const original = this.originalDraft();
    return draft.name !== original.name || draft.description !== original.description || draft.address !== original.address;
  });

  protected readonly canEdit = computed(() => {
    const item = this.selection();
    const detail = this.detail();
    return !!item && !this.detailLoading() && !this.detailFailed() && !!this.permissions()?.canEdit &&
      (detail ? !!detail.canWriteDraft : !item.translationId && !!item.sourceName &&
        item.publicationStatus !== 'Unavailable');
  });

  protected readonly canPublish = computed(() =>
    !!this.permissions()?.canApprove && (this.canEdit() || !!this.detail()?.canApprove));
  protected readonly canRetry = computed(() =>
    !!this.permissions()?.canRetry && !!this.detail()?.canRetry && !this.detail()?.isProtected);
  protected readonly attentionOptions = computed<readonly TranslationAttention[]>(() =>
    this.search().trim()
      ? ['Review', 'Failed', 'Outdated', 'Missing', 'Ready', 'Processing', 'Unpublished']
      : ['Review', 'Failed', 'Outdated', 'Missing']);
  protected readonly hasEdits = this.dirty;
  protected readonly targetLocales = computed(() => {
    const languages = this.languages();
    return languages.state === 'ready' ? languages.value.availableLocales.filter(locale =>
      locale.code !== languages.value.defaultLocale) : [];
  });

  protected readonly addableLocales = computed(() => {
    const settings = this.languages();
    const preparations = this.preparations();
    if (settings.state !== 'ready' || preparations.state !== 'ready') return [];
    const configured = new Set(preparations.value.map(item => item.code));
    return settings.value.availableLocales.filter(locale => locale.code !== settings.value.defaultLocale && !configured.has(locale.code));
  });

  constructor() {
    this.inboxRequests.pipe(
      switchMap(debounce => {
        const tenant = this.auth.restaurantId();
        const query = this.search().trim();
        const page = this.page();
        const attention = this.attention();
        const filters = this.managementFilters();
        this.inbox.set({ state: 'loading' });
        return (debounce ? timer(300) : of(0)).pipe(
          switchMap(() => {
            if (tenant) return this.api.getManagement(tenant, page, query, attention, filters);
            this.inbox.set({ state: 'error', error: this.text('unavailableError') });
            return EMPTY;
          }),
          catchError(error => {
            this.inbox.set({ state: 'error', error: this.messageFor(error, 'loadError') });
            return EMPTY;
          }),
        );
      }),
      takeUntilDestroyed(),
    ).subscribe(result => {
      this.summary.set(result.summary);
      this.permissions.set(result.permissions);
      this.inbox.set({ state: 'ready', value: result });
    });

    this.jobsRequests.pipe(
      switchMap(() => {
        const tenant = this.auth.restaurantId();
        this.jobs.set({ state: 'loading' });
        return tenant ? this.api.getJobs(tenant, this.jobPage(), this.jobStatus(), this.managementFilters()).pipe(catchError(error => {
          this.jobs.set({ state: 'error', error: this.messageFor(error, 'loadError') });
          return EMPTY;
        })) : EMPTY;
      }),
      takeUntilDestroyed(),
    ).subscribe(result => this.jobs.set({ state: 'ready', value: result }));

    this.languageRequests.pipe(
      switchMap(() => {
        const tenant = this.auth.restaurantId();
        this.languages.set({ state: 'loading' });
        return tenant ? this.localeApi.getRestaurantLocaleSettings(tenant).pipe(catchError(error => {
          this.languages.set({ state: 'error', error: this.messageFor(error, 'loadError') });
          return EMPTY;
        })) : EMPTY;
      }),
      takeUntilDestroyed(),
    ).subscribe(settings => {
      this.direction.registerLocales(settings.availableLocales);
      this.languages.set({ state: 'ready', value: settings });
    });

    this.preparationRequests.pipe(
      switchMap(() => {
        const tenant = this.auth.restaurantId();
        this.preparations.set({ state: 'loading' });
        return tenant ? this.localeApi.getLanguagePreparations(tenant).pipe(catchError(error => {
          this.preparations.set({ state: 'error', error: this.messageFor(error, 'loadError') });
          return EMPTY;
        })) : EMPTY;
      }),
      takeUntilDestroyed(),
    ).subscribe(rows => this.preparations.set({ state: 'ready', value: rows }));

    this.detailRequests.pipe(
      switchMap(request => {
        const tenant = this.auth.restaurantId();
        if (!request || !tenant) return EMPTY;
        this.detailLoading.set(true);
        this.detailFailed.set(false);
        const getDetail = (id: string) => this.api.getTranslation(tenant, id, true);
        const load = 'id' in request ? getDetail(request.id) :
          this.api.getManagementItem(tenant, request.target).pipe(switchMap(row => {
            this.selection.set(row);
            return row.translationId ? getDetail(row.translationId) : of(null);
          }));
        return load.pipe(
          tap(item => {
            this.detail.set(item);
            const initial = item ? createDraftFormState(item) : EMPTY_DRAFT;
            this.originalDraft.set(initial);
            if (!request.preserve) this.draft.set(initial);
            this.conflict.set(false);
            this.editorError.set(null);
            if (request.preserve) this.editorFeedback.set(this.text('reloaded'));
          }),
          catchError(error => {
            this.detailFailed.set(true);
            this.editorError.set(this.messageFor(error, 'loadError'));
            return EMPTY;
          }),
          finalize(() => this.detailLoading.set(false)),
        );
      }),
      takeUntilDestroyed(),
    ).subscribe();

    this.refreshInbox();
    this.refreshLanguages();
  }

  protected text(key: TextKey): string {
    return TRANSLATION_MANAGEMENT_TEXT[key][this.locale.locale()];
  }

  protected reloadTab(tab: Tab): void {
    if (tab === this.tab()) return;
    this.tab.set(tab);
    this.feedback.set(null);
    if (tab === 'jobs') this.refreshJobs();
    if (tab !== 'inbox') this.refreshPreparations();
  }

  protected setSearch(value: string): void {
    const cleared = !!this.search().trim() && !value.trim();
    this.search.set(value);
    this.page.set(1);
    if (cleared) this.attention.set('');
    this.inboxRequests.next(!!value.trim());
  }

  protected setAttention(value: TranslationAttention | ''): void {
    this.attention.set(value);
    this.page.set(1);
    this.refreshInbox();
  }

  protected setJobStatus(value: TranslationJobFilter | ''): void {
    this.jobStatus.set(value);
    this.jobPage.set(1);
    this.refreshJobs();
  }

  protected setEntityFilter(type: TranslatableEntityType | ''): void {
    this.entityFilter.set(type);
    this.refreshFilteredView();
  }

  protected setLocaleFilter(locale: string): void {
    this.localeFilter.set(locale);
    this.refreshFilteredView();
  }

  private refreshFilteredView(): void {
    this.page.set(1);
    this.jobPage.set(1);
    this.refreshInbox();
    if (this.tab() === 'jobs') this.refreshJobs();
  }

  private managementFilters(): TranslationManagementFilters {
    return { entityType: this.entityFilter() || undefined, locale: this.localeFilter() || undefined };
  }

  protected turnPage(tab: 'inbox' | 'jobs', page: number): void {
    if (tab === 'inbox') {
      this.page.set(page);
      this.refreshInbox();
    } else {
      this.jobPage.set(page);
      this.refreshJobs();
    }
  }

  protected refreshInbox(): void { this.inboxRequests.next(false); }
  protected refreshLanguages(): void { this.languageRequests.next(); }
  protected refreshJobs(): void { this.jobsRequests.next(); }
  protected refreshPreparations(): void { this.preparationRequests.next(); }

  protected preparationLabel(state: LanguagePreparationState): string {
    return this.text(LANGUAGE_STATES[state]);
  }

  protected visiblePreparations(rows: LanguagePreparation[], jobsOnly: boolean): LanguagePreparation[] {
    return jobsOnly ? rows.filter(row => row.enabled && !row.publiclyActive) : rows;
  }

  protected languageExceptions(code: string): void {
    this.search.set('');
    this.attention.set('');
    this.entityFilter.set('');
    this.localeFilter.set(code);
    this.page.set(1);
    this.reloadTab('inbox');
    this.refreshInbox();
  }

  protected changeLanguage(code: string, action: LanguagePreparationAction, fallback = false): void {
    const tenant = this.auth.restaurantId();
    if (!tenant || !code || this.languageBusy()) return;
    const confirmation = action === 'activate' ? (fallback ? 'confirmFallback' : 'confirmActivation') :
      action === 'deactivate' ? 'confirmDeactivation' : null;
    if (confirmation && !window.confirm(this.language(code) + ' — ' + this.text(confirmation))) return;

    this.languageBusy.set(true);
    this.languageMessage.set(null);
    this.localeApi.changeLanguagePreparation(tenant, code, action, fallback).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.languageBusy.set(false)),
    ).subscribe({
      next: () => {
        this.newLanguage.set('');
        this.languageMessage.set({ success: true, message: this.text('languageUpdated') });
        this.refreshLanguages();
        this.refreshPreparations();
        this.refreshInbox();
      },
      error: error => this.languageMessage.set({ success: false, message:
        error instanceof HttpErrorResponse && error.status === 409 ? this.text('languageConflict') : this.messageFor(error, 'saveError') }),
    });
  }

  protected language(code: string): string {
    const languages = this.languages();
    const metadata = languages.state === 'ready' ? languages.value.availableLocales.find(item => item.code === code) : null;
    return metadata?.nativeName || code;
  }

  protected entity(type: TranslatableEntityType): string {
    if (type === 'MenuItemSize') return this.text('mealSize');
    const keys = {
      Restaurant: 'translationReviewEntityRestaurant',
      Category: 'translationReviewEntityCategory',
      MenuItem: 'translationReviewEntityMenuItem',
    } as const;
    return this.locale.uiText(keys[type]);
  }

  protected attentionLabel(value: TranslationAttention): string { return this.text(ATTENTION_LABELS[value]); }
  protected publication(value: TranslationPublicationStatus): string { return this.text(PUBLICATION_LABELS[value]); }
  protected jobLabel(value: TranslationManagementJob['status']): string { return this.text(JOB_LABELS[value]); }
  protected origin(value: TranslationDraftSource): string { return this.text(ORIGIN_LABELS[value]); }

  protected itemState(item: TranslationReviewApiDto): string | null {
    if (item.state === 'ValidationBlocked') return this.text('blocked');
    if (item.state === 'Processing') return this.text('processing');
    if (item.state === 'Outdated') return this.text('outdated');
    if (item.draftStatus === 'NeedsReview') return this.text('review');
    if (item.draftStatus === 'Failed') return this.text('failed');
    return null;
  }

  protected modeLabel(mode: string): string {
    switch (mode) {
      case 'ManualOnly': return this.locale.uiText('profileTranslationModeManualOnly');
      case 'AutoGenerateDrafts': return this.locale.uiText('profileTranslationModeAutoGenerateDrafts');
      case 'AutoPublish': return this.locale.uiText('profileTranslationModeAutoPublish');
      case 'ValidatedAutoPublish': return this.locale.uiText('profileTranslationModeValidatedAutoPublish');
      default: return mode;
    }
  }

  protected canPrepareLanguage(code: string): boolean {
    return this.targetLocales().some(locale => locale.code === code);
  }

  protected reason(code: string | null | undefined): string | null {
    if (code?.startsWith('VALIDATION_')) return this.text('blocked');
    const key = code && REASON_LABELS[code];
    return key ? this.locale.uiText(key) : null;
  }

  protected date(value: string | null): string {
    return formatTranslationUpdatedAt(value, this.locale.locale());
  }

  protected openEditor(item: TranslationManagementItem): void {
    this.selection.set(item);
    this.detail.set(null);
    this.draft.set(EMPTY_DRAFT);
    this.originalDraft.set(EMPTY_DRAFT);
    this.editorError.set(null);
    this.editorFeedback.set(null);
    this.detailFailed.set(false);
    this.conflict.set(false);
    this.discardOpen.set(false);
    if (item.translationId) this.detailRequests.next({ id: item.translationId, preserve: false });
    this.changeDetector.detectChanges();
    this.drawer()?.nativeElement.showModal();
  }

  protected reloadEditor(): void {
    const row = this.selection();
    if (!row) return;
    const item = this.detail();
    const id = item?.translationId ?? row.translationId;
    const preserve = this.dirty() || this.conflict();
    this.detailRequests.next(id && !item?.isJobOnly ? { id, preserve } : { target: row, preserve });
  }

  protected requestClose(event?: Event): void {
    event?.preventDefault();
    if (this.busy()) return;
    if (this.dirty()) {
      this.discardOpen.set(true);
      return;
    }
    this.closeEditor();
  }

  protected closeEditor(): void {
    this.drawer()?.nativeElement.close();
    this.detailRequests.next(null);
    this.selection.set(null);
    this.draft.set(EMPTY_DRAFT);
    this.originalDraft.set(EMPTY_DRAFT);
  }

  @HostListener('window:beforeunload', ['$event'])
  protected beforeUnload(event: BeforeUnloadEvent): void {
    if (this.dirty()) event.preventDefault();
  }

  canLeave(): boolean {
    return !this.busy() && (!this.dirty() || window.confirm(this.text('discardPrompt')));
  }

  protected setDraft(key: keyof Draft, value: string): void {
    this.draft.update(draft => ({ ...draft, [key]: value }));
  }

  protected saveDraft(publish: boolean): void {
    const tenant = this.auth.restaurantId();
    const row = this.selection();
    const detail = this.detail();
    if (!tenant || !row || this.busy() || this.conflict() ||
      (publish ? !this.canPublish() : !this.canEdit())) return;

    const draft = this.draft();
    const save = !publish || this.dirty() || !detail?.canApprove;
    const isSize = row.entityType === 'MenuItemSize';
    if (save && (!draft.name.trim() || draft.name.length > (isSize ? 150 : 100) || draft.description.length > 500 || draft.address.length > 300)) {
      this.editorError.set(this.text(isSize ? 'sizeValidation' : 'validation'));
      return;
    }

    this.editorError.set(null);
    this.editorFeedback.set(null);
    this.busy.set(true);
    let saved = false;
    const targetExists = detail && !detail.isJobOnly;
    const payload = {
      name: draft.name.trim(),
      ...(!isSize ? { description: draft.description.trim() || null } : {}),
      ...(row.entityType === 'Restaurant' ? { address: draft.address.trim() || null } : {}),
      confirmSourceVersion: detail?.currentContentVersion ?? row.currentContentVersion,
      expectedSourceLocale: detail?.sourceLocale ?? row.sourceLocale,
    };

    const write = !save && detail ? of(detail) : targetExists
      ? this.api.updateDraft(tenant, detail.translationId, {
          ...payload,
          ...(detail.updatedAt ? { expectedUpdatedAt: detail.updatedAt } : {}),
          ...(detail.canStartDraft ? { startFromPublication: true } : { reviewCurrentSource: true }),
        })
      : this.api.createDraft(tenant, row, payload);

    write.pipe(
      tap(result => {
        if (!save) return;
        saved = true;
        this.applyResult(result);
      }),
      switchMap(result => publish ? this.api.approveTranslation(tenant, result.translationId, {
        ...result, sourceLocale: payload.expectedSourceLocale,
      }) : of(result)),
      finalize(() => this.busy.set(false)),
      takeUntilDestroyed(this.destroyRef),
    ).subscribe({
      next: result => {
        this.applyResult(result);
        this.editorFeedback.set(this.text(publish ? 'approved' : 'draftSaved'));
        this.refreshInbox();
      },
      error: error => {
        if (saved) this.refreshInbox();
        this.conflict.set(error instanceof HttpErrorResponse && error.status === 409);
        const message = isSize && error instanceof HttpErrorResponse && (error.status === 400 || error.status === 422)
          ? this.text('sizeValidation') : this.messageFor(error, 'saveError');
        this.editorError.set(saved ? this.text('partial') + ' ' + message : message);
      },
    });
  }

  protected retryEditor(): void {
    const tenant = this.auth.restaurantId();
    const detail = this.detail();
    if (!tenant || !detail || this.busy() || this.conflict() || this.dirty() || !this.canRetry()) return;
    this.busy.set(true);
    this.editorError.set(null);
    this.editorFeedback.set(null);
    this.api.retryTranslation(tenant, detail.translationId).pipe(
      finalize(() => this.busy.set(false)),
      takeUntilDestroyed(this.destroyRef),
    ).subscribe({
      next: () => {
        const target = this.selection();
        this.detailRequests.next(detail.isJobOnly && target ? { target, preserve: false } :
          { id: detail.translationId, preserve: false });
        this.editorFeedback.set(this.text('retryQueued'));
        this.refreshInbox();
      },
      error: error => {
        this.conflict.set(error instanceof HttpErrorResponse && error.status === 409);
        this.editorError.set(this.messageFor(error, 'saveError'));
      },
    });
  }

  protected retryJob(job: TranslationManagementJob): void {
    const tenant = this.auth.restaurantId();
    if (!tenant || !job.canRetry || this.jobRetry()) return;
    this.jobRetry.set(job.id);
    this.feedback.set(null);
    this.api.retryTranslation(tenant, job.id).pipe(
      finalize(() => this.jobRetry.set(null)),
      takeUntilDestroyed(this.destroyRef),
    ).subscribe({
      next: () => {
        this.feedback.set({ success: true, message: this.text('retryQueued') });
        this.refreshJobs();
        this.refreshInbox();
      },
      error: error => this.feedback.set({ success: false, message: this.messageFor(error, 'saveError') }),
    });
  }

  private applyResult(result: TranslationReviewApiDto): void {
    const previous = this.detail();
    const row = this.selection();
    const oldPublication = previous?.managementPublicationStatus ?? row?.publicationStatus;
    this.detail.set({
      ...result,
      sourceLocale: previous?.sourceLocale ?? row?.sourceLocale,
      sourceName: previous?.sourceName ?? row?.sourceName,
      sourceDescription: previous?.sourceDescription ?? row?.sourceDescription,
      sourceAddress: previous?.sourceAddress ?? row?.sourceAddress,
      parentName: previous?.parentName ?? row?.parentName,
      canWriteDraft: previous?.canWriteDraft ?? true,
      managementPublicationStatus: oldPublication === 'Hidden' || oldPublication === 'Unavailable' ||
        oldPublication === 'PreparingLanguage' ? oldPublication :
        result.publicationStatus === 'Current' ? 'Current' :
        result.publishedSourceVersion != null ? 'Outdated' :
        oldPublication === 'Compatibility' ? 'Compatibility' : 'Unpublished',
    });
    const nextDraft = createDraftFormState(result);
    this.originalDraft.set(nextDraft);
    this.draft.set(nextDraft);
  }

  private messageFor(error: unknown, fallback: TextKey): string {
    if (error instanceof HttpErrorResponse) {
      if (error.status === 401 || error.status === 403) return this.text('forbidden');
      if (error.status === 404) return this.text('unavailableError');
      if (error.status === 409) return this.text('conflict');
      if (error.status === 400 || error.status === 422) return this.text('validation');
    }
    return this.text(fallback);
  }
}
