import { AccessFacade } from '../../../core/access/access.facade';
import { AccessDirective } from '../../../core/access/access.directive';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, HostListener, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { forkJoin, map, of, switchMap, throwError } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import { TeacherAttendanceApi } from '../data/teacher-attendance.api';
import { ScheduleTeacherClass, TeacherAssignmentChoices, TeacherClassFilters, TeacherClassPage, TeacherClassRow, TeacherClassStatus, TeacherReference, TeacherRegisterOptions } from '../data/teacher-attendance.models';

interface ScheduleDraft { teacherId: string; classLevel: string; batchId: string; subjectId: string; classDate: string; startsAt: string; endsAt: string; notes: string; }
interface AttendanceDraft { status: TeacherClassStatus; arrivalTime: string; notes: string; }

@Component({
  selector: 'app-teacher-attendance-page', standalone: true, imports: [AccessDirective, FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './teacher-attendance-page.component.html', styleUrl: './teacher-attendance-page.component.scss',
})
export class TeacherAttendancePageComponent implements OnInit {
  readonly access = inject(AccessFacade);
  readonly i18n = inject(I18nService);
  private readonly api = inject(TeacherAttendanceApi);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  readonly options = signal<TeacherRegisterOptions | null>(null);
  readonly teachers = signal<TeacherReference[]>([]);
  readonly choices = signal<TeacherAssignmentChoices | null>(null);
  readonly page = signal<TeacherClassPage | null>(null);
  readonly selected = signal<TeacherClassRow | null>(null);
  readonly selectedId = signal<string | null>(null);
  readonly contextLoading = signal(false);
  readonly contextFailed = signal(false);
  readonly choicesLoading = signal(false);
  readonly choicesFailed = signal(false);
  readonly loading = signal(false);
  readonly listFailed = signal(false);
  readonly detailLoading = signal(false);
  readonly detailFailed = signal(false);
  readonly scheduling = signal(false);
  readonly marking = signal(false);
  readonly confirming = signal(false);
  readonly reopening = signal(false);
  readonly printing = signal(false);
  readonly scheduleUncertain = signal(false);
  readonly busy = computed(() => this.scheduling() || this.marking() || this.confirming() || this.reopening() || this.printing());
  readonly scheduleOpen = signal(false);
  readonly schedule = signal<ScheduleDraft>(emptySchedule());
  private readonly scheduleBaseline = signal(JSON.stringify(emptySchedule()));
  readonly scheduleDirty = computed(() => this.scheduleOpen() && JSON.stringify(this.schedule()) !== this.scheduleBaseline());
  readonly attendance = signal<AttendanceDraft>({ status: 'Present', arrivalTime: '', notes: '' });
  private readonly attendanceBaseline = signal('');
  readonly attendanceDirty = computed(() => !!this.selected() && JSON.stringify(this.attendance()) !== this.attendanceBaseline());
  readonly locked = computed(() => this.busy() || this.scheduleUncertain());
  readonly error = signal<string | null>(null);
  readonly success = signal<string | null>(null);
  readonly statuses: TeacherClassStatus[] = ['Scheduled', 'Present', 'Late', 'Absent', 'Cancelled'];
  readonly availableClasses = computed(() => (this.options()?.classes ?? []).filter((item) => this.choices()?.assignments.some((group) => group.classLevel === item.classLevel && group.batches.length)));
  readonly availableBatches = computed(() => {
    const level = Number(this.schedule().classLevel);
    const ids = new Set(this.choices()?.assignments.find((item) => item.classLevel === level)?.batches.map((item) => item.id) ?? []);
    return (this.options()?.batches ?? []).filter((item) => item.classLevel === level && ids.has(item.id));
  });
  readonly availableSubjects = computed(() => (this.options()?.subjects ?? []).filter((item) => item.classLevel === Number(this.schedule().classLevel)));
  filters: TeacherClassFilters = { month: businessDate().slice(0, 7), teacherId: '', batchId: '', status: '' };
  private appliedFilters: TeacherClassFilters = { ...this.filters };
  teacherSearch = '';
  reopenReason = '';
  private contextVersion = 0;
  private choicesVersion = 0;
  private listVersion = 0;
  private detailVersion = 0;
  private searchVersion = 0;
  private scheduleAttempt: { fingerprint: string; request: ScheduleTeacherClass } | null = null;

  ngOnInit(): void {
    const query = this.route.snapshot.queryParamMap;
    const month = query.get('month');
    if (month && validMonth(month)) this.filters.month = month;
    this.filters.teacherId = query.get('teacherId') ?? '';
    this.appliedFilters = { ...this.filters };
    this.loadContext(); this.loadClasses();
  }
  loadContext(): void {
    const version = ++this.contextVersion;
    this.contextLoading.set(true); this.contextFailed.set(false);
    forkJoin({ options: this.api.options(), teachers: this.api.teachers() }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: ({ options, teachers }) => { if (version !== this.contextVersion) return; this.contextLoading.set(false); this.options.set(options); this.teachers.set(teachers); },
      error: (error: unknown) => { if (version !== this.contextVersion) return; this.contextLoading.set(false); this.contextFailed.set(true); this.error.set(this.apiError(error, 'teacherAttendance.error.context')); },
    });
  }
  searchTeachers(): void {
    if (this.locked() || (this.teacherSearch.trim() && this.teacherSearch.trim().length < 2) || this.teacherSearch.trim().length > 100) return;
    const version = ++this.searchVersion;
    this.api.teachers(this.teacherSearch.trim()).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (teachers) => { if (version !== this.searchVersion) return; const current = this.teachers().filter((item) => item.id === this.schedule().teacherId || item.id === this.filters.teacherId); this.teachers.set([...teachers, ...current.filter((item) => !teachers.some((other) => other.id === item.id))]); },
      error: (error: unknown) => { if (version === this.searchVersion) this.error.set(this.apiError(error, 'teacherAttendance.error.context')); },
    });
  }
  applyFilters(): void {
    if (this.locked() || !this.canLeaveDrafts()) return;
    if (!validMonth(this.filters.month)) { this.showError('teacherAttendance.error.month'); return; }
    this.appliedFilters = { ...this.filters }; this.loadClasses(1);
  }
  loadClasses(page = this.page()?.page ?? 1): void {
    const version = ++this.listVersion;
    this.loading.set(true); this.listFailed.set(false);
    this.api.list(this.appliedFilters, page).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (result) => { if (version !== this.listVersion) return; this.loading.set(false); if (!result.items.length && result.totalCount && page > result.totalPages) { this.loadClasses(Math.max(1, result.totalPages)); return; } this.page.set(result); },
      error: (error: unknown) => { if (version !== this.listVersion) return; this.loading.set(false); this.listFailed.set(true); this.error.set(this.apiError(error, 'teacherAttendance.error.list')); },
    });
  }
  changePage(page: number): void { if (!this.locked() && !this.loading() && this.canLeaveDrafts() && page >= 1 && page <= (this.page()?.totalPages ?? 1)) this.loadClasses(page); }
  startSchedule(): void {
    if (!(this.access.can('teacher-attendance.create'))) return;
    if (this.locked() || !this.canLeaveDrafts()) return;
    const draft = { ...emptySchedule(), teacherId: this.filters.teacherId };
    this.schedule.set(draft); this.scheduleBaseline.set(JSON.stringify(draft)); this.scheduleOpen.set(true); this.scheduleAttempt = null; this.clearFeedback();
    if (draft.teacherId) this.loadAssignments(draft.teacherId);
  }
  setSchedule(field: keyof ScheduleDraft, value: string): void {
    if (this.locked()) return;
    this.schedule.update((draft) => ({ ...draft, [field]: value, ...(field === 'teacherId' ? { classLevel: '', batchId: '', subjectId: '' } : field === 'classLevel' ? { batchId: '', subjectId: '' } : {}) }));
    if (field === 'teacherId') this.loadAssignments(value);
  }
  loadAssignments(teacherId = this.schedule().teacherId): void {
    const version = ++this.choicesVersion; this.choices.set(null); this.choicesFailed.set(false); this.choicesLoading.set(false);
    if (!teacherId) return;
    this.choicesLoading.set(true);
    this.api.assignments(teacherId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (choices) => { if (version !== this.choicesVersion || teacherId !== this.schedule().teacherId) return; this.choicesLoading.set(false); this.choices.set(choices); },
      error: (error: unknown) => { if (version !== this.choicesVersion) return; this.choicesLoading.set(false); this.choicesFailed.set(true); this.error.set(this.apiError(error, 'teacherAttendance.error.assignments')); },
    });
  }
  discardSchedule(): void { if (!this.locked()) { this.scheduleOpen.set(false); this.scheduleAttempt = null; ++this.choicesVersion; this.choicesLoading.set(false); } }
  saveSchedule(): void {
    if (!(this.access.can('teacher-attendance.create'))) return;
    if (this.busy() || this.attendanceDirty()) return;
    if (!this.scheduleUncertain()) {
      const draft = this.schedule();
      if (!draft.teacherId || !this.availableBatches().some((item) => item.id === draft.batchId) || !this.availableSubjects().some((item) => item.id === draft.subjectId)
        || !validDate(draft.classDate) || !validTime(draft.startsAt) || !validTime(draft.endsAt) || draft.endsAt <= draft.startsAt || draft.notes.trim().length > 500) { this.showError('teacherAttendance.error.scheduleInput'); return; }
      const payload = { teacherId: draft.teacherId, classLevel: Number(draft.classLevel), batchId: draft.batchId, subjectId: draft.subjectId, classDate: draft.classDate, startsAt: draft.startsAt, endsAt: draft.endsAt, notes: draft.notes.trim() || null };
      const fingerprint = JSON.stringify(payload);
      if (!this.scheduleAttempt || this.scheduleAttempt.fingerprint !== fingerprint) this.scheduleAttempt = { fingerprint, request: { requestId: crypto.randomUUID(), ...payload } };
    }
    const attempt = this.scheduleAttempt; if (!attempt) return;
    this.scheduling.set(true); ++this.detailVersion; this.clearFeedback();
    this.api.schedule(attempt.request).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (row) => { this.scheduling.set(false); this.scheduleUncertain.set(false); this.scheduleAttempt = null; this.scheduleOpen.set(false); this.acceptRow(row); this.filters.month = row.classDate.slice(0, 7); this.appliedFilters = { month: this.filters.month, teacherId: row.teacherId, batchId: '', status: '' }; this.filters = { ...this.appliedFilters }; this.loadClasses(1); this.success.set(this.i18n.t('teacherAttendance.success.scheduled')); },
      error: (error: unknown) => { this.scheduling.set(false); this.detailLoading.set(false); this.scheduleUncertain.set(isAmbiguous(error)); this.error.set(this.apiError(error, 'teacherAttendance.error.schedule')); },
    });
  }
  selectRow(id: string): void {
    if (this.locked() || !this.canLeaveDrafts() || (id === this.selectedId() && this.selected())) return;
    this.scheduleOpen.set(false); this.selectedId.set(id); this.selected.set(null); this.reopenReason = ''; this.clearFeedback(); this.loadRow(id);
  }
  refreshRow(): void { const id = this.selectedId(); if (id && !this.locked() && this.canLeaveDrafts()) this.loadRow(id); }
  private loadRow(id: string): void {
    const version = ++this.detailVersion; this.detailLoading.set(true); this.detailFailed.set(false);
    this.api.get(id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (row) => { if (version !== this.detailVersion || id !== this.selectedId()) return; this.detailLoading.set(false); this.acceptRow(row); },
      error: (error: unknown) => { if (version !== this.detailVersion) return; this.detailLoading.set(false); this.detailFailed.set(true); this.error.set(this.apiError(error, 'teacherAttendance.error.detail')); },
    });
  }
  setAttendance(field: keyof AttendanceDraft, value: string): void {
    if (!this.locked() && !this.detailLoading() && this.canMark()) this.attendance.update((draft) => ({ ...draft, [field]: value,
      ...(field === 'status' && !['Present', 'Late'].includes(value) ? { arrivalTime: '' } : {}) }));
  }
  canMark(): boolean { const row = this.selected(); return this.access.can('teacher-attendance.edit') && !!row && !row.isCompleted && !row.isPayrollLocked && !row.payrollId; }
  canConfirm(): boolean { const row = this.selected(); return this.access.can('teacher-attendance.status') && !!row && !row.isCompleted && !row.isPayrollLocked && !row.payrollId && ['Present', 'Late'].includes(row.status) && hasEnded(row); }
  discardAttendance(): void { if (!this.locked() && this.selected()) this.resetAttendance(this.selected()!); }
  saveAttendance(): void {
    if (!(this.access.can('teacher-attendance.edit'))) return;
    const row = this.selected(); const draft = this.attendance();
    if (!row || this.locked() || this.detailLoading() || !this.canMark() || this.scheduleDirty()) return;
    if (!this.statuses.includes(draft.status) || (draft.arrivalTime && !validTime(draft.arrivalTime)) || draft.notes.trim().length > 500
      || (['Present', 'Late', 'Absent'].includes(draft.status) && row.classDate > businessDate()) || (draft.status === 'Absent' && !hasEnded(row))) { this.showError('teacherAttendance.error.markInput'); return; }
    this.marking.set(true); ++this.detailVersion; this.clearFeedback();
    this.api.mark(row.id, { revision: row.revision, status: draft.status, arrivalTime: draft.arrivalTime || null, notes: draft.notes.trim() || null }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (updated) => { this.marking.set(false); this.acceptRow(updated); this.loadClasses(); this.success.set(this.i18n.t('teacherAttendance.success.marked')); },
      error: (error: unknown) => { this.marking.set(false); this.error.set(this.apiError(error, 'teacherAttendance.error.mark')); },
    });
  }
  confirmClass(): void {
    if (!(this.access.can('teacher-attendance.status'))) return;
    const row = this.selected(); if (!row || this.locked() || this.detailLoading() || !this.canConfirm() || !this.canLeaveDrafts()) return;
    this.confirming.set(true); ++this.detailVersion; this.clearFeedback();
    this.api.confirm(row.id, row.revision).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (updated) => { this.confirming.set(false); this.acceptRow(updated); this.loadClasses(); this.success.set(this.i18n.t('teacherAttendance.success.confirmed')); },
      error: (error: unknown) => { this.confirming.set(false); this.error.set(this.apiError(error, 'teacherAttendance.error.confirm')); },
    });
  }
  reopenClass(): void {
    if (!(this.access.can('teacher-attendance.status'))) return;
    const row = this.selected(); const reason = this.reopenReason.trim();
    if (!row || !row.isCompleted || row.isPayrollLocked || row.payrollId || this.locked() || !this.canLeaveDrafts(true)) return;
    if (reason.length < 2 || reason.length > 500) { this.showError('teacherAttendance.error.reason'); return; }
    this.reopening.set(true); ++this.detailVersion; this.clearFeedback();
    this.api.reopen(row.id, row.revision, reason).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (updated) => { this.reopening.set(false); this.reopenReason = ''; this.acceptRow(updated); this.loadClasses(); this.success.set(this.i18n.t('teacherAttendance.success.reopened')); },
      error: (error: unknown) => { this.reopening.set(false); this.error.set(this.apiError(error, 'teacherAttendance.error.reopen')); },
    });
  }
  private acceptRow(row: TeacherClassRow): void { this.detailLoading.set(false); this.selectedId.set(row.id); this.selected.set(row); this.detailFailed.set(false); this.resetAttendance(row); }
  private resetAttendance(row: TeacherClassRow): void { const draft = { status: row.status, arrivalTime: row.arrivalTime?.slice(0, 5) ?? '', notes: row.notes ?? '' }; this.attendance.set(draft); this.attendanceBaseline.set(JSON.stringify(draft)); }
  canLeavePage(): boolean { return !this.locked() && this.canLeaveDrafts(); }
  private canLeaveDrafts(ignoreReopen = false): boolean { if (this.scheduleDirty() || this.attendanceDirty() || (!ignoreReopen && this.reopenReason.trim())) { this.showError('teacherAttendance.error.unsaved'); return false; } return true; }
  @HostListener('window:beforeunload', ['$event']) beforeUnload(event: BeforeUnloadEvent): void { if (this.locked() || this.scheduleDirty() || this.attendanceDirty() || this.reopenReason.trim()) { event.preventDefault(); event.returnValue = ''; } }
  clearFeedback(): void { this.error.set(null); this.success.set(null); }
  private showError(key: string): void { this.error.set(this.i18n.t(key)); this.success.set(null); }
  private apiError(error: unknown, fallback: string): string { const body = error instanceof HttpErrorResponse ? error.error : null; const message = body?.errors && typeof body.errors === 'object' ? Object.values(body.errors).flat().find((value) => typeof value === 'string') : null; return this.i18n.errorMessage(typeof message === 'string' ? message : body?.detail, fallback); }
  label(status: string): string { return this.i18n.t('teacherAttendance.status.' + status); }
  className(level: number): string { return this.options()?.classes.find((item) => item.classLevel === level)?.name ?? this.i18n.formatNumber(level); }
  date(value: string): string { return this.i18n.formatDate(value + 'T12:00:00', { day: 'numeric', month: 'short', year: 'numeric' }); }
  timestamp(value: string): string { return this.i18n.formatDate(value, { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Dhaka' }); }
  printHistory(): void {
    if (this.locked() || !this.canLeaveDrafts() || this.listFailed()) return;
    const popup = window.open('', '_blank', 'width=1100,height=750'); if (!popup) { this.showError('teacherAttendance.error.print'); return; }
    const filters = { ...this.appliedFilters }; this.printing.set(true); this.clearFeedback();
    this.api.list(filters, 1, 100).pipe(switchMap((first) => {
      if (first.totalCount > 1000) return throwError(() => new Error('teacher-register-print-limit'));
      const requests = Array.from({ length: Math.max(0, first.totalPages - 1) }, (_, index) => this.api.list(filters, index + 2, 100));
      return requests.length ? forkJoin(requests).pipe(map((pages) => ({ ...first, items: [...first.items, ...pages.flatMap((page) => page.items)] }))) : of(first);
    }), takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (data) => {
        this.printing.set(false);
        if (data.items.length !== data.totalCount || new Set(data.items.map((row) => row.id)).size !== data.totalCount) { popup.close(); this.showError('teacherAttendance.error.printLimit'); return; }
        const e = escapeHtml; const t = (key: string) => e(this.i18n.t('teacherAttendance.' + key));
        const rows = data.items.map((row) => `<tr><td>${e(this.date(row.classDate))}<br>${e(row.startsAt.slice(0, 5))}–${e(row.endsAt.slice(0, 5))}</td><td>${e(row.teacherName)}<br>${e(row.teacherNo)}</td><td>${e(row.className)}<br>${e(row.batchName)}<br>${e(row.subjectName)}</td><td>${e(this.label(row.status))}</td><td>${row.isCompleted ? e(this.i18n.t('teacherAttendance.verified')) : '—'}<br>${e(row.verifiedByName ?? '')}${row.verifiedAt ? '<br>' + e(this.timestamp(row.verifiedAt)) : ''}</td></tr>`).join('');
        popup.document.open(); popup.document.write(`<!doctype html><html lang="${this.i18n.language()}"><head><meta charset="utf-8"><title>${t('title')}</title><style>@page{size:A4 landscape;margin:12mm}body{font:12px Arial,sans-serif;color:#203148}table{border-collapse:collapse;width:100%;table-layout:fixed}th,td{padding:8px;border:1px solid #dce3ec;text-align:left;overflow-wrap:anywhere}button{padding:10px;margin-bottom:12px}@media print{button{display:none}}</style></head><body><button onclick="window.print()">${t('print')}</button><h1>${e(this.i18n.t('app.name'))}</h1><h2>${t('title')} · ${e(filters.month)}</h2><p>${t('totalClasses')}: ${data.summary.totalClasses} · ${t('verified')}: ${data.summary.verifiedCompletedCount} · ${t('absent')}: ${data.summary.absentCount}</p><table><thead><tr><th>${t('dateTime')}</th><th>${t('teacher')}</th><th>${t('classBatchSubject')}</th><th>${t('status')}</th><th>${t('confirmation')}</th></tr></thead><tbody>${rows}</tbody></table></body></html>`); popup.document.close(); popup.focus();
      },
      error: (error: unknown) => { this.printing.set(false); popup.close(); this.error.set(error instanceof Error && error.message === 'teacher-register-print-limit' ? this.i18n.t('teacherAttendance.error.printLimit') : this.apiError(error, 'teacherAttendance.error.print')); },
    });
  }
}

function emptySchedule(): ScheduleDraft { return { teacherId: '', classLevel: '', batchId: '', subjectId: '', classDate: businessDate(), startsAt: '09:00', endsAt: '10:00', notes: '' }; }
function businessDate(): string { return new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Dhaka', year: 'numeric', month: '2-digit', day: '2-digit' }).format(new Date()); }
function validMonth(value: string): boolean { return /^\d{4}-(0[1-9]|1[0-2])$/.test(value) && value >= '2000-01' && value <= '2100-12'; }
function validDate(value: string): boolean { if (!/^\d{4}-\d{2}-\d{2}$/.test(value) || value < '2000-01-01' || value > '2100-12-31') return false; const date = new Date(value + 'T12:00:00Z'); return !Number.isNaN(date.getTime()) && date.toISOString().slice(0, 10) === value; }
function validTime(value: string): boolean { return /^([01]\d|2[0-3]):[0-5]\d$/.test(value); }
function hasEnded(row: TeacherClassRow): boolean { return new Date(row.classDate + 'T' + row.endsAt.slice(0, 8) + (row.endsAt.length === 5 ? ':00' : '') + '+06:00').getTime() <= Date.now(); }
function isAmbiguous(error: unknown): boolean { return !(error instanceof HttpErrorResponse) || ![400, 401, 403, 404, 409, 422].includes(error.status); }
function escapeHtml(value: string): string { return value.replace(/[&<>"']/g, (char) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[char]!)); }
