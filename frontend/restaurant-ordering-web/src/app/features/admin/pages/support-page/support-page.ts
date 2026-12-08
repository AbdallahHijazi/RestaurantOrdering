import { HttpClient, HttpResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { forkJoin, Observable } from 'rxjs';
import { AuthService } from '../../../../core/auth/auth.service';
import { API_BASE_URL } from '../../../../core/config/api-config';
import { LocaleService } from '../../../../core/localization/locale';

interface Ticket { id: string; version: string; title: string; reference: string; status: number;
  entries?: { id: string; body: string; platformActor: boolean }[];
  attachments?: { id: string; fileName: string }[];
}
interface Page { items: Ticket[]; totalCount: number; pageSize: number; }
interface Category { id: string; nameAr: string; nameEn: string; }

@Component({
  imports: [FormsModule],
  template: `
    <main class="support">
      <h1>{{ t('الدعم الفني', 'Support') }}</h1>
      @if (busy()) { <p role="status">{{ t('جارٍ التحميل…', 'Loading…') }}</p> }
      @if (error()) { <p role="alert">{{ t('تعذر إكمال العملية.', 'The operation failed.') }}</p> }
      <button type="button" (click)="load(pageNumber)" [disabled]="busy()">{{ t('تحديث', 'Refresh') }}</button>
      <section>
        <h2>{{ t('تذكرة جديدة', 'New ticket') }}</h2>
        <form #newTicket="ngForm" (ngSubmit)="create()">
          <label>{{ t('التصنيف', 'Category') }} <select name="category" [(ngModel)]="category" required>
            <option value=""></option>
            @for (item of categories(); track item.id) { <option [value]="item.id">{{ t(item.nameAr, item.nameEn) }}</option> }
          </select></label>
          <label>{{ t('العنوان', 'Title') }} <input name="title" [(ngModel)]="title" maxlength="200" required /></label>
          <label>{{ t('الوصف', 'Description') }} <textarea name="description" [(ngModel)]="description" maxlength="6000" required></textarea></label>
          <button [disabled]="newTicket.invalid || busy()">{{ t('إرسال التذكرة', 'Submit ticket') }}</button>
        </form>
      </section>
      @if (page(); as data) {
        <section>
          <h2>{{ t('تذاكر المطعم', 'Restaurant tickets') }}</h2>
          <ul>@for (item of data.items; track item.id) {
            <li><button type="button" (click)="open(item.id)" [disabled]="busy()">{{ item.title }}</button> {{ label(item.status) }}</li>
          } @empty { <li>{{ t('لا توجد تذاكر.', 'No tickets.') }}</li> }</ul>
          <button type="button" (click)="load(pageNumber - 1)" [disabled]="pageNumber <= 1 || busy()">{{ t('السابق', 'Previous') }}</button>
          <button type="button" (click)="load(pageNumber + 1)" [disabled]="pageNumber * data.pageSize >= data.totalCount || busy()">{{ t('التالي', 'Next') }}</button>
        </section>
      }
      @if (ticket(); as selected) {
        <section>
          <h2>{{ selected.title }}</h2>
          <p><bdi>{{ selected.reference }}</bdi> · {{ label(selected.status) }}</p>
          <ol>@for (entry of selected.entries ?? []; track entry.id) {
            <li><strong>{{ entry.platformActor ? t('فريق الدعم', 'Support team') : t('المطعم', 'Restaurant') }}</strong>
              <p>{{ entry.body }}</p></li>
          }</ol>
          @if (selected.status < 4) {
            <form #reply="ngForm" (ngSubmit)="act(selected,'reply')">
              <label>{{ t('رد', 'Reply') }} <textarea name="message" [(ngModel)]="message" maxlength="6000" required></textarea></label>
              <button [disabled]="reply.invalid || busy()">{{ t('إرسال الرد', 'Send reply') }}</button>
            </form>
            <form (ngSubmit)="attach(selected, fileInput)">
              <label>{{ t('مرفق نصي UTF-8 حتى 128 KiB', 'UTF-8 text attachment up to 128 KiB') }}
                <input #fileInput type="file" accept=".txt,text/plain" />
              </label>
              <button [disabled]="busy()">{{ t('إرفاق', 'Attach') }}</button>
            </form>
          } @else {
            <button type="button" (click)="act(selected,'reopen')" [disabled]="busy()">{{ t('طلب إعادة الفتح', 'Request reopening') }}</button>
          }
          <ul>@for (file of selected.attachments ?? []; track file.id) {
            <li><button type="button" (click)="download(selected, file)" [disabled]="busy()"><bdi>{{ file.fileName }}</bdi></button></li>
          }</ul>
        </section>
      }
    </main>
  `,
  styles: [`.support{max-inline-size:72rem;margin-inline:auto;padding:1rem;overflow-wrap:anywhere}
    section{margin-block:1rem;padding:1rem;border:1px solid var(--color-border,#888);border-radius:.75rem}
    form{display:grid;gap:.8rem;margin-block:1rem;max-inline-size:38rem}label{display:grid;gap:.25rem}
    input,textarea,select{max-inline-size:100%;min-inline-size:0}button{margin-inline-end:.5rem}`],
})
export class RestaurantSupportPage {
  private http = inject(HttpClient);
  private auth = inject(AuthService);
  private locale = inject(LocaleService);
  private destroy = inject(DestroyRef);
  protected pageNumber = 1;
  protected page = signal<Page | null>(null);
  protected categories = signal<Category[]>([]);
  protected ticket = signal<Ticket | null>(null);
  protected busy = signal(false);
  protected error = signal(false);
  protected category = '';
  protected title = '';
  protected description = '';
  protected message = '';

  constructor() { this.load(1); }

  private url() { return API_BASE_URL + '/api/v1/admin/restaurants/' + this.auth.restaurantId() + '/support'; }
  protected t(ar: string, en: string) { return this.locale.locale() === 'ar' ? ar : en; }
  protected label(status: number) {
    const states = [['مفتوحة','Open'],['قيد المعالجة','In progress'],['بانتظار العميل','Waiting for customer'],
      ['بانتظار الدعم','Waiting for support'],['محلولة','Resolved'],['مغلقة','Closed']];
    return states[status] ? this.t(states[status][0], states[status][1]) : '';
  }
  protected load(page: number) {
    if (!this.auth.restaurantId()) { this.error.set(true); return; }
    this.run(forkJoin({ items: this.http.get<Page>(this.url() + '/tickets', { params: { page } }),
      categories: this.http.get<Category[]>(this.url() + '/categories') }), result => {
      this.pageNumber = page; this.page.set(result.items); this.categories.set(result.categories);
    });
  }
  protected open(id: string) { this.run(this.http.get<Ticket>(this.url() + '/tickets/' + id), value => this.ticket.set(value)); }
  protected create() {
    this.run(this.http.post<{ id: string }>(this.url() + '/tickets',
      { categoryId: this.category, title: this.title, description: this.description }), value => {
      this.title = ''; this.description = ''; this.open(value.id);
    });
  }
  protected act(ticket: Ticket, action: string) {
    this.run(this.http.post(this.url() + '/tickets/' + ticket.id + '/actions',
      { version: ticket.version, action, message: this.message }), () => { this.message = ''; this.open(ticket.id); });
  }
  protected attach(ticket: Ticket, input: HTMLInputElement) {
    const file = input.files?.[0];
    if (!file || file.size > 128 * 1024 || !file.name.toLowerCase().endsWith('.txt')) { this.error.set(true); return; }
    const body = new FormData(); body.append('file', file);
    this.run(this.http.post(this.url() + '/tickets/' + ticket.id + '/attachments', body), () => {
      input.value = ''; this.open(ticket.id);
    });
  }
  protected download(ticket: Ticket, file: { id: string; fileName: string }) {
    this.run(this.http.get(this.url() + '/tickets/' + ticket.id + '/attachments/' + file.id,
      { observe: 'response', responseType: 'blob' }), (result: HttpResponse<Blob>) => {
      if (!result.body) return;
      const url = URL.createObjectURL(result.body);
      const link = document.createElement('a'); link.href = url; link.download = file.fileName; link.click();
      setTimeout(() => URL.revokeObjectURL(url), 0);
    });
  }
  private run<T>(request: Observable<T>, done: (value: T) => void) {
    if (this.busy()) return;
    this.busy.set(true); this.error.set(false);
    request.pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: value => { this.busy.set(false); done(value); },
      error: () => { this.busy.set(false); this.error.set(true); },
    });
  }
}
