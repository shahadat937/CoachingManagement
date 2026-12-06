import { AccessFacade } from '../../../core/access/access.facade';
import { AccessDirective } from '../../../core/access/access.directive';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, Input, OnChanges, OnDestroy, SimpleChanges, computed, inject, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { I18nService } from '../../../core/i18n/i18n.service';
import { StaffApi } from '../data/staff.api';
import { StaffProfile, TeacherAssignments, TeachingOptions } from '../data/staff.models';

interface AssignmentDraft { classLevel: number; batchIds: string[]; }

@Component({
  selector: 'app-teacher-assignments', standalone: true, imports: [AccessDirective, FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './teacher-assignments.component.html', styleUrl: './teacher-assignments.component.scss',
})
export class TeacherAssignmentsComponent implements OnChanges, OnDestroy {
  readonly access = inject(AccessFacade);
  @Input({ required: true }) staff!: StaffProfile;
  @Input() blocked = false;
  readonly changed = output<StaffProfile>();
  readonly dirtyChange = output<boolean>();
  readonly savingChange = output<boolean>();
  readonly countChange = output<number | null>();
  readonly editingStarted = output<void>();
  readonly i18n = inject(I18nService);
  private readonly api = inject(StaffApi);
  private readonly destroyRef = inject(DestroyRef);
  readonly saved = signal<TeacherAssignments | null>(null);
  readonly options = signal<TeachingOptions | null>(null);
  readonly loading = signal(false);
  readonly failed = signal(false);
  readonly optionsLoading = signal(false);
  readonly optionsFailed = signal(false);
  readonly saving = signal(false);
  readonly editing = signal(false);
  readonly conflict = signal(false);
  readonly drafts = signal<AssignmentDraft[]>([]);
  private readonly baseline = signal('[]');
  readonly dirty = computed(() => this.editing() && assignmentKey(this.drafts()) !== this.baseline());
  readonly error = signal<string | null>(null);
  readonly success = signal(false);
  readonly availableClasses = computed(() => (this.options()?.classes ?? []).filter((item) => !this.drafts().some((draft) => draft.classLevel === item.classLevel)));
  classToAdd = '';
  private requestVersion = 0;
  private optionsVersion = 0;
  private staleReadRetriedAtRevision = -1;

  ngOnChanges(changes: SimpleChanges): void {
    const previous = changes['staff']?.previousValue as StaffProfile | undefined;
    if (!changes['staff']) {
      // A detail request can temporarily block this panel's first read. Resume
      // when it finishes, even if the parent keeps the same profile object.
      const loadedRevision = this.saved()?.staff.revision ?? -1;
      if (changes['blocked'] && !this.blocked && this.staff.staffType === 'Teacher'
        && !this.saving() && !this.loading() && !this.failed() && !this.dirty()
        && this.staff.revision > loadedRevision) {
        this.closeEditor();
        this.loadAssignments();
      }
      return;
    }
    if (previous?.id !== this.staff.id) {
      ++this.requestVersion; ++this.optionsVersion;
      this.saved.set(null); this.options.set(null); this.optionsLoading.set(false); this.optionsFailed.set(false);
      this.loading.set(false); this.failed.set(false); this.staleReadRetriedAtRevision = -1;
      this.editing.set(false); this.drafts.set([]); this.conflict.set(false); this.error.set(null); this.success.set(false);
      this.dirtyChange.emit(false); this.countChange.emit(null); this.classToAdd = '';
      if (this.staff.staffType === 'Teacher') this.loadAssignments();
      return;
    }
    if (this.staff.staffType !== 'Teacher') return;
    const loadedRevision = this.saved()?.staff.revision ?? -1;
    if (this.staff.revision <= loadedRevision) return;
    if (this.dirty()) { this.conflict.set(true); return; }
    if (!this.saving() && !this.loading()) { this.editing.set(false); this.loadAssignments(); }
  }

  ngOnDestroy(): void { ++this.requestVersion; ++this.optionsVersion; }

  loadAssignments(discardDraft = false): void {
    if (this.staff.staffType !== 'Teacher' || this.blocked || this.saving() || (this.dirty() && !discardDraft)) return;
    if (discardDraft) this.closeEditor();
    const id = this.staff.id; const version = ++this.requestVersion;
    this.loading.set(true); this.failed.set(false); this.error.set(null);
    this.api.teachingAssignments(id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (data) => {
        if (version !== this.requestVersion || id !== this.staff.id) return;
        this.loading.set(false);
        if (data.staff.id !== id) { this.failed.set(true); return; }
        if (data.staff.revision < this.staff.revision) {
          // A payroll preparation may advance the profile while this read is
          // in flight. Retry once for that revision without touching drafts.
          if (this.staleReadRetriedAtRevision !== this.staff.revision && !this.blocked && !this.dirty()) {
            this.staleReadRetriedAtRevision = this.staff.revision; this.loadAssignments();
          } else this.failed.set(true);
          return;
        }
        this.saved.set(data); this.conflict.set(false); this.countChange.emit(data.assignments.length);
        if (data.staff.revision > this.staff.revision) this.changed.emit(data.staff);
      },
      error: (error: unknown) => {
        if (version !== this.requestVersion || id !== this.staff.id) return;
        this.loading.set(false); this.failed.set(true); this.error.set(this.apiError(error, 'staff.assignments.loadError'));
      },
    });
  }

  beginEdit(): void {
    if (!(this.access.can('employees.edit'))) return;
    const data = this.saved();
    if (!data || this.staff.staffType !== 'Teacher' || !this.staff.isActive || this.blocked || this.saving() || this.loading()) return;
    this.editingStarted.emit();
    const drafts = data.assignments.map((item) => ({ classLevel: item.classLevel, batchIds: item.batches.map((batch) => batch.id) }));
    this.drafts.set(drafts); this.baseline.set(assignmentKey(drafts)); this.editing.set(true);
    this.conflict.set(false); this.error.set(null); this.success.set(false); this.classToAdd = ''; this.dirtyChange.emit(false);
    if (!this.options()) this.loadOptions();
  }

  loadOptions(): void {
    if (this.blocked || this.saving()) return;
    const version = ++this.optionsVersion; const id = this.staff.id;
    this.optionsLoading.set(true); this.optionsFailed.set(false);
    this.api.teachingOptions().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (options) => {
        if (version !== this.optionsVersion || id !== this.staff.id) return;
        this.optionsLoading.set(false); this.options.set(options);
      },
      error: (error: unknown) => {
        if (version !== this.optionsVersion || id !== this.staff.id) return;
        this.optionsLoading.set(false); this.optionsFailed.set(true); this.error.set(this.apiError(error, 'staff.assignments.optionsError'));
      },
    });
  }

  addClass(): void {
    const level = Number(this.classToAdd);
    if (!this.canEdit() || this.optionsLoading() || !this.options()?.classes.some((item) => item.classLevel === level)
      || this.drafts().some((item) => item.classLevel === level) || this.drafts().length >= 100) return;
    this.drafts.update((items) => [...items, { classLevel: level, batchIds: [] }]);
    this.classToAdd = ''; this.emitDirty();
  }

  removeClass(level: number): void {
    if (!this.canEdit()) return;
    this.drafts.update((items) => items.filter((item) => item.classLevel !== level)); this.emitDirty();
  }

  toggleBatch(level: number, batchId: string, selected: boolean): void {
    if (!this.canEdit() || !this.options()?.batches.some((batch) => batch.id === batchId && batch.classLevel === level)) return;
    this.drafts.update((items) => items.map((item) => item.classLevel !== level ? item : {
      ...item, batchIds: selected ? [...new Set([...item.batchIds, batchId])] : item.batchIds.filter((id) => id !== batchId),
    }));
    this.emitDirty();
  }

  clearAll(): void { if (this.canEdit()) { this.drafts.set([]); this.emitDirty(); } }
  discard(): void { if (!this.blocked && !this.saving()) this.closeEditor(); }
  private closeEditor(): void { this.editing.set(false); this.drafts.set([]); this.conflict.set(false); this.dirtyChange.emit(false); }
  private canEdit(): boolean { return this.access.can('employees.edit') && this.editing() && this.staff.isActive && !this.blocked && !this.saving(); }
  canSaveAssignments(): boolean {
    return !!this.saved() && this.canEdit() && !this.conflict() && this.dirty()
      && (this.drafts().length === 0 || (!!this.options() && !this.optionsLoading() && !this.optionsFailed()));
  }
  private emitDirty(): void { this.dirtyChange.emit(this.dirty()); this.success.set(false); }
  batchesFor(level: number) { return (this.options()?.batches ?? []).filter((batch) => batch.classLevel === level); }
  className(level: number): string { return this.options()?.classes.find((item) => item.classLevel === level)?.name
    ?? this.saved()?.assignments.find((item) => item.classLevel === level)?.className ?? String(level); }

  save(): void {
    if (!(this.access.can('employees.edit'))) return;
    const data = this.saved(); const options = this.options();
    if (!data || !this.canEdit() || this.conflict() || !this.dirty()) return;
    const assignments = this.drafts().map((item) => ({ classLevel: item.classLevel, batchIds: [...item.batchIds] }));
    if (assignments.length && (!options || this.optionsLoading() || this.optionsFailed())) return;
    const batchCount = assignments.reduce((sum, item) => sum + item.batchIds.length, 0);
    if (assignments.length > 100 || batchCount > 500 || new Set(assignments.map((item) => item.classLevel)).size !== assignments.length
      || assignments.some((item) => !options?.classes.some((option) => option.classLevel === item.classLevel)
        || new Set(item.batchIds).size !== item.batchIds.length
        || item.batchIds.some((id) => !options?.batches.some((batch) => batch.id === id && batch.classLevel === item.classLevel)))) {
      this.error.set(this.i18n.t('staff.assignments.inputError')); return;
    }
    const id = this.staff.id; const version = ++this.requestVersion;
    this.saving.set(true); this.savingChange.emit(true); this.error.set(null); this.success.set(false);
    this.api.saveTeachingAssignments(id, { revision: data.staff.revision, assignments }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (updated) => {
        if (version !== this.requestVersion || id !== this.staff.id) return;
        this.saving.set(false); this.savingChange.emit(false); this.saved.set(updated);
        this.closeEditor(); this.countChange.emit(updated.assignments.length); this.changed.emit(updated.staff); this.success.set(true);
      },
      error: (error: unknown) => {
        if (version !== this.requestVersion || id !== this.staff.id) return;
        this.saving.set(false); this.savingChange.emit(false);
        this.conflict.set(error instanceof HttpErrorResponse && error.status === 409);
        this.error.set(this.apiError(error, 'staff.assignments.saveError'));
      },
    });
  }

  private apiError(error: unknown, fallback: string): string {
    const body = error instanceof HttpErrorResponse ? error.error : null;
    const validation = body?.errors && typeof body.errors === 'object' ? Object.values(body.errors).flat().find((value) => typeof value === 'string') : null;
    return this.i18n.errorMessage(typeof validation === 'string' ? validation : body?.detail, fallback);
  }
}

function assignmentKey(drafts: AssignmentDraft[]): string {
  return JSON.stringify(drafts.map((item) => ({ classLevel: item.classLevel, batchIds: [...item.batchIds].sort() })).sort((left, right) => left.classLevel - right.classLevel));
}
