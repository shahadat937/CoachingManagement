import { AccessFacade, AccessRoleOption } from '../../../core/access/access.facade';
import { AccessDirective } from '../../../core/access/access.directive';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, HostListener, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { AuthFacade } from '../../../core/auth/auth.facade';
import { I18nService } from '../../../core/i18n/i18n.service';
import { SystemAccessApi } from '../data/system-access.api';
import { AccountProfile, CreateUserRequest, SystemRole, SystemUser, UpdateUserRequest, UserFilters } from '../data/system-access.models';
import { accessProblem, ambiguousAccess, linkedProfileId, requiresProfile } from '../access.helpers';

interface UserDraft { email: string; fullName: string; role: SystemRole; password: string; profileId: string; }
type PendingOperation =
  | { kind: 'create'; body: CreateUserRequest }
  | { kind: 'update'; id: string; body: UpdateUserRequest }
  | { kind: 'status'; id: string; revision: number; active: boolean }
  | { kind: 'password'; id: string; revision: number; password: string };

@Component({ selector: 'app-users-page', standalone: true, imports: [AccessDirective, FormsModule], changeDetection: ChangeDetectionStrategy.OnPush, templateUrl: './users-page.component.html', styleUrl: '../access-shared.scss' })
export class UsersPageComponent {
  readonly access = inject(AccessFacade);
  readonly i18n = inject(I18nService);
  private readonly api = inject(SystemAccessApi);
  private readonly auth = inject(AuthFacade);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute, { optional: true });
  private searchSelectionVersion = 0;
  readonly roleOptions = signal<AccessRoleOption[]>([]);
  readonly roles = computed(() => {
    const names = this.roleOptions().filter((role) => role.isActive).map((role) => role.name);
    const selected = this.selected();
    return selected && !names.includes(selected.role) ? [...names, selected.role] : names;
  });
  readonly users = signal<SystemUser[]>([]);
  readonly selected = signal<SystemUser | null>(null);
  readonly draft = signal<UserDraft>(emptyDraft());
  readonly loading = signal(false);
  readonly failed = signal(false);
  readonly busy = signal(false);
  readonly uncertain = signal(false);
  readonly error = signal<string | null>(null);
  readonly success = signal<string | null>(null);
  readonly profiles = signal<AccountProfile[]>([]);
  readonly chosenProfile = signal<AccountProfile | null>(null);
  readonly profileLoading = signal(false);
  readonly profileFailed = signal(false);
  readonly profileSearched = signal(false);
  readonly newPassword = signal('');
  readonly confirmActive = signal<boolean | null>(null);
  readonly page = signal(1);
  readonly pageSize = 10;
  readonly totalPages = computed(() => Math.max(1, Math.ceil(this.users().length / this.pageSize)));
  readonly visibleUsers = computed(() => this.users().slice((this.page() - 1) * this.pageSize, this.page() * this.pageSize));
  readonly locked = computed(() => this.busy() || this.uncertain());
  readonly isSelf = computed(() => this.selected()?.id === this.auth.session()?.user.id);
  readonly needsProfile = computed(() => requiresProfile(this.baseRole(this.draft().role)));
  readonly profileDirty = computed(() => JSON.stringify(this.draft()) !== JSON.stringify(this.selected() ? userDraft(this.selected()!) : emptyDraft()));
  readonly dirty = computed(() => this.profileDirty() || !!this.newPassword());
  search = '';
  filterRole = '';
  filterActive = 'true';
  profileQuery = '';
  private filters: UserFilters = { isActive: true };
  private listVersion = 0;
  private profileVersion = 0;
  private attempt: PendingOperation | null = null;

  constructor() {
    this.loadUsers();
    this.access.roleOptions().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (roles) => this.roleOptions.set(roles),
      error: (error: unknown) => this.fail(error),
    });
    this.route?.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const id = params.get('userId'), version = ++this.searchSelectionVersion;
      if (!id) return;
      if (!/^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i.test(id) || !this.access.can('user-accounts.view')) { this.showError('systemAccess.error.request'); return; }
      if (this.locked() || !this.mayDiscard()) return;
      const owner = this.auth.session()?.user.id;
      const draftBeforeLoad = JSON.stringify(this.draft()) + this.newPassword();
      this.api.get(id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: (user) => {
          if (version !== this.searchSelectionVersion || owner !== this.auth.session()?.user.id || !this.access.can('user-accounts.view') || this.locked()
            || draftBeforeLoad !== JSON.stringify(this.draft()) + this.newPassword()) return;
          this.setSelection(user); this.clearFeedback();
        },
        error: (error: unknown) => { if (version === this.searchSelectionVersion) this.fail(error); },
      });
    });
  }
  baseRole(role: string): string { return this.roleOptions().find((option) => option.name === role)?.baseRole ?? (this.selected()?.role === role ? this.selected()?.baseRole : undefined) ?? role; }

  roleLabel(role: string): string { const key = role === 'Staff' ? 'systemAccess.officeStaff' : 'roles.' + role; const label = this.i18n.t(key); return label === key ? role : label; }
  setDraft(field: keyof UserDraft, value: string): void {
    if (this.locked() || this.newPassword()) return;
    if (field === 'role') {
      if (this.isSelf()) return;
      const role = value as SystemRole;
      if (!this.roles().includes(role)) return;
      this.draft.update((draft) => ({ ...draft, role, profileId: '' }));
      this.profiles.set([]); this.chosenProfile.set(null); this.profileQuery = ''; ++this.profileVersion;
      this.profileLoading.set(false); this.profileFailed.set(false); this.profileSearched.set(false);
    } else if (field !== 'email' || !this.selected()) this.draft.update((draft) => ({ ...draft, [field]: value }));
  }

  applyFilters(): void {
    if (this.locked()) return;
    this.filters = { ...(this.search.trim() ? { search: this.search.trim() } : {}), ...(this.filterRole ? { role: this.filterRole } : {}), ...(this.filterActive ? { isActive: this.filterActive === 'true' } : {}) };
    this.page.set(1); this.loadUsers();
  }
  loadUsers(): void {
    if (this.locked()) return;
    const version = ++this.listVersion;
    this.loading.set(true); this.failed.set(false);
    this.api.list(this.filters).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (users) => {
        if (version !== this.listVersion) return;
        this.users.set(users); this.page.set(Math.min(this.page(), this.totalPages())); this.loading.set(false);
        const selected = this.selected();
        const refreshed = selected && !this.dirty() ? users.find((user) => user.id === selected.id) : undefined;
        if (refreshed) this.setSelection(refreshed);
      },
      error: (error: unknown) => { if (version === this.listVersion) { this.loading.set(false); this.failed.set(true); this.fail(error); } },
    });
  }
  changePage(page: number): void { if (!this.locked() && page >= 1 && page <= this.totalPages()) this.page.set(page); }
  select(user: SystemUser): void {
    if (this.locked() || !this.mayDiscard()) return;
    this.setSelection(user); this.clearFeedback();
  }
  startCreate(): void {
    if (!(this.access.can('user-accounts.create'))) return; if (!this.locked() && this.mayDiscard()) { this.setSelection(null); this.clearFeedback(); } }
  discard(): void { if (!this.locked()) { this.setSelection(this.selected()); this.error.set(null); } }
  private setSelection(user: SystemUser | null): void {
    this.selected.set(user); this.draft.set(user ? userDraft(user) : emptyDraft()); this.newPassword.set('');
    this.chosenProfile.set(null); this.profiles.set([]); this.profileQuery = ''; this.confirmActive.set(null);
    ++this.profileVersion; this.profileLoading.set(false); this.profileFailed.set(false); this.profileSearched.set(false); this.attempt = null;
  }

  findProfiles(): void {
    if (this.locked() || !this.needsProfile()) return;
    const search = this.profileQuery.trim();
    if (search.length < 2 || search.length > 100) { this.showError('systemAccess.error.search'); return; }
    const role = this.draft().role, version = ++this.profileVersion;
    this.profileLoading.set(true); this.profileFailed.set(false); this.profileSearched.set(true); this.profiles.set([]);
    this.api.profiles(role, search).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (profiles) => { if (version === this.profileVersion && role === this.draft().role) { this.profiles.set(profiles); this.profileLoading.set(false); } },
      error: (error: unknown) => { if (version === this.profileVersion) { this.profileLoading.set(false); this.profileFailed.set(true); this.fail(error, 'systemAccess.error.profiles'); } },
    });
  }
  chooseProfile(profile: AccountProfile): void {
    if (this.locked() || !profile.isActive) return;
    this.chosenProfile.set(profile); this.draft.update((draft) => ({ ...draft, profileId: profile.id, fullName: profile.fullName }));
    this.profiles.set([]); this.profileQuery = ''; ++this.profileVersion; this.profileLoading.set(false);
  }
  clearProfile(): void { if (!this.locked()) { this.chosenProfile.set(null); this.draft.update((draft) => ({ ...draft, profileId: '' })); } }

  save(): void {
    if (!(this.access.can(this.selected() ? 'user-accounts.edit' : 'user-accounts.create'))) return;
    if (this.busy()) return;
    if (this.uncertain()) { this.runAttempt(); return; }
    const draft = this.draft(), selected = this.selected();
    if (selected && !this.profileDirty()) return;
    const name = draft.fullName.trim();
    if (name.length < 2 || name.length > 200 || !this.roles().includes(draft.role)) { this.showError('systemAccess.error.name'); return; }
    if (!selected && (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(draft.email.trim()) || draft.email.trim().length > 320 || draft.password.length < 12 || draft.password.length > 128)) { this.showError('systemAccess.error.credentials'); return; }
    if (selected && this.isSelf() && draft.role !== selected.role) { this.showError('systemAccess.error.self'); return; }
    const retainingLegacy = !!selected && selected.role === draft.role && !linkedProfileId(selected) && !draft.profileId;
    if (requiresProfile(this.baseRole(draft.role)) && !draft.profileId && !retainingLegacy) { this.showError('systemAccess.error.profile'); return; }
    const profile = { fullName: name, role: draft.role, studentId: this.baseRole(draft.role) === 'Student' ? draft.profileId || null : null, staffId: this.baseRole(draft.role) === 'Teacher' || this.baseRole(draft.role) === 'Staff' ? draft.profileId || null : null };
    this.attempt = selected ? { kind: 'update', id: selected.id, body: { ...profile, revision: selected.revision } }
      : { kind: 'create', body: { ...profile, email: draft.email.trim().toLowerCase(), password: draft.password } };
    this.runAttempt();
  }

  askStatus(active: boolean): void {
    if (!(this.access.can('user-accounts.status'))) return; if (!this.locked() && this.selected() && !this.isSelf() && this.mayDiscard()) this.confirmActive.set(active); }
  saveStatus(): void {
    if (!(this.access.can('user-accounts.status'))) return;
    const user = this.selected(), active = this.confirmActive();
    if (this.locked() || !user || active === null || this.isSelf()) return;
    this.attempt = { kind: 'status', id: user.id, revision: user.revision, active }; this.runAttempt();
  }
  resetPassword(): void {
    if (!(this.access.can('user-accounts.edit'))) return;
    if (this.locked() || !this.selected()) return;
    if (this.draftChanged()) { this.showError('systemAccess.error.unsaved'); return; }
    const password = this.newPassword();
    if (password.length < 12 || password.length > 128) { this.showError('systemAccess.error.password'); return; }
    this.attempt = { kind: 'password', id: this.selected()!.id, revision: this.selected()!.revision, password };
    this.runAttempt();
  }
  retry(): void { if (this.uncertain() && !this.busy()) this.runAttempt(); }
  private runAttempt(): void {
    const attempt = this.attempt;
    if (!attempt || this.busy()) return;
    if (!this.access.can('user-accounts.' + (attempt.kind === 'create' ? 'create' : attempt.kind === 'status' ? 'status' : 'edit'))) return;
    const wasUncertain = this.uncertain();
    this.busy.set(true); this.clearFeedback(); ++this.listVersion; this.loading.set(false); ++this.profileVersion; this.profileLoading.set(false);
    const operation = attempt.kind === 'create' ? this.api.create(attempt.body)
      : attempt.kind === 'update' ? this.api.update(attempt.id, attempt.body)
      : attempt.kind === 'status' ? this.api.setActive(attempt.id, attempt.revision, attempt.active)
      : this.api.resetPassword(attempt.id, { revision: attempt.revision, newPassword: attempt.password });
    operation.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (user) => {
        this.busy.set(false); this.uncertain.set(false); this.attempt = null;
        const changedSelf = (attempt.kind === 'password' || attempt.kind === 'update') && user.id === this.auth.session()?.user.id;
        if (changedSelf) { this.endCurrentSession('account-updated'); return; }
        this.setSelection(user); this.success.set(this.i18n.t(attempt.kind === 'password' ? 'systemAccess.passwordSaved' : 'systemAccess.saved'));
        this.loadUsers();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const uncertain = ambiguousAccess(error) || (wasUncertain && error instanceof HttpErrorResponse && error.status === 409);
        const changedSelf = (attempt.kind === 'password' || attempt.kind === 'update') && attempt.id === this.auth.session()?.user.id;
        if (changedSelf && uncertain) { this.endCurrentSession('account-change-unconfirmed'); return; }
        this.uncertain.set(uncertain);
        if (!uncertain) this.attempt = null;
        this.fail(error, uncertain ? 'systemAccess.error.uncertain' : 'systemAccess.error.request');
      },
    });
  }

  resolveAttempt(): void {
    const attempt = this.attempt;
    if (!attempt || !this.uncertain() || this.busy()) return;
    this.busy.set(true); this.error.set(null);
    const email = attempt.kind === 'create' ? attempt.body.email : this.selected()?.email;
    this.api.list({ search: (email ?? '').slice(0, 100) }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (users) => {
        this.busy.set(false);
        const found = attempt.kind === 'create' ? users.find((user) => user.email.toLowerCase() === attempt.body.email.toLowerCase()) : users.find((user) => user.id === attempt.id);
        if (!found) { this.showError('systemAccess.error.notConfirmed'); return; }
        const matches = attempt.kind === 'create' || attempt.kind === 'update' ? found.fullName === attempt.body.fullName && found.role === attempt.body.role && found.studentId === attempt.body.studentId && found.staffId === attempt.body.staffId
          : attempt.kind === 'status' ? found.isActive === attempt.active : false;
        const revision = attempt.kind === 'create' ? -1 : attempt.kind === 'update' ? attempt.body.revision : attempt.revision;
        if (matches || found.revision > revision) {
          this.uncertain.set(false); this.attempt = null; this.setSelection(found); this.loadUsers();
          if (attempt.kind === 'password') this.showError('systemAccess.error.passwordCheck');
          else if (!matches) this.showError('systemAccess.error.changed');
          else this.success.set(this.i18n.t(attempt.kind === 'create' ? 'systemAccess.accountFound' : 'systemAccess.saved'));
        } else this.showError('systemAccess.error.notConfirmed');
      },
      error: (error: unknown) => { this.busy.set(false); this.fail(error); },
    });
  }

  private endCurrentSession(notice: 'account-updated' | 'account-change-unconfirmed'): void {
    this.busy.set(false); this.uncertain.set(false); this.attempt = null;
    this.setSelection(null); this.error.set(null); this.success.set(null);
    this.auth.logout();
    void this.router.navigate(['/login'], { queryParams: { returnUrl: '/users', notice } });
  }
  canLeavePage(): boolean { if (this.auth.session() === null) return true; if (this.locked()) { this.showError('systemAccess.error.uncertain'); return false; } return this.mayDiscard(); }
  @HostListener('window:beforeunload', ['$event']) beforeUnload(event: BeforeUnloadEvent): void { if (this.auth.session() !== null && (this.locked() || this.dirty())) { event.preventDefault(); event.returnValue = ''; } }
  clearFeedback(): void { this.error.set(null); this.success.set(null); }
  private draftChanged(): boolean { return JSON.stringify(this.draft()) !== JSON.stringify(this.selected() ? userDraft(this.selected()!) : emptyDraft()); }
  private mayDiscard(): boolean { if (this.dirty()) { this.showError('systemAccess.error.unsaved'); return false; } return true; }
  private showError(key: string): void { this.success.set(null); this.error.set(this.i18n.t(key)); }
  private fail(error: unknown, fallback = 'systemAccess.error.request'): void { this.success.set(null); this.error.set(this.i18n.errorMessage(accessProblem(error), fallback)); }
}
function emptyDraft(): UserDraft { return { email: '', fullName: '', role: 'Student', password: '', profileId: '' }; }
function userDraft(user: SystemUser): UserDraft { return { email: user.email, fullName: user.fullName, role: user.role, password: '', profileId: linkedProfileId(user) }; }
