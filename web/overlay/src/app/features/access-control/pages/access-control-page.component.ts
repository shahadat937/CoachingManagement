import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, HostListener, Injector, ViewChild, afterNextRender, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { AccessFacade } from '../../../core/access/access.facade';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AccessControlApi } from '../data/access-control.api';
import { AccessAction, AccessFeature, AccessRole, CreateAccessRole, RoleBase, UpdateAccessRole } from '../data/access-control.models';

interface RoleDraft { name: string; baseRole: string; isActive: boolean; permissions: string[]; }
type PendingChange = { kind: 'create'; body: CreateAccessRole } | { kind: 'update'; name: string; body: UpdateAccessRole };

@Component({
  selector: 'app-access-control-page', standalone: true, imports: [FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './access-control-page.component.html', styleUrl: './access-control-page.component.scss',
})
export class AccessControlPageComponent {
  readonly i18n = inject(I18nService);
  readonly access = inject(AccessFacade);
  private readonly api = inject(AccessControlApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  @ViewChild('roleNameInput') private roleNameInput?: ElementRef<HTMLInputElement>;
  readonly actions: AccessAction[] = ['view', 'create', 'edit', 'status'];
  readonly baseRoles: RoleBase[] = ['Guardian', 'Teacher', 'Staff', 'Student', 'Accountant'];
  readonly roles = signal<AccessRole[]>([]);
  readonly features = signal<AccessFeature[]>([]);
  readonly selected = signal<AccessRole | null>(null);
  readonly creating = signal(false);
  readonly draft = signal<RoleDraft>(emptyDraft());
  readonly loading = signal(false);
  readonly failed = signal(false);
  readonly busy = signal(false);
  readonly uncertain = signal(false);
  readonly resultChecked = signal(false);
  readonly conflict = signal(false);
  readonly error = signal<string | null>(null);
  readonly success = signal<string | null>(null);
  readonly locked = computed(() => this.busy() || this.uncertain());
  readonly immutable = computed(() => this.selected()?.name === 'Admin');
  readonly permissionCount = computed(() => this.draft().permissions.length);
  readonly dirty = computed(() => {
    if (this.creating()) return snapshot(this.draft()) !== snapshot(emptyDraft());
    const selected = this.selected();
    return !!selected && snapshot(this.draft()) !== snapshot(roleDraft(selected));
  });
  readonly canEditPermissions = computed(() => !this.immutable() && (this.creating() ? this.access.can('access-control.create') : this.access.can('access-control.edit')));
  readonly canChangeStatus = computed(() => !!this.selected() && !this.selected()!.isSystem && this.access.can('access-control.status'));
  readonly canSave = computed(() => {
    if (this.locked() || this.loading() || this.failed() || this.conflict() || this.immutable()) return false;
    if (this.creating()) return this.access.can('access-control.create');
    const selected = this.selected();
    if (!selected || !this.dirty()) return false;
    if (!samePermissions(this.draft().permissions, selected.permissions) && !this.access.can('access-control.edit')) return false;
    return this.draft().isActive === selected.isActive || this.canChangeStatus();
  });
  private loadVersion = 0;
  private attempt: PendingChange | null = null;

  constructor() { this.loadDirectory(); }

  loadDirectory(preserveDraft = false): void {
    if (this.locked()) return;
    if (!preserveDraft && this.dirty() && !this.mayDiscard()) return;
    const version = ++this.loadVersion;
    const selectedName = this.selected()?.name;
    this.loading.set(true); this.failed.set(false); this.error.set(null);
    this.api.directory().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (directory) => {
        if (version !== this.loadVersion) return;
        this.loading.set(false); this.roles.set(directory.roles); this.features.set(directory.features);
        const refreshed = directory.roles.find((role) => role.name === selectedName);
        if (preserveDraft && this.selected()) {
          if (!refreshed) { this.error.set(this.i18n.t('accessControl.error.missing')); return; }
          this.selected.set(refreshed); this.conflict.set(false);
          this.success.set(this.i18n.t('accessControl.reloadedDraft'));
        } else this.setSelection(refreshed ?? directory.roles[0] ?? null);
      },
      error: (error: unknown) => {
        if (version !== this.loadVersion) return;
        this.loading.set(false); this.failed.set(true); this.showProblem(error, 'accessControl.error.load');
      },
    });
  }

  select(role: AccessRole): void {
    if (this.locked() || this.loading() || !this.mayDiscard()) return;
    ++this.loadVersion; this.setSelection(role); this.clearFeedback();
  }
  startCreate(): void {
    if (this.locked() || this.loading() || !this.access.can('access-control.create') || !this.mayDiscard()) return;
    this.selected.set(null); this.creating.set(true); this.draft.set(emptyDraft()); this.conflict.set(false); this.clearFeedback();
    afterNextRender(() => {
      const input = this.roleNameInput?.nativeElement;
      if (!this.creating() || !input) return;
      input.focus({ preventScroll: true });
      input.scrollIntoView({ behavior: 'smooth', block: 'center' });
    }, { injector: this.injector });
  }
  discard(): void {
    if (this.locked()) return;
    this.draft.set(this.selected() ? roleDraft(this.selected()!) : emptyDraft()); this.conflict.set(false); this.clearFeedback();
  }
  private setSelection(role: AccessRole | null): void {
    this.selected.set(role); this.creating.set(false); this.draft.set(role ? roleDraft(role) : emptyDraft()); this.conflict.set(false); this.attempt = null;
  }

  setName(name: string): void { if (this.creating() && this.access.can('access-control.create') && !this.locked()) this.draft.update((draft) => ({ ...draft, name })); }
  setBaseRole(baseRole: string): void {
    if (!this.creating() || !this.baseRoles.includes(baseRole as RoleBase) || !this.access.can('access-control.create') || this.locked()) return;
    this.draft.update((draft) => ({ ...draft, baseRole, permissions: baseRole === 'Student' ? draft.permissions.filter((permission) => permission === 'student-portal.view') : draft.permissions.filter((permission) => permission !== 'student-portal.view') }));
  }
  setActive(active: boolean): void { if (this.canChangeStatus() && !this.locked()) this.draft.update((draft) => ({ ...draft, isActive: active })); }
  supported(feature: AccessFeature, action: AccessAction): boolean { return feature.actions.includes(action); }
  eligible(feature: AccessFeature): boolean { return this.draft().baseRole === 'Student' ? feature.key === 'student-portal' : feature.key !== 'student-portal'; }
  checked(feature: AccessFeature, action: AccessAction): boolean { return this.draft().permissions.includes(feature.key + '.' + action); }
  toggle(feature: AccessFeature, action: AccessAction, enabled: boolean): void {
    if (!this.canEditPermissions() || this.locked() || this.loading() || this.failed() || !this.eligible(feature) || !this.supported(feature, action)) return;
    const permissions = new Set(this.draft().permissions);
    if (enabled) {
      permissions.add(feature.key + '.' + action);
      if (action !== 'view' && this.supported(feature, 'view')) permissions.add(feature.key + '.view');
    } else if (action === 'view') {
      for (const value of feature.actions) permissions.delete(feature.key + '.' + value);
    } else permissions.delete(feature.key + '.' + action);
    this.draft.update((draft) => ({ ...draft, permissions: [...permissions].sort() }));
  }
  featureAll(feature: AccessFeature): boolean { return feature.actions.every((action) => this.checked(feature, action)); }
  setFeature(feature: AccessFeature, enabled: boolean): void {
    if (!this.canEditPermissions() || this.locked() || this.loading() || this.failed() || !this.eligible(feature)) return;
    const permissions = new Set(this.draft().permissions);
    for (const action of feature.actions) enabled ? permissions.add(feature.key + '.' + action) : permissions.delete(feature.key + '.' + action);
    this.draft.update((draft) => ({ ...draft, permissions: [...permissions].sort() }));
  }
  setAll(enabled: boolean): void {
    if (!this.canEditPermissions() || this.locked() || this.loading() || this.failed()) return;
    this.draft.update((draft) => ({ ...draft, permissions: enabled ? this.features().filter((feature) => this.eligible(feature)).flatMap((feature) => feature.actions.map((action) => feature.key + '.' + action)).sort() : [] }));
  }

  save(): void {
    if (!this.canSave()) return;
    const draft = this.draft(), selected = this.selected();
    if (this.creating()) {
      const name = draft.name.trim();
      if (!/^[A-Za-z][A-Za-z0-9_-]{1,31}$/.test(name)) { this.error.set(this.i18n.t('accessControl.error.name')); return; }
      if (this.roles().some((role) => role.name.toLowerCase() === name.toLowerCase())) { this.error.set(this.i18n.t('accessControl.error.duplicate')); return; }
      this.attempt = { kind: 'create', body: { name, baseRole: draft.baseRole as RoleBase, permissions: [...draft.permissions].sort() } };
    } else if (selected) this.attempt = { kind: 'update', name: selected.name, body: { revision: selected.revision, permissions: [...draft.permissions].sort(), isActive: draft.isActive } };
    else return;
    const attempt = this.attempt;
    this.busy.set(true); this.clearFeedback(); ++this.loadVersion;
    const request = attempt.kind === 'create' ? this.api.create(attempt.body) : this.api.update(attempt.name, attempt.body);
    request.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (role) => this.acceptSaved(role),
      error: (error: unknown) => {
        this.busy.set(false);
        if (ambiguous(error)) { this.uncertain.set(true); this.resultChecked.set(false); this.error.set(this.i18n.t('accessControl.error.uncertain')); return; }
        this.attempt = null;
        if (error instanceof HttpErrorResponse && error.status === 409) this.conflict.set(!this.creating());
        this.showProblem(error, this.conflict() ? 'accessControl.error.conflict' : 'accessControl.error.save');
      },
    });
  }

  checkSavedResult(): void {
    const attempt = this.attempt;
    if (!attempt || !this.uncertain() || this.busy()) return;
    this.busy.set(true); this.error.set(null);
    this.api.directory().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (directory) => {
        this.busy.set(false); this.resultChecked.set(true); this.roles.set(directory.roles); this.features.set(directory.features);
        const role = directory.roles.find((item) => item.name.toLowerCase() === (attempt.kind === 'create' ? attempt.body.name : attempt.name).toLowerCase());
        const matches = !!role && samePermissions(role.permissions, attempt.body.permissions)
          && (attempt.kind === 'create' ? role.baseRole === attempt.body.baseRole && role.isActive : role.isActive === attempt.body.isActive && role.revision > attempt.body.revision);
        if (role && matches) { this.acceptSaved(role); return; }
        this.error.set(this.i18n.t('accessControl.error.notConfirmed'));
      },
      error: (error: unknown) => { this.busy.set(false); this.showProblem(error, 'accessControl.error.check'); },
    });
  }
  continueAfterCheck(): void {
    if (this.busy() || !this.uncertain() || !this.resultChecked()) return;
    if (!window.confirm(this.i18n.t('accessControl.confirmUnconfirmed'))) return;
    this.uncertain.set(false); this.attempt = null; this.conflict.set(!!this.selected());
    this.error.set(this.i18n.t('accessControl.reviewBeforeRetry'));
  }
  private acceptSaved(role: AccessRole): void {
    this.busy.set(false); this.uncertain.set(false); this.attempt = null;
    this.roles.update((roles) => [...roles.filter((item) => item.name !== role.name), role].sort((a, b) => a.name.localeCompare(b.name)));
    this.setSelection(role); this.success.set(this.i18n.t('accessControl.saved'));
    this.access.refresh().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ error: () => this.error.set(this.i18n.t('accessControl.error.refreshAccess')) });
  }
  roleLabel(role: AccessRole): string { return role.isSystem ? this.i18n.t(role.name === 'Staff' ? 'accessControl.officeStaff' : 'roles.' + role.name) : role.name; }
  featureLabel(key: string): string { return this.i18n.t('accessControl.feature.' + key); }
  baseLabel(baseRole: string): string { return this.i18n.t('accessControl.base.' + baseRole); }
  private clearFeedback(): void { this.error.set(null); this.success.set(null); }
  private showProblem(error: unknown, fallback: string): void {
    if (error instanceof HttpErrorResponse && error.status === 403) { this.error.set(this.i18n.t('accessControl.error.forbidden')); return; }
    if (error instanceof HttpErrorResponse && error.status === 409 && !this.conflict()) { this.error.set(this.i18n.t('accessControl.error.duplicate')); return; }
    this.error.set(this.i18n.t(fallback));
  }
  private mayDiscard(): boolean { return !this.dirty() || window.confirm(this.i18n.t('accessControl.confirmDiscard')); }
  canLeavePage(): boolean { return !this.locked() && this.mayDiscard(); }
  @HostListener('window:beforeunload', ['$event']) beforeUnload(event: BeforeUnloadEvent): void { if (this.dirty() || this.locked()) { event.preventDefault(); event.returnValue = ''; } }
}

function emptyDraft(): RoleDraft { return { name: '', baseRole: 'Guardian', isActive: true, permissions: [] }; }
function roleDraft(role: AccessRole): RoleDraft { return { name: role.name, baseRole: role.baseRole, isActive: role.isActive, permissions: [...role.permissions].sort() }; }
function samePermissions(a: readonly string[], b: readonly string[]): boolean { return JSON.stringify([...a].sort()) === JSON.stringify([...b].sort()); }
function snapshot(draft: RoleDraft): string { return JSON.stringify({ ...draft, permissions: [...draft.permissions].sort() }); }
function ambiguous(error: unknown): boolean { return error instanceof HttpErrorResponse && [0, 502, 503, 504].includes(error.status); }
