import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { finalize, forkJoin, of } from 'rxjs';
import { PlatformAuthentication } from '../../core/auth/platform-access';
import { PlatformLocale } from '../../core/localization/platform-locale';
import { PlatformState } from '../../shared/design/platform-ui';

const api = '/api/v1/platform/team';
interface Member { id: string; email: string; displayName?: string; isActive: boolean; lastLoginUtc?: string; twoFactorEnabled?: boolean; lockoutEnd?: string }
interface Detail extends Member {
  mailEnabled: boolean;
  version: string;
  profile?: { roles: string[]; permissions: string[] };
  assignedRoles: { id: string; name: string; isDisabled: boolean }[];
  sessions: { id: string; expiresAtUtc: string }[];
  audit?: { id: string; action: string; occurredUtc: string; actorId: string; correlationId: string }[];
}
interface Role { id: string; name: string; version: string; isCustom: boolean; isDisabled: boolean; permissions: string[]; members: number }
interface Page<T> { items: T[]; totalCount: number; pageSize: number }

@Component({
  imports: [FormsModule, PlatformState],
  templateUrl: './team-page.html',
  styleUrl: './team-page.scss',
})
export class TeamPage {
  private readonly http = inject(HttpClient);
  private readonly locale = inject(PlatformLocale);
  private readonly auth = inject(PlatformAuthentication);
  private readonly destroy = inject(DestroyRef);
  protected readonly page = signal<Page<Member> | null>(null);
  protected readonly selected = signal<Detail | null>(null);
  protected readonly roles = signal<Role[]>([]);
  protected readonly catalog = signal<string[]>([]);
  protected readonly permissionGroups = computed(() => {
    const groups = new Map<string, string[]>();
    for (const permission of this.catalog()) {
      const key = permission.split('.').slice(1, permission.startsWith('platform.commercial.') ? 3 : 2).join('.');
      const group = groups.get(key) ?? [];
      group.push(permission);
      groups.set(key, group);
    }
    return Array.from(groups, ([module, permissions]) => ({ module, permissions }));
  });
  protected readonly busy = signal(false);
  protected readonly failed = signal(false);
  protected readonly status = signal('');
  protected readonly setupLink = signal('');
  protected readonly roleMembers = signal<Page<Member> | null>(null);
  protected readonly editingRole = signal<Role | null>(null);
  protected search = '';
  protected active = '';
  protected currentPage = 1;
  protected memberPage = 1;
  protected memberRoleId = '';
  protected email = '';
  protected newName = '';
  protected displayName = '';
  protected enabled = false;
  protected membershipRole = '';
  protected roleName = '';
  protected roleDisabled = false;
  protected permissions = new Set<string>();

  constructor() { this.load(); }

  protected t(ar: string, en: string): string { return this.locale.language() === 'ar' ? ar : en; }
  protected may(permission: string): boolean { return this.auth.user()?.permissions.includes(permission) ?? false; }
  protected isSelf(user: Member): boolean { return user.id === this.auth.user()?.id; }
  protected roleMatcher(id: string): (role: { id: string }) => boolean { return role => role.id === id; }
  protected disabledMembership(): boolean { return this.roles().some(role => role.id === this.membershipRole && role.isDisabled); }
  protected date(value?: string): string {
    if (!value) return '—';
    return new Intl.DateTimeFormat(this.locale.language(), { dateStyle: 'medium', timeStyle: 'short' })
      .format(new Date(/Z|[+-]\d{2}:\d{2}$/.test(value) ? value : value + 'Z'));
  }
  protected load(index = this.currentPage): void {
    this.currentPage = index;
    let params = new HttpParams().set('page', index).set('search', this.search);
    if (this.active) params = params.set('active', this.active);
    this.run(forkJoin({
      page: this.http.get<Page<Member>>(api + '/users', { params }),
      roles: this.may('platform.roles.read')
        ? this.http.get<{ items: Role[]; catalog: string[] }>(api + '/roles') : of({ items: [], catalog: [] }),
    }), value => {
      this.page.set(value.page);
      this.roles.set(value.roles.items);
      this.catalog.set(value.roles.catalog);
    });
  }
  protected details(id: string): void {
    this.setupLink.set('');
    this.run(this.http.get<Detail>(api + '/users/' + id), value => {
      this.selected.set(value);
      this.displayName = value.displayName ?? '';
      this.enabled = value.isActive;
    });
  }
  protected create(): void {
    this.mutate('/users', { email: this.email, displayName: this.newName }, value => {
      this.email = '';
      this.newName = '';
      this.details(value.id);
    });
  }
  protected saveAccount(user: Detail): void {
    if (user.isActive !== this.enabled && !this.confirm()) return;
    this.mutate('/users/' + user.id, { version: user.version, displayName: this.displayName, active: this.enabled },
      () => this.details(user.id));
  }
  protected assign(user: Detail, assign: boolean): void {
    if (!this.membershipRole || !this.confirm()) return;
    this.mutate('/users/' + user.id + '/membership', { version: user.version, roleId: this.membershipRole, assign },
      () => this.details(user.id));
  }
  protected revoke(user: Detail, sessionId: string | null): void {
    if (!this.confirm()) return;
    this.mutate('/users/' + user.id + '/sessions/revoke', { version: user.version, sessionId }, () => this.details(user.id));
  }
  protected issueLink(user: Detail, byEmail = false): void {
    if (!this.confirm()) return;
    this.setupLink.set('');
    this.run(this.http.post<{ setupUrl: string | null; emailQueued: boolean }>(api + '/users/' + user.id + '/password-link',
      { version: user.version, byEmail, language: this.locale.language() }, this.headers), value => {
      this.setupLink.set(value.setupUrl ?? '');
      if (value.emailQueued) this.status.set(this.t('أضيفت الدعوة إلى قائمة انتظار البريد.', 'The invitation was queued for email.'));
    });
  }
  protected selectRole(role: Role | null, copy = false): void {
    this.editingRole.set(copy ? null : role);
    this.roleName = copy ? '' : role?.name ?? '';
    this.roleDisabled = !copy && (role?.isDisabled ?? false);
    this.permissions = new Set(role?.permissions ?? []);
    this.roleMembers.set(null);
    if (role && !copy) this.loadRoleMembers(role.id, 1);
  }
  protected loadRoleMembers(id: string, index: number): void {
    this.memberRoleId = id;
    this.memberPage = index;
    this.run(this.http.get<Page<Member>>(api + '/roles/' + id + '/members', { params: { page: index } }),
      page => this.roleMembers.set(page));
  }
  protected toggle(permission: string, checked: boolean): void {
    if (checked) this.permissions.add(permission);
    else this.permissions.delete(permission);
  }
  protected readonly assignable = (permission: string): boolean =>
    this.may(permission) && !permission.startsWith('platform.team.') && !permission.startsWith('platform.roles.');
  protected saveRole(): void {
    if (!this.confirm()) return;
    const role = this.editingRole();
    this.mutate('/roles' + (role ? '/' + role.id : ''), {
      name: this.roleName, permissions: [...this.permissions], version: role?.version, disabled: this.roleDisabled,
    }, () => { this.selectRole(null); this.load(); });
  }
  protected deleteRole(role: Role): void {
    if (!role.isCustom || role.members > 0 || !this.confirm()) return;
    this.mutate('/roles/' + role.id + '/delete', { version: role.version }, () => { this.selectRole(null); this.load(); });
  }
  private readonly headers = { headers: { 'X-Platform-Request': '1' } };
  private confirm(): boolean { return window.confirm(this.t('هل تريد تأكيد العملية؟', 'Confirm this operation?')); }
  private mutate(path: string, body: object, next: (result: { id: string }) => void): void {
    this.run(this.http.post<{ id: string }>(api + path, body, this.headers), result => {
      this.status.set(this.t('تم حفظ العملية.', 'Operation saved.'));
      next(result);
    });
  }
  private run<T>(request: import('rxjs').Observable<T>, next: (value: T) => void): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.failed.set(false);
    request.pipe(takeUntilDestroyed(this.destroy), finalize(() => this.busy.set(false))).subscribe({
      next: value => queueMicrotask(() => next(value)),
      error: (error: HttpErrorResponse) => {
        this.failed.set(true);
        this.status.set(error.status === 409 ? this.t('تغيّرت البيانات أو تعذّر حفظها. أعد التحميل.', 'Data changed or could not be saved. Reload and try again.')
          : this.t('تعذّر إكمال العملية.', 'Unable to complete the operation.'));
      },
    });
  }
}
