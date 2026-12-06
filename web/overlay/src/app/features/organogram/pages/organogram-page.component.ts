import { AccessFacade } from '../../../core/access/access.facade';
import { AccessDirective } from '../../../core/access/access.directive';
import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, HostListener, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { I18nService } from '../../../core/i18n/i18n.service';
import { OrganogramApi } from '../data/organogram.api';
import { OrgChart, OrgPosition, OrgStaffReference, SaveOrgChartRequest } from '../data/organogram.models';
import { ambiguousSave, canonicalPositions, cleanText, descendants, orderPositions, orgPrintDocument, orgProblemMessage, validatePositions } from '../organogram.helpers';

interface PositionDraft {
  id: string | null;
  title: string;
  department: string;
  parentId: string;
  staffId: string;
  sortOrder: string;
  isActive: boolean;
  notes: string;
}

@Component({
  selector: 'app-organogram-page', standalone: true, imports: [AccessDirective, FormsModule, NgTemplateOutlet],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './organogram-page.component.html', styleUrl: './organogram-page.component.scss',
})
export class OrganogramPageComponent {
  readonly access = inject(AccessFacade);
  readonly i18n = inject(I18nService);
  private readonly api = inject(OrganogramApi);
  private readonly destroyRef = inject(DestroyRef);
  readonly chart = signal<OrgChart | null>(null);
  readonly positions = signal<OrgPosition[]>([]);
  readonly loading = signal(false);
  readonly failed = signal(false);
  readonly saving = signal(false);
  readonly uncertain = signal(false);
  readonly error = signal<string | null>(null);
  readonly success = signal<string | null>(null);
  readonly draft = signal<PositionDraft>(emptyDraft());
  private readonly formBaseline = signal(JSON.stringify(emptyDraft()));
  readonly query = signal('');
  readonly showArchived = signal(false);
  readonly collapsed = signal<ReadonlySet<string>>(new Set());
  readonly zoom = signal(1);
  private readVersion = 0;
  private attempt: SaveOrgChartRequest | null = null;
  private scrollTimer: ReturnType<typeof setTimeout> | null = null;
  readonly locked = computed(() => this.loading() || this.saving() || this.uncertain());
  readonly canManage = computed(() => this.chart()?.canManage === true && ['organogram.create', 'organogram.edit', 'organogram.status'].some((permission) => this.access.can(permission)));
  readonly staff = computed(() => this.chart()?.staff ?? []);
  readonly staffMap = computed(() => new Map(this.staff().map((person) => [person.id, person])));
  readonly activePositions = computed(() => this.positions().filter((position) => position.isActive));
  readonly uniquePeople = computed(() => new Set(this.activePositions().map((position) => position.staffId).filter(Boolean)).size);
  readonly vacancies = computed(() => this.activePositions().filter((position) => !position.staffId).length);
  readonly hasDraft = computed(() => canonicalPositions(this.positions()) !== canonicalPositions(this.chart()?.positions ?? []));
  readonly formDirty = computed(() => JSON.stringify(this.draft()) !== this.formBaseline());
  readonly hasChanges = computed(() => this.hasDraft() || this.formDirty());
  readonly savedIds = computed(() => new Set((this.chart()?.positions ?? []).map((item) => item.id)));
  readonly childMap = computed(() => {
    const result = new Map<string | null, OrgPosition[]>();
    for (const position of this.activePositions()) {
      const siblings = result.get(position.parentId) ?? []; siblings.push(position); result.set(position.parentId, siblings);
    }
    for (const siblings of result.values()) siblings.sort(orderPositions);
    return result;
  });
  readonly roots = computed(() => this.childMap().get(null) ?? []);
  readonly matchingIds = computed(() => {
    const query = cleanText(this.query()).toLocaleLowerCase();
    if (!query) return new Set<string>();
    return new Set(this.activePositions().filter((position) => {
      const person = position.staffId ? this.staffMap().get(position.staffId) : undefined;
      return [position.title, position.department, person?.fullName, person?.staffNo].filter(Boolean).join(' ').toLocaleLowerCase().includes(query);
    }).map((position) => position.id));
  });
  readonly editorPositions = computed(() => this.positions().filter((position) => this.showArchived() || position.isActive).sort(orderPositions));
  readonly parentChoices = computed(() => {
    const draft = this.draft();
    const excluded = draft.id ? descendants(this.positions(), draft.id) : new Set<string>();
    if (draft.id) excluded.add(draft.id);
    return this.positions().filter((position) => !excluded.has(position.id) && (!draft.isActive || position.isActive || position.id === draft.parentId)).sort(orderPositions);
  });
  readonly staffChoices = computed(() => {
    const retained = this.chart()?.positions.find((position) => position.id === this.draft().id)?.staffId;
    return this.staff().filter((person) => person.isActive || person.id === retained)
      .sort((a, b) => a.fullName.localeCompare(b.fullName) || a.staffNo.localeCompare(b.staffNo));
  });
  readonly canPrint = computed(() => !!this.chart() && this.activePositions().length > 0 && !this.locked() && !this.failed() && !this.hasChanges());

  constructor() {
    this.destroyRef.onDestroy(() => { if (this.scrollTimer !== null) clearTimeout(this.scrollTimer); });
    this.loadChart();
  }

  loadChart(): void {
    if (this.saving() || this.uncertain()) return;
    if (this.hasChanges()) { this.showError('organogram.error.unsaved'); return; }
    const version = ++this.readVersion;
    this.loading.set(true); this.failed.set(false); this.error.set(null);
    this.api.get().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (chart) => {
        if (version !== this.readVersion) return;
        this.loading.set(false);
        if (!this.acceptChart(chart)) this.failed.set(true);
      },
      error: (error: unknown) => {
        if (version !== this.readVersion) return;
        this.loading.set(false); this.failed.set(true); this.showApiError(error, 'organogram.error.load');
      },
    });
  }

  private acceptChart(chart: OrgChart): boolean {
    if (!chart || !Array.isArray(chart.positions) || !Array.isArray(chart.staff) || !Number.isInteger(chart.revision) || chart.revision < 0
      || validatePositions(chart.positions, chart.staff, chart.positions)) { this.showError('organogram.error.invalidResponse'); return false; }
    this.chart.set({ ...chart, positions: chart.positions.map((position) => ({ ...position })) });
    this.positions.set(chart.positions.map((position) => ({ ...position })));
    this.collapsed.set(new Set()); this.uncertain.set(false); this.resetEditor(); this.attempt = null;
    return true;
  }

  setDraft<K extends keyof PositionDraft>(key: K, value: PositionDraft[K]): void {
    if (!this.access.can(this.draft().id ? key === 'isActive' ? 'organogram.status' : 'organogram.edit' : 'organogram.create')) return;
    if (this.canManage() && !this.locked()) this.draft.update((draft) => ({ ...draft, [key]: value }));
  }

  editPosition(position: OrgPosition): void {
    if (!((['organogram.edit','organogram.status']).some((permission) => this.access.can(permission)))) return;
    if (!this.canManage() || this.locked()) return;
    if (this.formDirty()) { this.showError('organogram.error.editorPending'); return; }
    const draft: PositionDraft = { id: position.id, title: position.title, department: position.department ?? '', parentId: position.parentId ?? '',
      staffId: position.staffId ?? '', sortOrder: String(position.sortOrder), isActive: position.isActive, notes: position.notes ?? '' };
    this.draft.set(draft); this.formBaseline.set(JSON.stringify(draft)); this.error.set(null);
  }

  resetEditor(): void {
    if (this.saving() || this.uncertain()) return;
    const draft = emptyDraft(); this.draft.set(draft); this.formBaseline.set(JSON.stringify(draft));
  }

  applyPosition(): boolean {
    if (!(this.access.can(this.draft().id ? ['organogram.edit','organogram.status'] : 'organogram.create'))) return false;
    if (!this.canManage() || this.locked()) return false;
    const draft = this.draft();
    if (!/^\d+$/.test(draft.sortOrder.trim())) { this.showError('organogram.error.position'); return false; }
    const position: OrgPosition = { id: draft.id ?? crypto.randomUUID(), title: cleanText(draft.title), department: cleanText(draft.department) || null,
      parentId: draft.parentId || null, staffId: draft.staffId || null, sortOrder: Number(draft.sortOrder), isActive: draft.isActive, notes: cleanText(draft.notes) || null };
    const updated = draft.id ? this.positions().map((item) => item.id === draft.id ? position : item) : [...this.positions(), position];
    const error = validatePositions(updated, this.staff(), this.chart()?.positions ?? []);
    if (error) { this.showError(error); return false; }
    this.positions.set(updated); this.resetEditor(); this.error.set(null); this.success.set(null); this.expandAll(); return true;
  }

  setPositionActive(position: OrgPosition, isActive: boolean): void {
    if (!(this.access.can('organogram.status'))) return;
    if (!this.canManage() || this.locked()) return;
    if (this.formDirty() || this.draft().id) { this.showError('organogram.error.editorPending'); return; }
    const updated = this.positions().map((item) => item.id === position.id ? { ...item, isActive } : item);
    const error = validatePositions(updated, this.staff(), this.chart()?.positions ?? []);
    if (error) { this.showError(error); return; }
    this.positions.set(updated); this.clearFeedback();
  }

  removeDraftPosition(position: OrgPosition): void {
    if (!(this.access.can('organogram.create'))) return;
    if (!this.canManage() || this.locked() || this.savedIds().has(position.id)) return;
    if (this.formDirty() || this.draft().id) { this.showError('organogram.error.editorPending'); return; }
    if (this.positions().some((item) => item.parentId === position.id)) { this.showError('organogram.error.hasChildren'); return; }
    this.positions.update((positions) => positions.filter((item) => item.id !== position.id)); this.clearFeedback();
  }

  useTemplate(): void {
    if (!(this.access.can('organogram.create'))) return;
    if (!this.canManage() || this.locked() || this.positions().length || this.formDirty()) return;
    const ids = Array.from({ length: 7 }, () => crypto.randomUUID());
    const titles = ['director', 'academicCoordinator', 'teacher', 'seniorTeacher', 'officeAdministrator', 'accountant', 'officeStaff'];
    const parents: (number | null)[] = [null, 0, 1, 1, 0, 4, 4];
    this.positions.set(titles.map((title, index) => ({ id: ids[index], title: this.i18n.t('organogram.template.' + title),
      department: index > 0 ? this.i18n.t(index <= 3 ? 'organogram.template.academic' : 'organogram.template.administration') : null,
      parentId: parents[index] === null ? null : ids[parents[index]!], staffId: null, sortOrder: index, isActive: true, notes: null })));
    this.collapsed.set(new Set()); this.error.set(null); this.success.set(null);
  }

  saveAll(): void {
    if (!this.canManage() || this.loading() || this.saving() || this.failed()) return;
    if (!this.attempt) {
      if (this.formDirty() && !this.applyPosition()) return;
      if (!this.hasDraft()) return;
      const error = validatePositions(this.positions(), this.staff(), this.chart()?.positions ?? []);
      if (error) { this.showError(error); return; }
      this.attempt = { requestId: crypto.randomUUID(), revision: this.chart()!.revision, positions: JSON.parse(canonicalPositions(this.positions())) as OrgPosition[] };
    }
    this.saving.set(true); this.error.set(null); this.success.set(null); ++this.readVersion;
    this.api.save(this.attempt).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (chart) => {
        this.saving.set(false);
        if (!this.acceptChart(chart)) { this.uncertain.set(true); return; }
        this.success.set(this.i18n.t('organogram.saved'));
      },
      error: (error: unknown) => {
        this.saving.set(false);
        if (ambiguousSave(error)) { this.uncertain.set(true); this.showError('organogram.error.uncertain'); }
        else { this.attempt = null; this.uncertain.set(false); this.showApiError(error, 'organogram.error.save'); }
      },
    });
  }

  discardAll(): void {
    if (!this.canManage() || this.locked() || !this.chart()) return;
    this.positions.set(this.chart()!.positions.map((position) => ({ ...position }))); this.resetEditor(); this.attempt = null; this.clearFeedback();
  }

  children(id: string): OrgPosition[] { return this.childMap().get(id) ?? []; }
  hasAnyChildren(id: string): boolean { return this.positions().some((position) => position.parentId === id); }
  person(position: OrgPosition): OrgStaffReference | undefined { return position.staffId ? this.staffMap().get(position.staffId) : undefined; }
  parentTitle(position: OrgPosition): string { return this.positions().find((item) => item.id === position.parentId)?.title ?? this.i18n.t('organogram.topLevel'); }
  isCollapsed(id: string): boolean { return this.collapsed().has(id); }
  toggleBranch(id: string): void {
    this.collapsed.update((state) => { const next = new Set(state); if (next.has(id)) next.delete(id); else next.add(id); return next; });
  }
  expandAll(): void { this.collapsed.set(new Set()); }
  collapseAll(): void { this.collapsed.set(new Set(this.activePositions().filter((item) => this.children(item.id).length).map((item) => item.id))); }
  setQuery(value: string): void {
    this.query.set(value);
    if (!value.trim()) return;
    const nodes = new Map(this.positions().map((item) => [item.id, item]));
    const expanded = new Set(this.collapsed());
    for (const id of this.matchingIds()) {
      let parent = nodes.get(id)?.parentId; const visited = new Set<string>();
      while (parent && !visited.has(parent)) { visited.add(parent); expanded.delete(parent); parent = nodes.get(parent)?.parentId; }
    }
    this.collapsed.set(expanded);
  }
  findMatch(): void {
    this.setQuery(this.query());
    const first = this.matchingIds().values().next().value as string | undefined;
    if (this.scrollTimer !== null) clearTimeout(this.scrollTimer);
    if (first) this.scrollTimer = setTimeout(() => {
      this.scrollTimer = null;
      document.getElementById('org-position-' + first)?.scrollIntoView({ behavior: 'smooth', block: 'nearest', inline: 'center' });
    }, 0);
  }
  setZoom(value: number): void { this.zoom.set(Math.max(.7, Math.min(1.4, Math.round(value * 10) / 10))); }

  print(): void {
    if (!this.canPrint()) return;
    const popup = window.open('', '_blank', 'width=1100,height=780');
    if (!popup) { this.showError('organogram.error.popup'); return; }
    const html = orgPrintDocument(this.chart()!, this.i18n.t('app.name'), this.i18n.language(), {
      title: this.i18n.t('organogram.title'), vacant: this.i18n.t('organogram.vacant'), inactive: this.i18n.t('organogram.inactiveStaff'),
      print: this.i18n.t('organogram.print'), updated: this.i18n.t('organogram.updated'),
    });
    popup.document.open(); popup.document.write(html); popup.document.close(); popup.focus();
  }

  canLeavePage(): boolean {
    if (this.saving()) { this.showError('organogram.error.busy'); return false; }
    if (this.uncertain()) { this.showError('organogram.error.uncertain'); return false; }
    if (this.hasChanges()) { this.showError('organogram.error.unsaved'); return false; }
    return true;
  }
  @HostListener('window:beforeunload', ['$event']) beforeUnload(event: BeforeUnloadEvent): void {
    if (this.saving() || this.uncertain() || this.hasChanges()) { event.preventDefault(); event.returnValue = ''; }
  }
  timestamp(value: string): string { return this.i18n.formatDate(value, { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Dhaka' }); }
  clearFeedback(): void { this.error.set(null); this.success.set(null); }
  private showError(key: string): void { this.success.set(null); this.error.set(this.i18n.t(key)); }
  private showApiError(error: unknown, key: string): void { this.success.set(null); this.error.set(this.i18n.errorMessage(orgProblemMessage(error), key)); }
}

function emptyDraft(): PositionDraft { return { id: null, title: '', department: '', parentId: '', staffId: '', sortOrder: '0', isActive: true, notes: '' }; }
