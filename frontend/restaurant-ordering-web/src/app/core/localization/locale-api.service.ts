import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map, tap } from 'rxjs';
import { API_BASE_URL } from '../config/api-config';
import { resolveEnabledPreviewLocales } from '../../features/admin/restaurant-profile/data-access/restaurant-locale-settings.util';
import { DirectionService } from './direction.service';
import type {
  LanguagePreparation, LanguagePreparationAction, LocaleMetadata,
  RestaurantLocaleSettings, UpdateRestaurantLocaleSettingsPayload,
} from './locale.types';
import {
  mapRestaurantLocaleSettingsDto,
  mapSystemLocaleDto,
  toUpdateRestaurantLocaleSettingsRequest,
  type RestaurantLocaleSettingsApiDto,
  type SystemLocaleApiDto,
} from './locale-api.models';

@Injectable({
  providedIn: 'root',
})
export class LocaleApiService {
  private readonly http = inject(HttpClient);
  private readonly directionService = inject(DirectionService);

  getSystemLocales(): Observable<LocaleMetadata[]> {
    return this.http.get<SystemLocaleApiDto[]>(`${API_BASE_URL}/api/v1/system/locales`).pipe(
      map((items) => items.map(mapSystemLocaleDto)),
      tap((locales) => this.directionService.registerLocales(locales)),
    );
  }

  loadEnabledLocales(restaurantId: string) {
    return this.getRestaurantLocaleSettings(restaurantId).pipe(
      map((settings) => resolveEnabledPreviewLocales(settings)),
    );
  }

  getRestaurantLocaleSettings(restaurantId: string): Observable<RestaurantLocaleSettings> {
    return this.http
      .get<RestaurantLocaleSettingsApiDto>(
        `${API_BASE_URL}/api/v1/admin/restaurants/${restaurantId}/locales`,
      )
      .pipe(
        map(mapRestaurantLocaleSettingsDto),
        tap((settings) => this.directionService.registerLocales(settings.availableLocales)),
      );
  }

  getLanguagePreparations(restaurantId: string): Observable<LanguagePreparation[]> {
    return this.http.get<LanguagePreparation[]>(`${API_BASE_URL}/api/v1/admin/restaurants/${restaurantId}/locales/preparations`);
  }

  changeLanguagePreparation(
    restaurantId: string, locale: string, action: LanguagePreparationAction, allowFallback = false,
  ): Observable<LanguagePreparation> {
    return this.http.post<LanguagePreparation>(
      `${API_BASE_URL}/api/v1/admin/restaurants/${restaurantId}/locales/${encodeURIComponent(locale)}/${action}`,
      null,
      allowFallback ? { params: { allowFallback } } : undefined,
    );
  }

  updateRestaurantLocaleSettings(
    restaurantId: string,
    payload: UpdateRestaurantLocaleSettingsPayload,
  ): Observable<RestaurantLocaleSettings> {
    return this.http
      .put<RestaurantLocaleSettingsApiDto>(
        `${API_BASE_URL}/api/v1/admin/restaurants/${restaurantId}/locales`,
        toUpdateRestaurantLocaleSettingsRequest(payload),
      )
      .pipe(
        map(mapRestaurantLocaleSettingsDto),
        tap((settings) => this.directionService.registerLocales(settings.availableLocales)),
      );
  }
}
