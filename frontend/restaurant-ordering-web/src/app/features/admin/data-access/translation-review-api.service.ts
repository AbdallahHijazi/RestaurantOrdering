import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API_BASE_URL } from '../../../core/config/api-config';
import type {
  BulkApproveTranslationsApiRequest,
  PagedTranslationReviewResultApiDto,
  TranslationAttention,
  TranslationJobFilter,
  TranslationManagementItem,
  TranslationManagementFilters,
  TranslationManagementJob,
  TranslationManagementPage,
  TranslationManagementResult,
  TranslationReviewApiDto,
  TranslationReviewListQueryParams,
  UpdateTranslationDraftApiRequest,
} from './translation-review-api.models';

export const TRANSLATION_REVIEW_PAGE_SIZE = 50;

@Injectable({
  providedIn: 'root',
})
export class TranslationReviewApiService {
  private readonly http = inject(HttpClient);

  getTranslations(
    restaurantId: string,
    filters: TranslationReviewListQueryParams = {},
  ): Observable<PagedTranslationReviewResultApiDto> {
    let params = new HttpParams();

    if (filters.entityType) {
      params = params.set('entityType', filters.entityType);
    }

    if (filters.locale?.trim()) {
      params = params.set('locale', filters.locale.trim());
    }

    if (filters.status) {
      params = params.set('status', filters.status);
    }

    params = params.set('page', String(filters.page ?? 1));
    params = params.set('pageSize', String(filters.pageSize ?? TRANSLATION_REVIEW_PAGE_SIZE));

    return this.http.get<PagedTranslationReviewResultApiDto>(
      `${API_BASE_URL}/api/v1/admin/restaurants/${restaurantId}/translations`,
      { params },
    );
  }

  getManagement(
    restaurantId: string, page: number, search: string, attention: TranslationAttention | '',
    filters: TranslationManagementFilters = {},
  ): Observable<TranslationManagementResult> {
    return this.http.get<TranslationManagementResult>(`${this.url(restaurantId)}/management`, {
      params: { page, ...(search ? { search } : {}), ...(attention ? { attention } : {}),
        ...(filters.entityType ? { entityType: filters.entityType } : {}), ...(filters.locale ? { locale: filters.locale } : {}) },
    });
  }

  getJobs(
    restaurantId: string, page: number, status: TranslationJobFilter | '',
    filters: TranslationManagementFilters = {},
  ): Observable<TranslationManagementPage<TranslationManagementJob>> {
    return this.http.get<TranslationManagementPage<TranslationManagementJob>>(`${this.url(restaurantId)}/jobs`, {
      params: { page, ...(status ? { status } : {}),
        ...(filters.entityType ? { entityType: filters.entityType } : {}), ...(filters.locale ? { locale: filters.locale } : {}) },
    });
  }

  getManagementItem(restaurantId: string, target: TranslationManagementItem): Observable<TranslationManagementItem> {
    return this.http.get<TranslationManagementItem>(
      `${this.url(restaurantId)}/management/${target.entityType}/${target.entityId}/${encodeURIComponent(target.locale)}`,
    );
  }

  getTranslation(restaurantId: string, translationId: string, includeSource = false): Observable<TranslationReviewApiDto> {
    return this.http.get<TranslationReviewApiDto>(
      `${API_BASE_URL}/api/v1/admin/restaurants/${restaurantId}/translations/${translationId}`,
      includeSource ? { params: { includeSource: true } } : undefined,
    );
  }

  createDraft(
    restaurantId: string, target: TranslationManagementItem, payload: UpdateTranslationDraftApiRequest,
  ): Observable<TranslationReviewApiDto> {
    const { entityType, entityId, locale } = target;
    return this.http.put<TranslationReviewApiDto>(`${this.url(restaurantId)}/draft`, payload, {
      params: { entityType, entityId, locale },
    });
  }

  updateDraft(
    restaurantId: string,
    translationId: string,
    payload: UpdateTranslationDraftApiRequest,
  ): Observable<TranslationReviewApiDto> {
    return this.http.put<TranslationReviewApiDto>(
      `${API_BASE_URL}/api/v1/admin/restaurants/${restaurantId}/translations/${translationId}`,
      payload,
    );
  }

  approveTranslation(
    restaurantId: string,
    translationId: string,
    guard?: { updatedAt: string | null; currentContentVersion: number; sourceLocale?: string | null },
  ): Observable<TranslationReviewApiDto> {
    return this.http.post<TranslationReviewApiDto>(
      `${API_BASE_URL}/api/v1/admin/restaurants/${restaurantId}/translations/${translationId}/approve`,
      {},
      guard ? { params: {
        expectedSourceVersion: guard.currentContentVersion,
        ...(guard.updatedAt ? { expectedUpdatedAt: guard.updatedAt } : {}),
        ...(guard.sourceLocale ? { expectedSourceLocale: guard.sourceLocale } : {}),
      } } : undefined,
    );
  }

  bulkApprove(
    restaurantId: string,
    translationIds: string[],
  ): Observable<TranslationReviewApiDto[]> {
    const payload: BulkApproveTranslationsApiRequest = { translationIds };
    return this.http.post<TranslationReviewApiDto[]>(
      `${API_BASE_URL}/api/v1/admin/restaurants/${restaurantId}/translations/bulk-approve`,
      payload,
    );
  }

  retryTranslation(
    restaurantId: string,
    translationId: string,
  ): Observable<TranslationReviewApiDto> {
    return this.http.post<TranslationReviewApiDto>(
      `${API_BASE_URL}/api/v1/admin/restaurants/${restaurantId}/translations/${translationId}/retry`,
      {},
    );
  }

  private url(restaurantId: string): string {
    return `${API_BASE_URL}/api/v1/admin/restaurants/${restaurantId}/translations`;
  }
}
