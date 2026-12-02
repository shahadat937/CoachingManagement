import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AcademicApi } from '../../academic/data/academic.api';
import { AcademicClassSummary } from '../../academic/data/academic.models';
import { AttendanceApi } from '../data/attendance.api';
import {
  AttendanceSource,
  AttendanceStatus,
  AttendanceStudent,
  MonthlyAttendanceHistory,
  MonthlyAttendanceHistoryEntry,
} from '../data/attendance.models';

@Component({
  selector: 'app-student-attendance-history',
  standalone: true,
  imports: [FormsModule, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    :host { display: block; } * { box-sizing: border-box; }
    .back { color: #635be1; display: inline-flex; font-size: .74rem; font-weight: 800; margin-bottom: .85rem; text-decoration: none; } .back:hover { text-decoration: underline; }
    .head { align-items: flex-end; display: flex; gap: 1rem; justify-content: space-between; margin: .2rem 0 1.25rem; } .eyebrow { color: #7169eb; font-size: .7rem; font-weight: 850; letter-spacing: .09em; margin: 0 0 .42rem; text-transform: uppercase; } h1 { color: #1b2d48; font-size: clamp(1.5rem, 3vw, 2.1rem); letter-spacing: -.045em; line-height: 1.08; margin: 0; } .description { color: #718199; font-size: .84rem; line-height: 1.5; margin: .48rem 0 0; max-width: 46rem; }
    .notice { align-items: center; background: #fff4f4; border: 1px solid #ffd8dc; border-radius: .72rem; color: #a74753; display: flex; font-size: .78rem; gap: .65rem; justify-content: space-between; margin-bottom: 1rem; padding: .72rem .85rem; } .notice button { background: transparent; border: 0; color: inherit; cursor: pointer; font: inherit; font-weight: 850; padding: .1rem; }
    .panel { background: #fff; border: 1px solid #e5eaf4; border-radius: 1rem; overflow: hidden; } .panel + .panel { margin-top: 1rem; } .panel-head { align-items: flex-start; border-bottom: 1px solid #edf0f5; display: flex; gap: .8rem; justify-content: space-between; padding: 1rem 1.1rem; } .panel-head h2 { color: #30425f; font-size: .98rem; margin: 0; } .panel-head p { color: #8492a7; font-size: .71rem; line-height: 1.45; margin: .23rem 0 0; }
    .search-form { display: grid; gap: .7rem; grid-template-columns: minmax(12rem, 1.5fr) minmax(8rem, .7fr) minmax(8rem, .7fr) auto; padding: 1rem 1.1rem; } .field { display: grid; gap: .32rem; } label { color: #60728b; font-size: .66rem; font-weight: 850; } input, select { background: #fff; border: 1px solid #dce4f0; border-radius: .56rem; color: #334761; font: inherit; font-size: .76rem; min-width: 0; outline: 0; padding: .61rem .65rem; width: 100%; } input:focus, select:focus { border-color: #7169eb; box-shadow: 0 0 0 3px rgba(113, 105, 235, .12); } input:disabled, select:disabled { background: #f7f8fc; color: #8997aa; }
    .primary { align-self: end; background: #6159e9; border: 0; border-radius: .6rem; box-shadow: 0 7px 16px rgba(91, 80, 224, .18); color: #fff; cursor: pointer; font: inherit; font-size: .72rem; font-weight: 800; padding: .66rem .82rem; white-space: nowrap; } .primary:disabled { cursor: not-allowed; opacity: .58; }
    .student-results { border-top: 1px solid #edf0f5; display: grid; grid-template-columns: repeat(auto-fit, minmax(13rem, 1fr)); gap: .55rem; padding: .85rem 1.1rem 1.05rem; } .student-card { background: #fbfcff; border: 1px solid #e3e8f2; border-radius: .7rem; color: #43566f; cursor: pointer; display: grid; gap: .28rem; padding: .7rem .75rem; text-align: left; } .student-card:hover { border-color: #c8c3f7; } .student-card.selected { background: #f1f0ff; border-color: #746be8; box-shadow: inset 3px 0 #6259e9; } .student-card strong { color: #30445f; font-size: .77rem; } .student-card span { color: #7e8da2; font-size: .65rem; } .inactive { color: #a36b37 !important; font-weight: 800; }
    .empty, .loading { color: #8492a7; font-size: .76rem; line-height: 1.45; margin: 0; padding: 1.25rem 1.1rem; text-align: center; } .loading { align-items: center; display: flex; gap: .45rem; justify-content: center; } .loading i { animation: pulse 1s ease-in-out infinite alternate; background: #736be9; border-radius: 50%; height: .42rem; width: .42rem; } @keyframes pulse { from { opacity: .35; } to { opacity: 1; } }
    .report-identity { align-items: center; background: linear-gradient(110deg, #f5f4ff, #f7fcff); border-bottom: 1px solid #e5e9f5; display: flex; gap: .8rem; justify-content: space-between; padding: 1rem 1.1rem; } .report-identity h2 { color: #2e405e; font-size: 1rem; margin: 0; } .report-identity p { color: #79899f; font-size: .71rem; margin: .26rem 0 0; } .identity-tags { align-items: center; display: flex; flex-wrap: wrap; gap: .42rem; justify-content: flex-end; } .month-badge, .inactive-badge { background: #fff; border: 1px solid #d8d4fa; border-radius: 100px; color: #5d55d5; font-size: .67rem; font-weight: 850; padding: .35rem .52rem; white-space: nowrap; } .inactive-badge { border-color: #f2d9bd; color: #a36b37; }
    .summary { display: grid; gap: .55rem; grid-template-columns: repeat(7, minmax(0, 1fr)); padding: .9rem 1.1rem; } .metric { border: 1px solid #e6ebf4; border-radius: .68rem; padding: .6rem .63rem; } .metric span { color: #7b8ba1; display: block; font-size: .61rem; font-weight: 800; } .metric strong { color: #304560; display: block; font-size: 1rem; margin-top: .27rem; } .metric.rate { border-top: 3px solid #6259e9; } .metric.present { border-top: 3px solid #2aa77a; } .metric.late { border-top: 3px solid #e09a43; } .metric.absent { border-top: 3px solid #d46b76; } .metric.excused { border-top: 3px solid #8278e5; }
    .table-wrap { border-top: 1px solid #edf0f5; overflow-x: auto; } table { border-collapse: collapse; min-width: 44rem; width: 100%; } th { background: #fafbfe; border-bottom: 1px solid #e9edf5; color: #78879f; font-size: .63rem; letter-spacing: .06em; padding: .68rem .85rem; text-align: left; text-transform: uppercase; } td { border-bottom: 1px solid #eef1f6; color: #4a5d77; font-size: .73rem; padding: .72rem .85rem; vertical-align: middle; } tr:last-child td { border-bottom: 0; } .subject { color: #314661; font-weight: 800; } .muted { color: #8290a4; font-size: .67rem; } .status { border-radius: 100px; display: inline-flex; font-size: .63rem; font-weight: 850; padding: .27rem .46rem; } .status.Present { background: #e7f8f1; color: #168663; } .status.Late { background: #fff4e8; color: #c87835; } .status.Absent { background: #fff0f1; color: #c45761; } .status.Excused { background: #f0efff; color: #695ee2; } .status.unmarked { background: #f1f3f7; color: #7f8ca0; }
    @media (max-width: 900px) { .search-form { grid-template-columns: repeat(2, minmax(0, 1fr)); } .summary { grid-template-columns: repeat(4, minmax(0, 1fr)); } } @media (max-width: 640px) { .head, .panel-head, .report-identity { align-items: stretch; flex-direction: column; } .search-form { grid-template-columns: 1fr; } .primary { width: 100%; } .summary { grid-template-columns: repeat(2, minmax(0, 1fr)); } .student-results { grid-template-columns: 1fr; } }
  `,
  template: `
    <a class="back" routerLink="/attendance">{{ i18n.t('attendance.historyBack') }}</a>
    <section class="head">
      <div>
        <p class="eyebrow">{{ i18n.t('attendance.historyEyebrow') }}</p>
        <h1>{{ i18n.t('attendance.historyTitle') }}</h1>
        <p class="description">{{ i18n.t('attendance.historyDescription') }}</p>
      </div>
    </section>

    @if (error(); as message) {
      <div class="notice" role="alert"><span>{{ message }}</span><button type="button" (click)="clearError()" [attr.aria-label]="i18n.t('attendance.dismissError')">{{ i18n.t('attendance.close') }}</button></div>
    }

    <section class="panel" aria-labelledby="attendance-history-filters">
      <header class="panel-head"><div><h2 id="attendance-history-filters">{{ i18n.t('attendance.historyFindLearner') }}</h2><p>{{ i18n.t('attendance.historyFindDescription') }}</p></div></header>
      <form class="search-form" (submit)="searchStudents($event)">
        <div class="field"><label for="history-student-search">{{ i18n.t('attendance.historySearchLabel') }}</label><input id="history-student-search" type="search" [ngModel]="searchText" (ngModelChange)="searchText = $event" name="studentSearch" [placeholder]="i18n.t('attendance.historySearchPlaceholder')" [disabled]="studentsLoading()" /></div>
        <div class="field"><label for="history-class">{{ i18n.t('attendance.historyClassFilter') }}</label><select id="history-class" [ngModel]="classFilter" (ngModelChange)="classFilter = numberValue($event)" name="classFilter" [disabled]="studentsLoading() || classesLoading()"><option [ngValue]="0">{{ i18n.t('attendance.historyAllClasses') }}</option>@for (level of classLevels(); track level) { <option [ngValue]="level">{{ classLabel(level) }}</option> }</select>@if (classesFailed()) { <span role="alert">{{ i18n.t('academic.error.unableLoadSetup') }}</span><button type="button" (click)="loadClasses()">{{ i18n.t('academic.refreshClasses') }}</button> }</div>
        <div class="field"><label for="history-month">{{ i18n.t('attendance.historyMonth') }}</label><input id="history-month" type="month" [ngModel]="month()" (ngModelChange)="setMonth($event)" name="month" [disabled]="historyLoading()" /></div>
        <button class="primary" type="submit" [disabled]="studentsLoading()">{{ studentsLoading() ? i18n.t('attendance.historySearching') : i18n.t('attendance.historySearch') }}</button>
      </form>
      @if (studentsLoading()) {
        <p class="loading"><i></i>{{ i18n.t('attendance.historySearching') }}</p>
      } @else if (students().length) {
        <div class="student-results" role="list" [attr.aria-label]="i18n.t('attendance.historyResults')">
          @for (student of students(); track student.studentId) {
            <button type="button" class="student-card" [class.selected]="selectedStudent()?.studentId === student.studentId" (click)="selectStudent(student)" [attr.aria-pressed]="selectedStudent()?.studentId === student.studentId">
              <strong>{{ student.fullName }}</strong>@if (student.studentNo) { <span>{{ i18n.t('attendance.historyStudentNo', { studentNo: student.studentNo }) }}</span> }<span>{{ classLabel(student.classLevel) }}</span>@if (!student.isActive) { <span class="inactive">{{ i18n.t('attendance.historyInactive') }}</span> }
            </button>
          }
        </div>
      } @else {
        <p class="empty">{{ i18n.t('attendance.historyNoStudents') }}</p>
      }
    </section>

    <section class="panel" aria-labelledby="attendance-history-report">
      @if (historyLoading()) {
        <p class="loading"><i></i>{{ i18n.t('attendance.historyLoading') }}</p>
      } @else {
        @if (history(); as report) {
        <header class="report-identity"><div><p class="eyebrow">{{ i18n.t('attendance.historySelected') }}</p><h2 id="attendance-history-report">{{ report.fullName }}</h2><p>@if (selectedStudent()?.studentNo; as studentNo) { {{ i18n.t('attendance.historyStudentNo', { studentNo }) }} · }{{ classLabel(report.classLevel) }} · {{ formatMonth(report.month) }}</p></div><div class="identity-tags">@if (!report.isActive) { <span class="inactive-badge">{{ i18n.t('attendance.historyInactive') }}</span> }<span class="month-badge">{{ formatPercent(report.attendancePercentage) }}</span></div></header>
        <section class="summary" [attr.aria-label]="i18n.t('attendance.historySummary')">
          <article class="metric rate"><span>{{ i18n.t('attendance.historyAttendanceRate') }}</span><strong>{{ formatPercent(report.attendancePercentage) }}</strong></article>
          <article class="metric"><span>{{ i18n.t('attendance.historyTotalSessions') }}</span><strong>{{ report.totalSessions }}</strong></article>
          <article class="metric"><span>{{ i18n.t('attendance.historyMarked') }}</span><strong>{{ report.markedSessions }}</strong></article>
          <article class="metric present"><span>{{ i18n.t('attendance.present') }}</span><strong>{{ report.presentCount }}</strong></article>
          <article class="metric late"><span>{{ i18n.t('attendance.late') }}</span><strong>{{ report.lateCount }}</strong></article>
          <article class="metric absent"><span>{{ i18n.t('attendance.absent') }}</span><strong>{{ report.absentCount }}</strong></article>
          <article class="metric excused"><span>{{ i18n.t('attendance.excused') }}</span><strong>{{ report.excusedCount }}</strong></article>
          <article class="metric"><span>{{ i18n.t('attendance.unmarked') }}</span><strong>{{ report.unmarkedCount }}</strong></article>
        </section>
        <div class="table-wrap">
          @if (report.entries.length) {
            <table><thead><tr><th>{{ i18n.t('attendance.historyDate') }}</th><th>{{ i18n.t('attendance.historySubject') }}</th><th>{{ i18n.t('attendance.room') }}</th><th>{{ i18n.t('attendance.status') }}</th><th>{{ i18n.t('attendance.source') }}</th><th>{{ i18n.t('attendance.markedAt') }}</th></tr></thead><tbody>
              @for (entry of report.entries; track entry.sessionId) { <tr><td class="muted">{{ formatDate(entry.startsAt) }}</td><td class="subject">{{ historyEntryLabel(entry) }}</td><td class="muted">{{ entry.roomCode }}</td><td><span class="status" [class]="entry.status ?? 'unmarked'">{{ statusLabel(entry.status) }}</span></td><td class="muted">{{ sourceLabel(entry.source) }}</td><td class="muted">{{ formatDateTime(entry.markedAt) }}</td></tr> }
            </tbody></table>
          } @else { <p class="empty">{{ i18n.t('attendance.historyNoEntries') }}</p> }
        </div>
        } @else {
          <p class="empty">{{ i18n.t('attendance.historyChooseStudent') }}</p>
        }
      }
    </section>
  `,
})
export class StudentAttendanceHistoryComponent implements OnInit {
  readonly i18n = inject(I18nService);
  private readonly attendanceApi = inject(AttendanceApi);
  private readonly academicApi = inject(AcademicApi);

  readonly classSummaries = signal<AcademicClassSummary[]>([]);
  readonly classLevels = computed(() => this.classSummaries().map((item) => item.classLevel));
  readonly classesLoading = signal(false);
  readonly classesFailed = signal(false);
  readonly students = signal<AttendanceStudent[]>([]);
  readonly selectedStudent = signal<AttendanceStudent | null>(null);
  readonly history = signal<MonthlyAttendanceHistory | null>(null);
  readonly studentsLoading = signal(false);
  readonly historyLoading = signal(false);
  readonly error = signal<string | null>(null);
  readonly month = signal(currentMonthInput());

  searchText = '';
  classFilter = 0;
  private studentSearchVersion = 0;
  private historyLoadVersion = 0;

  ngOnInit(): void {
    this.loadClasses();
    this.loadStudents();
  }

  loadClasses(): void {
    if (this.classesLoading()) {
      return;
    }
    this.classesLoading.set(true);
    this.classesFailed.set(false);
    this.academicApi.classes().subscribe({
      next: (classes) => {
        this.classSummaries.set([...classes].sort((left, right) => left.classLevel - right.classLevel));
        this.classesLoading.set(false);
        if (this.classFilter && !this.classLevels().includes(this.classFilter)) {
          this.classFilter = 0;
          this.loadStudents();
        }
      },
      error: () => {
        this.classesLoading.set(false);
        this.classesFailed.set(true);
      },
    });
  }

  searchStudents(event?: Event): void {
    event?.preventDefault();
    this.loadStudents();
  }

  selectStudent(student: AttendanceStudent): void {
    if (this.selectedStudent()?.studentId === student.studentId && this.history()) {
      return;
    }

    this.selectedStudent.set(student);
    this.history.set(null);
    this.clearError();
    this.loadHistory(student.studentId);
  }

  setMonth(value: string): void {
    if (!isMonthInput(value) || value === this.month()) {
      return;
    }

    this.month.set(value);
    this.clearError();
    const student = this.selectedStudent();
    if (student) {
      this.loadHistory(student.studentId);
    }
  }

  numberValue(value: string | number): number {
    return Number(value) || 0;
  }

  classLabel(classLevel: number): string {
    const name = this.classSummaries().find((item) => item.classLevel === classLevel)?.name;
    return name && name !== `Class ${classLevel}`
      ? name
      : this.i18n.t('attendance.classLabel', { classLevel });
  }

  clearError(): void {
    this.error.set(null);
  }

  statusLabel(status: AttendanceStatus | null): string {
    if (!status) {
      return this.i18n.t('attendance.notMarked');
    }
    const key: Record<AttendanceStatus, string> = {
      Present: 'attendance.present',
      Late: 'attendance.late',
      Absent: 'attendance.absent',
      Excused: 'attendance.excused',
    };
    return this.i18n.t(key[status]);
  }

  sourceLabel(source: AttendanceSource | null): string {
    if (!source) {
      return this.i18n.t('attendance.notMarked');
    }
    return this.i18n.t(source === 'Device' ? 'attendance.device' : 'attendance.manual');
  }

  historyEntryLabel(entry: MonthlyAttendanceHistoryEntry): string {
    return entry.sessionKind === 'Batch'
      ? this.i18n.t('attendance.batchAttendance')
      : entry.subjectName || this.i18n.t('attendance.subjectAttendance');
  }

  formatMonth(value: string): string {
    const date = new Date(`${value}-01T00:00:00`);
    return Number.isNaN(date.getTime()) ? value : this.i18n.formatDate(date, { month: 'long', year: 'numeric' });
  }

  formatDate(value: string): string {
    return this.i18n.formatDate(new Date(value), { day: 'numeric', month: 'short', year: 'numeric' });
  }

  formatDateTime(value: string | null): string {
    if (!value) {
      return this.i18n.t('attendance.notMarked');
    }
    return this.i18n.formatDate(new Date(value), { day: 'numeric', month: 'short', hour: 'numeric', minute: '2-digit' });
  }

  formatPercent(value: number): string {
    const formatter = new Intl.NumberFormat(this.i18n.language() === 'bn' ? 'bn-BD' : 'en-BD', {
      maximumFractionDigits: 1,
      minimumFractionDigits: 0,
    });
    return `${formatter.format(value)}%`;
  }

  private loadStudents(): void {
    const version = ++this.studentSearchVersion;
    this.studentsLoading.set(true);
    this.clearError();
    this.attendanceApi.students(this.searchText, this.classFilter || undefined, 20).subscribe({
      next: (students) => {
        if (version !== this.studentSearchVersion) {
          return;
        }
        this.students.set(students);
        this.studentsLoading.set(false);
        const selected = this.selectedStudent();
        if (selected && !students.some((student) => student.studentId === selected.studentId)) {
          this.selectedStudent.set(null);
          this.history.set(null);
          this.historyLoadVersion++;
        }
      },
      error: (error: unknown) => {
        if (version !== this.studentSearchVersion) {
          return;
        }
        this.students.set([]);
        this.studentsLoading.set(false);
        this.error.set(this.apiError(error, 'attendance.historyErrorStudents'));
      },
    });
  }

  private loadHistory(studentId: string): void {
    const month = this.month();
    const version = ++this.historyLoadVersion;
    this.historyLoading.set(true);
    this.attendanceApi.monthlyHistory(studentId, month).subscribe({
      next: (history) => {
        if (version !== this.historyLoadVersion || this.selectedStudent()?.studentId !== studentId || this.month() !== month) {
          return;
        }
        this.history.set(history);
        this.historyLoading.set(false);
      },
      error: (error: unknown) => {
        if (version !== this.historyLoadVersion || this.selectedStudent()?.studentId !== studentId || this.month() !== month) {
          return;
        }
        this.historyLoading.set(false);
        this.error.set(this.apiError(error, 'attendance.historyErrorHistory'));
      },
    });
  }

  private apiError(error: unknown, fallbackKey: string): string {
    if (!(error instanceof HttpErrorResponse)) {
      return this.i18n.t(fallbackKey);
    }

    const detail = problemDetail(error.error);
    if (detail) {
      return this.i18n.errorMessage(detail, fallbackKey);
    }

    return this.i18n.t(error.status === 0 ? 'attendance.error.serviceUnreachable' : fallbackKey);
  }
}

function currentMonthInput(): string {
  const now = new Date();
  const offset = now.getTimezoneOffset() * 60_000;
  return new Date(now.getTime() - offset).toISOString().slice(0, 7);
}

function isMonthInput(value: string): boolean {
  return /^\d{4}-(0[1-9]|1[0-2])$/.test(value);
}

function problemDetail(value: unknown): string | null {
  if (!isRecord(value)) {
    return null;
  }
  const detail = value['detail'];
  const title = value['title'];
  return typeof detail === 'string' && detail.trim()
    ? detail
    : typeof title === 'string' && title.trim()
      ? title
      : null;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return value !== null && typeof value === 'object';
}
