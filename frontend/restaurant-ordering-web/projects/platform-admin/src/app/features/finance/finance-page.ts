import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { finalize, firstValueFrom, forkJoin } from 'rxjs';
import { PlatformAuthentication } from '../../core/auth/platform-access';
import { PlatformLocale } from '../../core/localization/platform-locale';
import { PlatformDialog, PlatformState } from '../../shared/design/platform-ui';

const api = '/api/v1/platform/finance';
type Kind = 'invoices' | 'payments' | 'customers' | 'financial-reports';
interface Entry { id: string; kind: number; currency: string; amount: number; reason: string; occurredUtc: string }
interface Line { description: string; quantity: number; unitPrice: number; fixedDiscount: number; percentDiscount: number; taxRate: number }
interface InvoiceLine extends Line { id: string; discount: number; tax: number; total: number }
interface Row {
  id: string;
  version: string;
  subscriptionId: string;
  customerId: string;
  restaurantId: string;
  currency: string;
  number?: string;
  reference?: string;
  method?: string;
  internalNote?: string;
  customerName?: string;
  customerEmail?: string;
  planName?: string;
  total?: number;
  amount?: number;
  dueOn?: string;
  issuedUtc?: string;
  paidOn?: string;
  lifecycle?: number;
  lines?: InvoiceLine[];
}
interface Detail {
  invoice?: Row;
  payment?: Row;
  customerId?: string;
  status?: string;
  paid?: number;
  outstanding?: number;
  credited?: number;
  allocated?: number;
  refunded?: number;
  available?: number | null;
  requiresReview?: boolean;
  openingCredit?: { approvedAmount: number; evidenceReference: string; reason: string; reviewedUtc: string };
  entries: Entry[];
  history: { id: string; action: string; actorId: string; occurredUtc: string }[];
}
interface Page { items: Row[]; totalCount: number; pageSize: number }
interface StatementRow { id: string; day: string; kind: string; currency: string; amount: number; reference: string }
interface ReportRow { metric: string; group: string; currency: string; amount: number }
interface Totals { currency: string; invoiced: number; collected: number; refunded: number;
  outstanding: number; overdue: number; customerCredit: number }
type Command = 'create' | 'issue' | 'void' | 'allocations' | 'refunds' | 'credit-notes' | 'allocation-reversals' | 'verify-opening-credit';

@Component({
  imports: [FormsModule, RouterLink, PlatformDialog, PlatformState],
  templateUrl: './finance-page.html',
  styleUrl: './finance-page.scss',
})
export class FinancePage {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly locale = inject(PlatformLocale);
  private readonly auth = inject(PlatformAuthentication);
  private readonly destroy = inject(DestroyRef);
  protected readonly kind = this.route.snapshot.data['financeKind'] as Kind;
  protected readonly id = this.route.snapshot.paramMap.get('id');
  protected readonly customerId = this.route.snapshot.paramMap.get('customerId');
  protected readonly subscriptionFilter = signal<string | null>(null);
  protected readonly results = signal<Page | null>(null);
  protected readonly statement = signal<StatementRow[]>([]);
  protected readonly report = signal<ReportRow[]>([]);
  protected readonly totals = signal<Totals[]>([]);
  protected readonly paymentMethods = signal<string[]>([]);
  protected readonly detail = signal<Detail | null>(null);
  protected readonly loading = signal(false);
  protected readonly saving = signal(false);
  protected readonly exporting = signal(false);
  protected readonly failed = signal(false);
  protected readonly mutationError = signal('');
  protected readonly page = signal(1);
  protected readonly command = signal<Command>('create');
  protected search = '';
  protected currency = '';
  protected paymentCurrency = '';
  protected subscription = '';
  protected from = new Date(Date.now() - 30 * 86400000).toISOString().slice(0, 10);
  protected through = new Date().toISOString().slice(0, 10);
  protected date = this.through;
  protected reference = '';
  protected method = '';
  protected internalNote = '';
  protected amount: number | null = null;
  protected reason = '';
  protected openingEvidence = '';
  protected targetId = '';
  protected reversalId = '';
  protected lines: Line[] = [this.newLine()];
  private submitted?: { fingerprint: string; key: string; path: string; body: object };

  constructor() {
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroy)).subscribe(params => {
      this.subscriptionFilter.set(params.get('subscriptionId'));
      this.subscription = this.subscriptionFilter() ?? '';
      this.load(1);
    });
    if (this.kind === 'payments' && !this.id && this.may('create')) this.loadMethods();
  }

  protected loadMethods(): void {
    this.http.get<string[]>(api + '/payment-methods').pipe(takeUntilDestroyed(this.destroy))
      .subscribe({ next: methods => this.paymentMethods.set(methods),
        error: () => this.mutationError.set(this.t('تعذّر تحميل طرق الدفع.', 'Unable to load payment methods.')) });
  }

  protected t(ar: string, en: string): string { return this.locale.language() === 'ar' ? ar : en; }
  protected may(action: string): boolean { return this.auth.user()?.permissions.includes('platform.finance.' + action) ?? false; }
  protected money(amount: number, currency: string): string {
    return new Intl.NumberFormat(this.locale.language(), { style: 'currency', currency, maximumFractionDigits: 4 }).format(amount);
  }
  protected localTimestamp(utc: string): string {
    const instant = new Date(/[zZ]|[+-]\d{2}:\d{2}$/.test(utc) ? utc : utc + 'Z');
    return new Intl.DateTimeFormat(this.locale.language(), { dateStyle: 'medium', timeStyle: 'short' }).format(instant);
  }
  protected label(kind: string | number): string {
    const labels: Record<string, [string, string]> = {
      invoice: ['فاتورة', 'Invoice'], payment: ['دفعة', 'Payment'], draft: ['مسودة', 'Draft'], void: ['ملغاة', 'Void'],
      invoiceVoid: ['إلغاء فاتورة', 'Invoice void'],
      paid: ['مدفوعة', 'Paid'], overdue: ['متأخرة', 'Overdue'], partiallyPaid: ['مدفوعة جزئياً', 'Partially paid'],
      unpaid: ['غير مدفوعة', 'Unpaid'], Allocation: ['تخصيص', 'Allocation'], AllocationReversal: ['عكس تخصيص', 'Allocation reversal'],
      Refund: ['استرداد', 'Refund'], CreditNote: ['إشعار دائن', 'Credit note'],
      receiptsByDay: ['مقبوضات حسب اليوم', 'Receipts by day'], refundsByDay: ['استردادات حسب اليوم', 'Refunds by day'],
      netAllocatedByPlan: ['صافي التخصيص حسب الباقة', 'Net allocations by plan'],
      '0': ['تخصيص', 'Allocation'], '1': ['عكس تخصيص', 'Allocation reversal'],
      '2': ['استرداد', 'Refund'], '3': ['إشعار دائن', 'Credit note'],
    };
    return labels[kind] ? this.t(...labels[kind]) : String(kind);
  }

  protected load(page = this.page()): void {
    if (this.loading()) return;
    this.page.set(page);
    this.loading.set(true);
    this.failed.set(false);
    const options = { params: this.filters() };
    const done = () => this.loading.set(false);
    const error = () => this.failed.set(true);
    if (this.kind === 'financial-reports') {
      this.http.get<ReportRow[]>(api + '/report', options).pipe(takeUntilDestroyed(this.destroy), finalize(done))
        .subscribe({ next: result => this.report.set(result), error });
    } else if (this.customerId) {
      forkJoin({
        rows: this.http.get<StatementRow[]>(this.statementUrl(), options),
        totals: this.http.get<Totals[]>(api + '/totals', { params: { customerId: this.customerId } }),
      }).pipe(takeUntilDestroyed(this.destroy), finalize(done))
        .subscribe({ next: ({ rows, totals }) => { this.statement.set(rows); this.totals.set(totals); }, error });
    } else if (this.id) {
      this.http.get<Detail>(`${api}/${this.kind}/${this.id}`).pipe(takeUntilDestroyed(this.destroy), finalize(done))
        .subscribe({ next: detail => this.detail.set(detail), error });
    } else {
      this.http.get<Page>(`${api}/${this.kind}`, options).pipe(takeUntilDestroyed(this.destroy), finalize(done))
        .subscribe({ next: results => this.results.set(results), error });
    }
  }

  protected start(dialog: PlatformDialog, command: Command): void {
    if (this.saving()) return;
    this.command.set(command);
    this.mutationError.set('');
    dialog.open();
  }

  protected addLine(): void { this.lines.push(this.newLine()); }
  protected print(): void { window.print(); }

  protected exportStatement(): void {
    const report = this.kind === 'financial-reports';
    this.download((report ? api + '/report' : this.statementUrl()) + '.csv',
      report ? 'financial-report.csv' : 'customer-statement.csv', this.filters());
  }

  protected downloadInvoice(): void {
    const invoice = this.detail()?.invoice;
    if (!invoice?.issuedUtc || !this.may('export')) return;
    const language = this.locale.language();
    this.download(`${api}/invoices/${invoice.id}/pdf`, `${invoice.number}-${language}.pdf`,
      new HttpParams().set('language', language));
  }

  private download(path: string, filename: string, params: HttpParams): void {
    if (this.exporting()) return;
    this.exporting.set(true);
    this.mutationError.set('');
    this.http.get(path, { params, responseType: 'blob' })
      .pipe(takeUntilDestroyed(this.destroy), finalize(() => this.exporting.set(false)))
      .subscribe({
        next: data => {
          const url = URL.createObjectURL(data);
          const link = document.createElement('a');
          link.href = url;
          link.download = filename;
          link.click();
          setTimeout(() => URL.revokeObjectURL(url), 1000);
        },
        error: () => this.mutationError.set(this.t('تعذّر التصدير.', 'Export failed.')),
      });
  }

  protected async submit(dialog: PlatformDialog): Promise<void> {
    if (this.saving()) return;
    this.saving.set(true);
    this.mutationError.set('');
    const command = this.command();
    try {
      const fingerprint = JSON.stringify([command, this.subscription, this.date, this.lines, this.paymentCurrency,
        this.reference, this.targetId, this.reversalId, this.amount, this.reason, this.method, this.internalNote, this.openingEvidence]);
      if (this.submitted?.fingerprint !== fingerprint) {
        const [path, body] = await this.request();
        this.submitted = { fingerprint, key: crypto.randomUUID(), path, body: structuredClone(body) };
      }
      this.http.post<{ id: string }>(api + this.submitted.path, this.submitted.body, {
        headers: { 'X-Platform-Request': '1', 'Idempotency-Key': this.submitted.key },
      }).pipe(takeUntilDestroyed(this.destroy), finalize(() => this.saving.set(false)))
        .subscribe({
          next: result => {
            this.submitted = undefined;
            dialog.close();
            if (command === 'create') void this.router.navigate(['/admin', this.kind, result.id]);
            else this.load();
          },
          error: error => this.showMutationError(error),
        });
    } catch (error) {
      this.saving.set(false);
      this.showMutationError(error);
    }
  }

  private showMutationError(error: unknown): void {
    if (error instanceof HttpErrorResponse && error.status === 409) this.submitted = undefined;
    this.mutationError.set(error instanceof HttpErrorResponse && error.status === 409
      ? this.t('راجع المبلغ والرصيد وآخر نسخة للسجل، ثم أعد المحاولة.', 'Check the amount, balance and latest record version, then retry.')
      : this.t('تعذّر حفظ العملية.', 'Unable to save the transaction.'));
  }

  private async request(): Promise<[string, object]> {
    const command = this.command();
    const detail = this.detail();
    if (command === 'create') return this.kind === 'invoices'
      ? ['/invoices', { subscriptionId: this.subscription, dueOn: this.date, lines: this.lines }]
      : [`/subscriptions/${encodeURIComponent(this.subscription)}/payments`,
         { amount: this.amount, currency: this.paymentCurrency, reference: this.reference, paidOn: this.date,
           method: this.method, internalNote: this.internalNote || null }];
    if (command === 'issue' || command === 'void') return [
      `/invoices/${this.id}/${command}`, { version: detail?.invoice?.version, reason: this.reason },
    ];
    if (command === 'verify-opening-credit') return [
      `/payments/${this.id}/${command}`, { version: detail?.payment?.version, reason: this.reason,
        approvedAmount: this.amount, evidenceReference: this.openingEvidence },
    ];
    let invoice = detail?.invoice;
    let payment = detail?.payment;
    if (command === 'allocations' || command === 'allocation-reversals') {
      const target = invoice ? 'payments' : 'invoices';
      const linked = await firstValueFrom(this.http.get<Detail>(`${api}/${target}/${encodeURIComponent(this.targetId)}`)
        .pipe(takeUntilDestroyed(this.destroy)));
      invoice ??= linked.invoice;
      payment ??= linked.payment;
    }
    return [`/${command}`, {
      invoiceId: invoice?.id, invoiceVersion: invoice?.version, paymentId: payment?.id, paymentVersion: payment?.version,
      reversesEntryId: command === 'allocation-reversals' ? this.reversalId : null, amount: this.amount, reason: this.reason,
    }];
  }

  private filters(): HttpParams {
    let params = new HttpParams().set('page', this.page()).set('search', this.search.trim())
      .set('currency', this.currency.trim().toUpperCase());
    const subscriptionId = this.subscriptionFilter();
    if (subscriptionId) params = params.set('subscriptionId', subscriptionId);
    return this.customerId || this.kind === 'financial-reports' ? params.set('from', this.from).set('through', this.through) : params;
  }
  private statementUrl(): string { return `${api}/customers/${this.customerId}/statement`; }
  private newLine(): Line {
    return { description: '', quantity: 1, unitPrice: 0, fixedDiscount: 0, percentDiscount: 0, taxRate: 0 };
  }
}
