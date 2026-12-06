import { AccessFacade } from '../../../core/access/access.facade';
import { AccessDirective } from '../../../core/access/access.directive';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { forkJoin } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AcademicApi } from '../../academic/data/academic.api';
import { AcademicBatch, AcademicClassSummary, AcademicSubject } from '../../academic/data/academic.models';
import { ExamsApi } from '../data/exams.api';
import { ExamMark, ExamRegister, ExamResult, ExamResultRow, ExamSummary } from '../data/exams.models';

interface MarkDraft { score: string; isAbsent: boolean; }

@Component({
  selector: 'app-exams-page',
  standalone: true,
  imports: [AccessDirective, FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './exams-page.component.html',
  styleUrl: './exams-page.component.scss',
})
export class ExamsPageComponent implements OnInit {
  readonly access = inject(AccessFacade);
  readonly i18n = inject(I18nService);
  private readonly api = inject(ExamsApi);
  private readonly academicApi = inject(AcademicApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute, { optional: true });
  private searchExamId: string | null = null;

  readonly classes = signal<AcademicClassSummary[]>([]);
  readonly subjects = signal<AcademicSubject[]>([]);
  readonly batches = signal<AcademicBatch[]>([]);
  readonly exams = signal<ExamSummary[]>([]);
  readonly selectedClassLevel = signal(0);
  readonly selectedExamId = signal<string | null>(null);
  readonly register = signal<ExamRegister | null>(null);
  readonly drafts = signal<Record<string, MarkDraft>>({});
  readonly classesLoading = signal(false);
  readonly classesFailed = signal(false);
  readonly contextLoading = signal(false);
  readonly contextFailed = signal(false);
  readonly examsLoading = signal(false);
  readonly examsFailed = signal(false);
  readonly registerLoading = signal(false);
  readonly registerFailed = signal(false);
  readonly creating = signal(false);
  readonly saving = signal(false);
  readonly publishing = signal(false);
  readonly error = signal<string | null>(null);
  readonly success = signal<string | null>(null);
  readonly busy = computed(() => this.creating() || this.saving() || this.publishing());
  readonly draftCount = computed(() => Object.keys(this.drafts()).length);
  readonly publishedCount = computed(() => this.exams().filter((exam) => exam.isPublished).length);
  readonly pendingExams = computed(() => this.exams().filter((exam) => exam.markedCount < exam.totalStudents).length);

  batchFilter = '';
  title = '';
  createBatchId = '';
  subjectId = '';
  examDate = businessDateInput();
  totalMarks: number | null = 100;
  passMarks: number | null = 33;

  private contextVersion = 0;
  private examsVersion = 0;
  private registerVersion = 0;
  private selectionVersion = 0;
  private draftExamId: string | null = null;

  ngOnInit(): void {
    this.loadClasses();
    this.route?.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const id = params.get('examId');
      if (!id) return;
      if (!/^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i.test(id) || !this.access.can('exams.view')) { this.showError('exams.error.register'); return; }
      if (this.busy() || !this.canLeaveRegister()) return;
      this.searchExamId = id;
      this.selectExam(id);
    });
  }

  loadClasses(): void {
    if (this.classesLoading() || this.busy() || !this.canLeaveRegister()) return;
    this.classesLoading.set(true);
    this.classesFailed.set(false);
    const selectionVersion = this.selectionVersion;
    this.academicApi.classes().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (classes) => {
        this.classes.set([...classes].sort((left, right) => left.classLevel - right.classLevel));
        this.classesLoading.set(false);
        if (selectionVersion !== this.selectionVersion || this.busy() || this.draftCount()) return;
        const selected = classes.some((item) => item.classLevel === this.selectedClassLevel())
          ? this.selectedClassLevel() : classes[0]?.classLevel ?? 0;
        this.setClass(selected);
      },
      error: (error: unknown) => {
        this.classesLoading.set(false);
        this.classesFailed.set(true);
        this.error.set(this.apiError(error, 'exams.error.classes'));
      },
    });
  }

  onClassChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    const level = Number(select.value);
    if (this.busy() || !this.canLeaveRegister()) {
      select.value = String(this.selectedClassLevel());
      return;
    }
    this.setClass(level);
  }

  onBatchFilterChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    if (this.busy() || !this.canLeaveRegister()) {
      select.value = this.batchFilter;
      return;
    }
    this.batchFilter = select.value;
    this.clearSelectedExam();
    this.loadExams();
  }

  loadClassContext(): void {
    const level = this.selectedClassLevel();
    if (!level) return;
    const version = ++this.contextVersion;
    this.contextLoading.set(true);
    this.contextFailed.set(false);
    forkJoin({ subjects: this.academicApi.subjects(level), batches: this.academicApi.batches(level) })
      .pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: ({ subjects, batches }) => {
          if (version !== this.contextVersion || level !== this.selectedClassLevel()) return;
          this.subjects.set(subjects);
          this.batches.set(batches);
          this.contextLoading.set(false);
          if (!subjects.some((subject) => subject.id === this.subjectId)) this.subjectId = '';
          if (!batches.some((batch) => batch.id === this.createBatchId)) this.createBatchId = '';
        },
        error: (error: unknown) => {
          if (version !== this.contextVersion) return;
          this.contextLoading.set(false);
          this.contextFailed.set(true);
          this.error.set(this.apiError(error, 'exams.error.context'));
        },
      });
  }

  refreshExams(): void {
    if (this.busy() || !this.canLeaveRegister()) return;
    this.clearFeedback();
    this.loadExams(this.selectedExamId());
  }

  selectExam(examId: string): void {
    if (this.busy() || (examId === this.selectedExamId() && this.register()) || !this.canLeaveRegister()) return;
    this.clearSelectedExam();
    this.selectedExamId.set(examId);
    this.clearFeedback();
    this.loadRegister(examId);
  }

  retryRegister(): void {
    const examId = this.selectedExamId();
    if (examId && !this.busy() && this.canLeaveRegister()) this.loadRegister(examId);
  }

  createExam(event?: Event): void {
    if (!(this.access.can('exams.create'))) return;
    event?.preventDefault();
    if (this.busy() || this.contextLoading() || !this.canLeaveRegister()) return;
    const title = this.title.trim().replace(/\s+/g, ' ');
    const level = this.selectedClassLevel();
    if (!title || title.length > 200 || !level || !this.createBatchId || !this.subjectId
      || !isDateInput(this.examDate) || !validScore(this.totalMarks, 100000) || Number(this.totalMarks) <= 0
      || !validScore(this.passMarks, Number(this.totalMarks))) {
      this.showError('exams.error.createInput');
      return;
    }
    this.creating.set(true);
    this.clearFeedback();
    this.api.create({
      title, classLevel: level, batchId: this.createBatchId, subjectId: this.subjectId,
      examDate: this.examDate, totalMarks: Number(this.totalMarks), passMarks: Number(this.passMarks),
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (exam) => {
        this.creating.set(false);
        this.title = '';
        this.batchFilter = '';
        this.exams.update((items) => [exam, ...items.filter((item) => item.id !== exam.id)]);
        this.clearSelectedExam();
        this.selectedExamId.set(exam.id);
        this.loadRegister(exam.id);
        this.success.set(this.i18n.t('exams.success.created'));
        this.loadExams(exam.id);
      },
      error: (error: unknown) => {
        this.creating.set(false);
        this.error.set(this.apiError(error, 'exams.error.create'));
      },
    });
  }

  scoreValue(row: ExamResultRow): string {
    return this.drafts()[row.studentId]?.score ?? (row.score === null ? '' : String(row.score));
  }

  absentValue(row: ExamResultRow): boolean { return this.drafts()[row.studentId]?.isAbsent ?? row.isAbsent; }

  setScore(row: ExamResultRow, value: string | number | null): void {
    if (!(this.access.can('exams.edit'))) return;
    if (this.busy() || this.register()?.exam.isPublished) return;
    this.setDraft(row, { score: value === null ? '' : String(value), isAbsent: false });
  }

  setAbsent(row: ExamResultRow, absent: boolean): void {
    if (!(this.access.can('exams.edit'))) return;
    if (this.busy() || this.register()?.exam.isPublished) return;
    this.setDraft(row, { score: absent ? '' : this.scoreValue(row), isAbsent: absent });
  }

  rowResult(row: ExamResultRow): ExamResult {
    const draft = this.drafts()[row.studentId];
    if (!draft) return row.result;
    if (draft.isAbsent) return 'Absent';
    if (draft.score.trim() === '' || !validScore(Number(draft.score), this.register()?.exam.totalMarks ?? 0)) return 'Unmarked';
    return Number(draft.score) >= (this.register()?.exam.passMarks ?? 0) ? 'Pass' : 'Fail';
  }

  scoreInvalid(row: ExamResultRow): boolean {
    const draft = this.drafts()[row.studentId];
    return !!draft && !draft.isAbsent && draft.score.trim() !== ''
      && !validScore(Number(draft.score), this.register()?.exam.totalMarks ?? 0);
  }

  discardDrafts(): void {
    if (this.busy()) return;
    this.drafts.set({});
    this.draftExamId = null;
    this.clearFeedback();
  }

  saveMarks(): void {
    if (!(this.access.can('exams.edit'))) return;
    const register = this.register();
    if (!register || !this.draftCount() || this.busy() || register.exam.isPublished) return;
    const rosterIds = new Set(register.rows.map((row) => row.studentId));
    if (this.draftExamId !== register.exam.id || Object.keys(this.drafts()).some((id) => !rosterIds.has(id))) {
      this.showError('exams.error.unsaved');
      return;
    }
    if (register.rows.some((row) => this.scoreInvalid(row))) {
      this.showError('exams.error.score');
      return;
    }
    const marks: ExamMark[] = Object.entries(this.drafts()).map(([studentId, draft]) => ({
      studentId, isAbsent: draft.isAbsent, score: draft.isAbsent || !draft.score.trim() ? null : Number(draft.score),
    }));
    this.saving.set(true);
    this.registerVersion++;
    this.registerLoading.set(false);
    this.clearFeedback();
    this.api.saveMarks(register.exam.id, marks).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (saved) => {
        this.saving.set(false);
        this.updateRegister(saved);
        this.drafts.set({});
        this.draftExamId = null;
        this.success.set(this.i18n.t('exams.success.saved'));
      },
      error: (error: unknown) => {
        this.saving.set(false);
        this.error.set(this.apiError(error, 'exams.error.save'));
      },
    });
  }

  publishResults(): void {
    if (!(this.access.can('exams.status'))) return;
    const register = this.register();
    if (!register || this.busy() || this.draftCount() || register.exam.isPublished) return;
    if (register.summary.pendingCount || !register.rows.length) {
      this.showError('exams.error.incomplete');
      return;
    }
    this.publishing.set(true);
    this.clearFeedback();
    this.api.publish(register.exam.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (saved) => {
        this.publishing.set(false);
        this.updateRegister(saved);
        this.success.set(this.i18n.t('exams.success.published'));
      },
      error: (error: unknown) => {
        this.publishing.set(false);
        this.error.set(this.apiError(error, 'exams.error.publish'));
      },
    });
  }

  reopenResults(): void {
    if (!(this.access.can('exams.status'))) return;
    const register = this.register();
    if (!register?.exam.isPublished || this.busy()) return;
    this.publishing.set(true);
    this.clearFeedback();
    this.api.reopen(register.exam.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (saved) => {
        this.publishing.set(false);
        this.updateRegister(saved);
        this.success.set(this.i18n.t('exams.success.reopened'));
      },
      error: (error: unknown) => {
        this.publishing.set(false);
        this.error.set(this.apiError(error, 'exams.error.reopen'));
      },
    });
  }

  printResults(): void {
    const register = this.register();
    if (!register || this.busy() || !register.rows.length) return;
    if (this.draftCount()) { this.showError('exams.error.unsaved'); return; }
    const printWindow = window.open('', '_blank', 'popup=yes,width=1100,height=900');
    if (!printWindow) { this.showError('exams.error.print'); return; }
    try {
      printWindow.opener = null;
      printWindow.document.open();
      printWindow.document.write(this.printDocument(register));
      printWindow.document.close();
      printWindow.onafterprint = () => printWindow.close();
      window.setTimeout(() => {
        if (!printWindow.closed) { printWindow.focus(); printWindow.print(); }
      }, 120);
    } catch {
      printWindow.close();
      this.showError('exams.error.print');
    }
  }

  classLabel(level: number): string {
    const name = this.classes().find((item) => item.classLevel === level)?.name;
    return name && name !== 'Class ' + level ? name : this.i18n.formatClassLevel(level);
  }

  examClassLabel(exam: ExamSummary): string {
    return exam.className && exam.className !== 'Class ' + exam.classLevel
      ? exam.className : this.classLabel(exam.classLevel);
  }

  resultLabel(result: ExamResult): string { return this.i18n.t('exams.result.' + result); }
  number(value: number | null): string { return value === null ? this.i18n.t('common.notAvailable') : this.i18n.formatNumber(value, { maximumFractionDigits: 2 }); }
  date(value: string): string { return this.i18n.formatDate(new Date(value + 'T00:00:00'), { day: 'numeric', month: 'short', year: 'numeric' }); }
  clearFeedback(): void { this.error.set(null); this.success.set(null); }

  private setClass(level: number): void {
    this.selectedClassLevel.set(level);
    this.batchFilter = '';
    this.createBatchId = '';
    this.subjectId = '';
    this.subjects.set([]);
    this.batches.set([]);
    this.exams.set([]);
    this.clearSelectedExam();
    this.clearFeedback();
    if (level) { this.loadClassContext(); this.loadExams(); }
  }

  private loadExams(selectId: string | null = null, retainRegister = false): void {
    const level = this.selectedClassLevel();
    if (!level) return;
    const version = ++this.examsVersion;
    const selectionVersion = this.selectionVersion;
    this.examsLoading.set(true);
    this.examsFailed.set(false);
    this.api.list(level, this.batchFilter || undefined).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (exams) => {
        if (version !== this.examsVersion || level !== this.selectedClassLevel()) return;
        this.exams.set(exams);
        this.examsLoading.set(false);
        if (selectionVersion !== this.selectionVersion || this.draftCount() || this.busy()) return;
        const candidate = retainRegister ? selectId : selectId && exams.some((exam) => exam.id === selectId) ? selectId : exams[0]?.id ?? null;
        if (candidate && candidate !== this.selectedExamId()) {
          this.selectedExamId.set(candidate);
          this.loadRegister(candidate);
        } else if (candidate && !retainRegister) {
          this.loadRegister(candidate);
        } else if (!candidate) {
          this.clearSelectedExam();
        }
      },
      error: (error: unknown) => {
        if (version !== this.examsVersion) return;
        this.examsLoading.set(false);
        this.examsFailed.set(true);
        this.error.set(this.apiError(error, 'exams.error.list'));
      },
    });
  }

  private loadRegister(examId: string): void {
    const version = ++this.registerVersion;
    this.registerLoading.set(true);
    this.registerFailed.set(false);
    this.api.register(examId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (register) => {
        if (version !== this.registerVersion || examId !== this.selectedExamId()) return;
        this.updateRegister(register);
        this.registerLoading.set(false);
      },
      error: (error: unknown) => {
        if (version !== this.registerVersion || examId !== this.selectedExamId()) return;
        this.registerLoading.set(false);
        this.registerFailed.set(true);
        this.error.set(this.apiError(error, 'exams.error.register'));
      },
    });
  }

  private setDraft(row: ExamResultRow, draft: MarkDraft): void {
    const register = this.register();
    if (!register || !register.rows.some((item) => item.studentId === row.studentId)) return;
    if (this.draftExamId && this.draftExamId !== register.exam.id && this.draftCount()) return;
    this.draftExamId = register.exam.id;
    const score = draft.isAbsent || draft.score.trim() === '' ? null : Number(draft.score);
    this.drafts.update((current) => {
      const next = { ...current };
      if (score === row.score && draft.isAbsent === row.isAbsent) delete next[row.studentId];
      else next[row.studentId] = draft;
      return next;
    });
  }

  private canLeaveRegister(): boolean {
    if (!this.draftCount()) return true;
    this.showError('exams.error.unsaved');
    return false;
  }

  private clearSelectedExam(): void {
    this.selectionVersion++;
    this.registerVersion++;
    this.register.set(null);
    this.selectedExamId.set(null);
    this.registerLoading.set(false);
    this.registerFailed.set(false);
    this.drafts.set({});
    this.draftExamId = null;
  }

  private updateRegister(register: ExamRegister): void {
    if (this.searchExamId === register.exam.id) {
      this.searchExamId = null;
      this.selectedClassLevel.set(register.exam.classLevel);
      this.batchFilter = register.exam.batchId ?? '';
      this.loadClassContext();
      this.loadExams(register.exam.id, true);
    }
    this.register.set(register);
    this.exams.update((items) => items.map((exam) => exam.id === register.exam.id ? register.exam : exam));
  }

  private showError(key: string): void { this.clearFeedback(); this.error.set(this.i18n.t(key)); }

  private apiError(error: unknown, fallback: string): string {
    if (!(error instanceof HttpErrorResponse)) return this.i18n.t(fallback);
    if (error.status === 0) return this.i18n.t('exams.error.connection');
    const body = error.error as { detail?: unknown; errors?: Record<string, unknown> } | null;
    let detail = typeof body?.detail === 'string' ? body.detail : null;
    if (!detail && body?.errors) {
      for (const values of Object.values(body.errors)) {
        if (Array.isArray(values) && typeof values[0] === 'string') { detail = values[0]; break; }
      }
    }
    return this.i18n.errorMessage(detail, fallback);
  }

  private printDocument(register: ExamRegister): string {
    const text = (key: string) => escapeHtml(this.i18n.t(key));
    const exam = register.exam;
    const rows = register.rows.map((row, index) => '<tr><td>' + (index + 1) + '</td><td>'
      + escapeHtml(row.studentNo || '-') + '</td><td>' + escapeHtml(row.fullName) + '</td><td>'
      + (row.isAbsent ? text('exams.result.Absent') : escapeHtml(this.number(row.score))) + '</td><td>'
      + escapeHtml(this.resultLabel(row.result)) + '</td><td>' + escapeHtml(this.number(row.rank)) + '</td></tr>').join('');
    const metadata = [
      [text('exams.class'), this.examClassLabel(exam)],
      [text('exams.batch'), exam.batchName || this.i18n.t('exams.allBatches')],
      [text('exams.subject'), exam.subjectName], [text('exams.date'), this.date(exam.examDate)],
      [text('exams.totalMarks'), this.number(exam.totalMarks)], [text('exams.passMarks'), this.number(exam.passMarks)],
      [text('exams.state'), this.i18n.t(exam.isPublished ? 'exams.published' : 'exams.draft')],
    ].map(([label, value]) => '<div><dt>' + label + '</dt><dd>' + escapeHtml(value) + '</dd></div>').join('');
    return '<!doctype html><html lang="' + escapeHtml(this.i18n.language()) + '"><head><meta charset="utf-8"><title>'
      + escapeHtml(this.i18n.t('app.name') + ' - ' + exam.title) + '</title><style>'
      + '@page{size:A4 portrait;margin:12mm}*{box-sizing:border-box}body{font-family:"Noto Sans Bengali","Segoe UI",sans-serif;color:#20334d;font-size:10pt;margin:0}'
      + 'header{border-bottom:2px solid #6159e9;padding-bottom:5mm;margin-bottom:5mm}.brand{color:#6159e9;font-weight:800}h1{font-size:20pt;margin:2mm 0}'
      + 'dl{display:grid;grid-template-columns:1fr 1fr;gap:2mm 8mm}dl div{display:flex;gap:3mm}dt{color:#697b93}dd{margin:0;font-weight:700;overflow-wrap:anywhere}'
      + 'table{border-collapse:collapse;width:100%;table-layout:fixed}th,td{border:1px solid #dce3ef;padding:2.5mm;text-align:left;overflow-wrap:anywhere;font-size:8.5pt}th{background:#f1efff}th:first-child{width:8mm}th:nth-child(2){width:32mm}th:nth-child(4),th:nth-child(5),th:nth-child(6){width:24mm}tr{break-inside:avoid}thead{display:table-header-group}'
      + 'footer{margin-top:6mm;font-size:8pt;color:#71819a}@media print{body{-webkit-print-color-adjust:exact;print-color-adjust:exact}}</style></head><body>'
      + '<header><div class="brand">' + text('app.name') + '</div><h1>' + escapeHtml(exam.title) + '</h1><p>' + text('exams.results') + '</p></header><dl>' + metadata + '</dl>'
      + '<p>' + text('exams.passed') + ': ' + register.summary.passedCount + ' | ' + text('exams.failed') + ': ' + register.summary.failedCount
      + ' | ' + text('exams.absent') + ': ' + register.summary.absentCount + ' | ' + text('exams.pending') + ': ' + register.summary.pendingCount + '</p>'
      + '<table><thead><tr><th>#</th><th>' + text('exams.studentNo') + '</th><th>' + text('exams.learner') + '</th><th>' + text('exams.score') + '</th><th>' + text('exams.result') + '</th><th>' + text('exams.rank') + '</th></tr></thead><tbody>'
      + rows + '</tbody></table><footer>' + text('exams.printedOn') + ': ' + escapeHtml(this.i18n.formatDate(new Date(), { dateStyle: 'medium', timeStyle: 'short' })) + '</footer></body></html>';
  }
}

function validScore(value: number | null, maximum: number): boolean {
  return value !== null && Number.isFinite(value) && value >= 0 && value <= maximum
    && Math.abs(value * 100 - Math.round(value * 100)) < 0.000001;
}

function businessDateInput(): string {
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Dhaka', year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(new Date());
  return ['year', 'month', 'day'].map((type) => parts.find((part) => part.type === type)?.value).join('-');
}

function isDateInput(value: string): boolean {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value)) return false;
  const parsed = new Date(value + 'T00:00:00Z');
  return !Number.isNaN(parsed.getTime()) && parsed.toISOString().slice(0, 10) === value;
}

function escapeHtml(value: string): string {
  return value.replace(/[&<>"']/g, (character) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[character]!);
}

