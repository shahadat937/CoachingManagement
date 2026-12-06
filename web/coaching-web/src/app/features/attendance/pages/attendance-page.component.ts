import { AccessFacade } from '../../../core/access/access.facade';
import { AccessDirective } from '../../../core/access/access.directive';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AcademicApi } from '../../academic/data/academic.api';
import { AcademicBatch, AcademicClassSummary, AcademicSubject } from '../../academic/data/academic.models';
import { AttendanceApi } from '../data/attendance.api';
import {
  AttendanceRegister,
  AttendanceRegisterRow,
  AttendanceSession,
  AttendanceSessionKind,
  AttendanceSource,
  AttendanceStatus,
} from '../data/attendance.models';

@Component({
  selector: 'app-attendance-page',
  standalone: true,
  imports: [AccessDirective, FormsModule, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    :host { display: block; } * { box-sizing: border-box; }
    .page-head { align-items: end; display: flex; gap: 1rem; justify-content: space-between; margin: .25rem 0 1.25rem; } .eyebrow { color: #7169eb; font-size: .7rem; font-weight: 850; letter-spacing: .09em; margin: 0 0 .42rem; text-transform: uppercase; } h1 { color: #1b2d48; font-size: clamp(1.5rem, 3vw, 2.1rem); letter-spacing: -.045em; line-height: 1.08; margin: 0; } .description { color: #718199; font-size: .84rem; line-height: 1.5; margin: .48rem 0 0; max-width: 46rem; } .head-actions { align-items: center; display: flex; flex-wrap: wrap; gap: .55rem; justify-content: flex-end; } .today { background: #eef8f5; border: 1px solid #d5efe6; border-radius: .7rem; color: #197b5a; font-size: .72rem; font-weight: 800; padding: .62rem .72rem; white-space: nowrap; } .report-link { background: #fff; border: 1px solid #d8d4fa; border-radius: .7rem; color: #5b54d2; font-size: .72rem; font-weight: 850; padding: .62rem .72rem; text-decoration: none; white-space: nowrap; } .report-link:hover { background: #f4f3ff; }
    .notice { align-items: center; border-radius: .72rem; display: flex; font-size: .78rem; gap: .6rem; justify-content: space-between; margin: 0 0 1rem; padding: .72rem .85rem; } .notice.success { background: #effbf6; border: 1px solid #ccefe1; color: #197451; } .notice.error { background: #fff4f4; border: 1px solid #ffd8dc; color: #a74753; } .notice button { background: transparent; border: 0; color: inherit; cursor: pointer; font: inherit; font-weight: 800; padding: .1rem; }
    .class-panel, .panel, .register-panel { background: #fff; border: 1px solid #e5eaf4; border-radius: 1rem; overflow: hidden; } .class-panel { margin-bottom: 1rem; padding: 1rem; } .section-head { align-items: flex-start; display: flex; gap: .8rem; justify-content: space-between; margin-bottom: .8rem; } .section-head h2 { color: #31445f; font-size: .95rem; margin: 0; } .section-head p { color: #8391a5; font-size: .71rem; line-height: 1.4; margin: .22rem 0 0; }
    .class-grid { display: grid; gap: .45rem; grid-template-columns: repeat(6, minmax(0, 1fr)); } .class-choice { background: #fafbfe; border: 1px solid #e5eaf4; border-radius: .67rem; color: #52627a; cursor: pointer; font: inherit; font-size: .72rem; font-weight: 800; padding: .6rem .35rem; transition: background .16s ease, border-color .16s ease, color .16s ease; } .class-choice:hover { border-color: #c4c0f8; } .class-choice.selected { background: #6259e9; border-color: #6259e9; color: #fff; box-shadow: 0 6px 14px rgba(91, 80, 224, .18); }
    .workspace { display: grid; gap: 1rem; grid-template-columns: minmax(18rem, .88fr) minmax(20rem, 1.12fr); margin-bottom: 1rem; } .panel-head { align-items: flex-start; border-bottom: 1px solid #edf0f5; display: flex; gap: .8rem; justify-content: space-between; padding: 1rem 1.1rem; } .panel-head h2 { color: #30425f; font-size: .95rem; margin: 0; } .panel-head p { color: #8492a7; font-size: .7rem; line-height: 1.4; margin: .24rem 0 0; } .date-control { display: grid; gap: .28rem; } .date-control label { color: #718199; font-size: .63rem; font-weight: 800; text-align: right; } input, select { background: #fff; border: 1px solid #dce4f0; border-radius: .56rem; color: #334761; font: inherit; font-size: .75rem; min-width: 0; outline: 0; padding: .58rem .62rem; width: 100%; } input:focus, select:focus { border-color: #7169eb; box-shadow: 0 0 0 3px rgba(113, 105, 235, .12); } select:disabled, input:disabled { background: #f7f8fc; color: #8997aa; cursor: not-allowed; }
    .composer { display: grid; gap: .7rem; padding: .95rem 1.1rem 1.1rem; } .mode-toggle { background: #f7f8fc; border: 1px solid #e1e6f0; border-radius: .62rem; display: grid; gap: .28rem; grid-template-columns: repeat(2, minmax(0, 1fr)); padding: .25rem; } .mode-toggle button { background: transparent; border: 0; border-radius: .43rem; color: #62738a; cursor: pointer; font: inherit; font-size: .68rem; font-weight: 800; padding: .48rem .42rem; } .mode-toggle button.selected { background: #fff; box-shadow: 0 2px 6px rgba(48, 68, 95, .12); color: #5d55d5; } .mode-toggle button:disabled { cursor: not-allowed; opacity: .58; } .field-grid { display: grid; gap: .65rem; grid-template-columns: minmax(0, 1.35fr) minmax(7rem, .75fr); } .field { display: grid; gap: .3rem; } .field label { color: #62738a; font-size: .67rem; font-weight: 800; } .time-grid { display: grid; gap: .65rem; grid-template-columns: repeat(2, minmax(0, 1fr)); } .form-hint { color: #8997aa; font-size: .66rem; line-height: 1.4; margin: 0; } .form-hint.warning { color: #a56f28; } .primary, .secondary { border-radius: .6rem; cursor: pointer; font: inherit; font-size: .72rem; font-weight: 800; padding: .62rem .76rem; } .primary { background: #6159e9; border: 0; box-shadow: 0 7px 16px rgba(91, 80, 224, .18); color: #fff; } .secondary { background: #fff; border: 1px solid #dbe2ee; color: #596b85; } .primary:disabled, .secondary:disabled { cursor: not-allowed; opacity: .58; }
    .sessions { list-style: none; margin: 0; padding: 0; } .session { border-bottom: 1px solid #eef1f6; } .session:last-child { border-bottom: 0; } .session button { background: #fff; border: 0; cursor: pointer; display: grid; gap: .22rem; padding: .82rem 1.1rem; text-align: left; width: 100%; } .session button:hover { background: #fafbfe; } .session button.selected { background: linear-gradient(100deg, #f1f0ff, #fbfbff); box-shadow: inset 3px 0 #6259e9; } .session-top { align-items: center; display: flex; gap: .6rem; justify-content: space-between; } .session strong { color: #354963; font-size: .77rem; } .session-time, .session-room { color: #8090a5; font-size: .66rem; } .tag { background: #edf8f4; border-radius: 100px; color: #168362; font-size: .62rem; font-weight: 850; padding: .25rem .43rem; white-space: nowrap; } .empty { color: #8492a7; font-size: .76rem; line-height: 1.45; margin: 0; padding: 1.3rem 1.1rem; text-align: center; }
    .register-panel { margin-top: 1rem; } .register-head { align-items: flex-start; background: linear-gradient(110deg, #f5f4ff, #f7fcff); border-bottom: 1px solid #e5e9f5; display: flex; gap: 1rem; justify-content: space-between; padding: 1rem 1.1rem; } .register-head h2 { color: #2e405e; font-size: 1rem; margin: 0; } .register-head-actions { align-items: center; display: flex; flex-wrap: wrap; gap: .5rem; justify-content: flex-end; } .register-tool { align-items: center; display: inline-flex; gap: .35rem; white-space: nowrap; } .register-meta { color: #7b8ba2; font-size: .7rem; line-height: 1.45; margin: .28rem 0 0; } .summary { display: grid; gap: .5rem; grid-template-columns: repeat(6, minmax(0, 1fr)); padding: .85rem 1.1rem; } .metric { border: 1px solid #e6ebf4; border-radius: .68rem; padding: .58rem .62rem; } .metric span { color: #7b8ba1; display: block; font-size: .61rem; font-weight: 800; } .metric strong { color: #304560; display: block; font-size: 1rem; margin-top: .26rem; } .metric.present { border-top: 3px solid #2aa77a; } .metric.late { border-top: 3px solid #e09a43; } .metric.absent { border-top: 3px solid #d46b76; } .metric.excused { border-top: 3px solid #8278e5; }
    .register-actions { align-items: center; border-bottom: 1px solid #edf0f5; display: flex; flex-wrap: wrap; gap: .55rem; justify-content: space-between; padding: .75rem 1.1rem; } .quick-actions { display: flex; flex-wrap: wrap; gap: .42rem; } .quick-actions button { background: #f7f8fc; border: 1px solid #e1e6f0; border-radius: .45rem; color: #5e7089; cursor: pointer; font: inherit; font-size: .65rem; font-weight: 800; padding: .4rem .5rem; } .quick-actions button:hover { border-color: #cfcaf8; color: #6159e9; } .save-copy { color: #78879d; font-size: .67rem; margin: 0 auto 0 0; } .table-wrap { overflow-x: auto; } table { border-collapse: collapse; min-width: 54rem; width: 100%; } th { background: #fafbfe; border-bottom: 1px solid #e9edf5; color: #78879f; font-size: .63rem; letter-spacing: .06em; padding: .66rem .85rem; text-align: left; text-transform: uppercase; } td { border-bottom: 1px solid #eef1f6; color: #4a5d77; font-size: .73rem; padding: .72rem .85rem; vertical-align: middle; } tr:last-child td { border-bottom: 0; } .student { color: #314661; font-weight: 800; } .student-number, .source, .marked-at { color: #8290a4; font-size: .67rem; } .status { border-radius: 100px; display: inline-flex; font-size: .63rem; font-weight: 850; padding: .27rem .46rem; } .status.Present { background: #e7f8f1; color: #168663; } .status.Late { background: #fff4e8; color: #c87835; } .status.Absent { background: #fff0f1; color: #c45761; } .status.Excused { background: #f0efff; color: #695ee2; } .status.unmarked { background: #f1f3f7; color: #7f8ca0; } .mark-actions { display: flex; flex-wrap: wrap; gap: .3rem; } .mark-actions button { background: #fff; border: 1px solid #dfe5ee; border-radius: .42rem; color: #63748d; cursor: pointer; font: inherit; font-size: .62rem; font-weight: 800; padding: .32rem .4rem; } .mark-actions button:hover, .mark-actions button.selected { background: #f0efff; border-color: #cfcaf8; color: #5d55d5; } .mark-actions button:disabled { cursor: default; opacity: .5; }
    .visually-hidden { clip: rect(0 0 0 0); clip-path: inset(50%); height: 1px; overflow: hidden; position: absolute; white-space: nowrap; width: 1px; } .import-preview { background: #fbfcff; border-bottom: 1px solid #e7ebf3; display: grid; gap: .65rem; padding: .85rem 1.1rem 1rem; } .import-counts { display: flex; flex-wrap: wrap; gap: .35rem; } .import-issues { padding-left: 1.1rem; } .loading { align-items: center; color: #78879c; display: inline-flex; font-size: .68rem; gap: .4rem; } .loading i { animation: pulse 1s ease-in-out infinite alternate; background: #736be9; border-radius: 50%; height: .42rem; width: .42rem; } @keyframes pulse { from { opacity: .35; } to { opacity: 1; } }
    @media (max-width: 900px) { .workspace { grid-template-columns: 1fr; } .class-grid { grid-template-columns: repeat(4, minmax(0, 1fr)); } } @media (max-width: 640px) { .page-head, .register-head, .panel-head { align-items: stretch; flex-direction: column; } .today, .date-control label { text-align: left; } .class-grid { grid-template-columns: repeat(3, minmax(0, 1fr)); } .field-grid, .time-grid { grid-template-columns: 1fr; } .summary { grid-template-columns: repeat(2, minmax(0, 1fr)); } .register-actions { align-items: stretch; flex-direction: column; } .save-copy { margin: 0; } .primary, .secondary { width: 100%; } } @media (max-width: 380px) { .class-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
  `,
  template: `
    <section class="page-head">
      <div>
        <p class="eyebrow">{{ i18n.t('attendance.eyebrow') }}</p>
        <h1>{{ i18n.t('attendance.title') }}</h1>
        <p class="description">{{ i18n.t('attendance.centreDescription') }}</p>
      </div>
      <div class="head-actions">
        <a class="report-link" routerLink="/attendance/history">{{ i18n.t('attendance.monthlyHistory') }}</a>
        @if (selectedClassLevel()) { <div class="today">{{ i18n.t('academic.selectedClass') }}: {{ classLabel(selectedClassLevel()) }}</div> }
      </div>
    </section>

    @if (success(); as message) { <div class="notice success" role="status"><span>{{ message }}</span><button type="button" (click)="clearFeedback()" [attr.aria-label]="i18n.t('attendance.dismissSuccess')">{{ i18n.t('attendance.close') }}</button></div> }
    @if (error(); as message) { <div class="notice error" role="alert"><span>{{ message }}</span><button type="button" (click)="clearFeedback()" [attr.aria-label]="i18n.t('attendance.dismissError')">{{ i18n.t('attendance.close') }}</button></div> }

    <section class="class-panel" aria-labelledby="attendance-class-title">
      <header class="section-head">
        <div><h2 id="attendance-class-title">{{ i18n.t('attendance.chooseClass') }}</h2><p>{{ i18n.t('attendance.classDescription') }}</p></div>
        @if (classesLoading() || subjectsLoading() || batchesLoading() || sessionsLoading()) { <span class="loading"><i></i>{{ i18n.t('attendance.refreshing') }}</span> }
      </header>
      <div class="class-grid" role="list" [attr.aria-label]="i18n.t('attendance.classLevels')">
        @for (level of classLevels(); track level) {
          <button type="button" class="class-choice" [class.selected]="selectedClassLevel() === level" (click)="selectClass(level)" [attr.aria-pressed]="selectedClassLevel() === level">{{ classLabel(level) }}</button>
        }
      </div>
      @if (!classesLoading() && classesLoaded() && !classLevels().length) { <p class="empty">{{ i18n.t('academic.noConfiguredClasses') }} <a routerLink="/academic">{{ i18n.t('academic.title') }}</a></p> }
      <button class="secondary" type="button" (click)="loadClasses()" [disabled]="classesLoading() || creating() || savingRegister()">{{ i18n.t('academic.refreshClasses') }}</button>
    </section>

    @if (classLevels().length) {
    <section class="workspace">
      <section class="panel" aria-labelledby="new-session-title">
        <header class="panel-head">
          <div><h2 id="new-session-title">{{ i18n.t('attendance.newSession') }}</h2><p>{{ i18n.t('attendance.newSessionDescription') }}</p></div>
          <div class="date-control"><label for="attendance-date">{{ i18n.t('attendance.sessionDate') }}</label><input id="attendance-date" type="date" [ngModel]="selectedDate()" (ngModelChange)="selectDate($event)" [disabled]="creating()" /></div>
        </header>
        <div class="composer">
          <div class="field">
            <label>{{ i18n.t('attendance.sessionMode') }}</label>
            <div class="mode-toggle" role="group" [attr.aria-label]="i18n.t('attendance.sessionMode')">
              <button type="button" [class.selected]="sessionKind === 'Subject'" (click)="selectSessionKind('Subject')" [disabled]="creating()" [attr.aria-pressed]="sessionKind === 'Subject'">{{ i18n.t('attendance.subjectAttendance') }}</button>
              <button type="button" [class.selected]="sessionKind === 'Batch'" (click)="selectSessionKind('Batch')" [disabled]="creating()" [attr.aria-pressed]="sessionKind === 'Batch'">{{ i18n.t('attendance.batchAttendance') }}</button>
            </div>
          </div>
          @if (sessionKind === 'Subject') {
          <div class="field">
            <label for="attendance-subject">{{ i18n.t('attendance.subject') }}</label>
            <select id="attendance-subject" [ngModel]="selectedSubjectId" (ngModelChange)="selectedSubjectId = $event" [disabled]="subjectsLoading() || creating() || !subjects().length">
              <option value="">{{ i18n.t('attendance.chooseSubject') }}</option>
              @for (subject of subjects(); track subject.id) { <option [value]="subject.id">{{ subject.name }} · {{ subject.code }}</option> }
            </select>
          </div>
          @if (!subjectsLoading() && !subjects().length) { <p class="form-hint warning">{{ i18n.t('attendance.noSubjects') }}</p> }
          } @else {
            <p class="form-hint">{{ i18n.t('attendance.batchAttendanceHint') }}</p>
          }
          <div class="field">
            <label for="attendance-batch">{{ i18n.t('attendance.batch') }}</label>
            <select id="attendance-batch" [ngModel]="selectedBatchId" (ngModelChange)="selectedBatchId = $event" [disabled]="batchesLoading() || creating() || !batches().length">
              <option value="">{{ i18n.t('attendance.chooseBatch') }}</option>
              @for (batch of batches(); track batch.id) { <option [value]="batch.id">{{ batch.name }}</option> }
            </select>
          </div>
          @if (!batchesLoading() && !batches().length) { <p class="form-hint warning">{{ i18n.t('attendance.noBatches') }}</p> }
          <div class="field-grid">
            <div class="field"><label for="attendance-room">{{ i18n.t('attendance.room') }}</label><input id="attendance-room" type="text" [ngModel]="roomCode" (ngModelChange)="roomCode = $event" [placeholder]="i18n.t('attendance.roomPlaceholder')" [disabled]="creating()" /></div>
            <div class="field"><label for="attendance-late-after">{{ i18n.t('attendance.lateAfter') }}</label><input id="attendance-late-after" type="text" [value]="i18n.t('attendance.lateAfterDefault')" disabled /></div>
          </div>
          <div class="time-grid">
            <div class="field"><label for="attendance-start">{{ i18n.t('attendance.startTime') }}</label><input id="attendance-start" type="time" [ngModel]="startTime" (ngModelChange)="startTime = $event" [disabled]="creating()" /></div>
            <div class="field"><label for="attendance-end">{{ i18n.t('attendance.endTime') }}</label><input id="attendance-end" type="time" [ngModel]="endTime" (ngModelChange)="endTime = $event" [disabled]="creating()" /></div>
          </div>
          <p class="form-hint">{{ i18n.t('attendance.sessionHint') }}</p>
          <button class="primary" type="button" (click)="createSession()" [disabled]="creating() || batchesLoading() || !batches().length || (sessionKind === 'Subject' && (subjectsLoading() || !subjects().length))" [appAccess]="'student-attendance.create'">{{ creating() ? i18n.t('attendance.creatingSession') : i18n.t('attendance.createSession') }}</button>
        </div>
      </section>

      <section class="panel" aria-labelledby="sessions-title">
        <header class="panel-head">
          <div><h2 id="sessions-title">{{ i18n.t('attendance.sessionsForDay') }}</h2><p>{{ dateLabel(selectedDate()) }}</p></div>
          <div class="head-actions">
            <div class="date-control"><label for="attendance-session-batch-filter">{{ i18n.t('attendance.sessionBatchFilter') }}</label><select id="attendance-session-batch-filter" [ngModel]="sessionListBatchId" (ngModelChange)="selectSessionBatchFilter($event)" [disabled]="batchesLoading()"><option value="">{{ i18n.t('attendance.allBatches') }}</option>@for (batch of batches(); track batch.id) { <option [value]="batch.id">{{ batch.name }}</option> }</select></div>
            <button class="secondary" type="button" (click)="reloadSessions()" [disabled]="sessionsLoading()">{{ i18n.t('attendance.refresh') }}</button>
          </div>
        </header>
        @if (sessionsLoading()) {
          <p class="empty"><span class="loading"><i></i>{{ i18n.t('attendance.loadingSessions') }}</span></p>
        } @else if (sessions().length) {
          <ul class="sessions">
            @for (session of sessions(); track session.id) {
              <li class="session"><button type="button" [class.selected]="selectedSessionId() === session.id" (click)="selectSession(session.id)" [attr.aria-pressed]="selectedSessionId() === session.id">
                <span class="session-top"><strong>{{ sessionLabel(session) }}</strong><span class="tag">{{ classLabel(session.classLevel) }} / {{ batchLabel(session.batchName) }}</span></span>
                <span class="session-time">{{ formatTime(session.startsAt) }} – {{ formatTime(session.endsAt) }}</span>
                <span class="session-room">{{ i18n.t('attendance.room') }}: {{ session.roomCode }}</span>
              </button></li>
            }
          </ul>
        } @else { <p class="empty">{{ i18n.t('attendance.noSessionsForDay') }}</p> }
      </section>
    </section>

    @if (selectedSession(); as session) {
      <section class="register-panel" aria-labelledby="register-title">
        <header class="register-head">
          <div>
            <p class="eyebrow">{{ i18n.t('attendance.liveRegister') }}</p>
            <h2 id="register-title">{{ sessionLabel(session) }}</h2>
            <p class="register-meta">{{ classLabel(session.classLevel) }} · {{ session.roomCode }} · {{ formatDateTime(session.startsAt) }} – {{ formatTime(session.endsAt) }}</p>
            <p class="register-meta">{{ i18n.t('attendance.batch') }}: {{ batchLabel(session.batchName) }}</p>
          </div>
          <div class="register-head-actions">
            @if (register(); as loadedRegister) {
              <input #attendanceImportInput class="visually-hidden" type="file" accept=".csv,text/csv" (change)="onImportFileSelected($event)" [disabled]="savingRegister() || importReading() || !loadedRegister.rows.length" [attr.aria-label]="i18n.t('attendance.importCsvAria', { sessionName: sessionLabel(session) })" [appAccess]="'student-attendance.edit'" />
              <button class="secondary register-tool" type="button" (click)="attendanceImportInput.click()" [appAccess]="'student-attendance.edit'" [disabled]="savingRegister() || importReading() || !loadedRegister.rows.length" [attr.aria-describedby]="!loadedRegister.rows.length ? 'attendance-roster-empty' : null">{{ importReading() ? i18n.t('attendance.importingCsv') : i18n.t('attendance.importCsv') }}</button>
              <button class="secondary register-tool" type="button" (click)="downloadImportTemplate()">{{ i18n.t('attendance.downloadImportTemplate') }}</button>
              <button class="secondary register-tool" type="button" (click)="printRegister()" [attr.aria-label]="i18n.t('attendance.printRegisterAria', { sessionName: sessionLabel(session) })"><span aria-hidden="true">⎙</span>{{ i18n.t('attendance.printRegister') }}</button>
            }
            <span class="tag">{{ session.lateAfterMinutes }} {{ i18n.t('attendance.minutesLate') }}</span>
          </div>
        </header>

        @if (registerLoading()) {
          <p class="empty"><span class="loading"><i></i>{{ i18n.t('attendance.loadingRegister') }}</span></p>
        } @else {
          @if (register(); as activeRegister) {
          <section class="summary" [attr.aria-label]="i18n.t('attendance.registerSummary')">
            <article class="metric"><span>{{ i18n.t('attendance.totalStudents') }}</span><strong>{{ attendanceSummary().total }}</strong></article>
            <article class="metric present"><span>{{ i18n.t('attendance.present') }}</span><strong>{{ attendanceSummary().present }}</strong></article>
            <article class="metric late"><span>{{ i18n.t('attendance.late') }}</span><strong>{{ attendanceSummary().late }}</strong></article>
            <article class="metric absent"><span>{{ i18n.t('attendance.absent') }}</span><strong>{{ attendanceSummary().absent }}</strong></article>
            <article class="metric excused"><span>{{ i18n.t('attendance.excused') }}</span><strong>{{ attendanceSummary().excused }}</strong></article>
            <article class="metric"><span>{{ i18n.t('attendance.unmarked') }}</span><strong>{{ attendanceSummary().unmarked }}</strong></article>
          </section>
          @if (activeRegister.rows.length) {
            <div class="register-actions">
              <div class="quick-actions">
                <button type="button" (click)="setAll('Present')" [appAccess]="'student-attendance.edit'">{{ i18n.t('attendance.setAllPresent') }}</button>
                <button type="button" (click)="setAll('Absent')" [appAccess]="'student-attendance.edit'">{{ i18n.t('attendance.setAllAbsent') }}</button>
                <button type="button" (click)="clearDrafts()" [disabled]="!draftCount() || savingRegister()">{{ i18n.t('attendance.discardChanges') }}</button>
              </div>
              <p class="save-copy">{{ i18n.t(draftCount() === 1 ? 'attendance.changesReadyOne' : 'attendance.changesReadyOther', { count: draftCount() }) }}</p>
              <button class="primary" type="button" (click)="saveRegister()" [disabled]="!draftCount() || savingRegister()" [appAccess]="'student-attendance.edit'">{{ savingRegister() ? i18n.t('attendance.savingRegister') : i18n.t('attendance.saveRegister') }}</button>
            </div>
            @if (importPreview(); as preview) {
              <section class="import-preview" aria-live="polite" [attr.aria-label]="i18n.t('attendance.importPreview')">
                <div><h3>{{ i18n.t('attendance.importPreview') }}</h3><p class="form-hint">{{ i18n.t('attendance.importFileName', { fileName: preview.fileName }) }} · {{ i18n.t('attendance.importFormatHint') }}</p></div>
                <button class="secondary" type="button" (click)="cancelImport()" [disabled]="savingRegister()">{{ i18n.t('attendance.importCancel') }}</button>
                <div class="import-counts">
                  <span class="tag">{{ i18n.t('attendance.importRowsRead', { count: preview.dataRowCount }) }}</span>
                  <span class="tag">{{ i18n.t(preview.marks.length === 1 ? 'attendance.importReadyOne' : 'attendance.importReadyOther', { count: preview.marks.length }) }}</span>
                  @if (preview.blankRows) { <span class="tag">{{ i18n.t('attendance.importBlankRows', { count: preview.blankRows }) }}</span> }
                  @if (preview.unknownRows) { <span class="tag">{{ i18n.t('attendance.importUnknownRows', { count: preview.unknownRows }) }}</span> }
                  @if (preview.duplicateRows) { <span class="tag">{{ i18n.t('attendance.importDuplicateRows', { count: preview.duplicateRows }) }}</span> }
                  @if (preview.invalidStatusRows) { <span class="tag">{{ i18n.t('attendance.importInvalidStatusRows', { count: preview.invalidStatusRows }) }}</span> }
                </div>
                @if (preview.issues.length) { <ul class="import-issues form-hint warning">@for (issue of preview.issues; track $index) { <li>{{ importIssueLabel(issue) }}</li> }@if (preview.additionalIssueCount) { <li>{{ i18n.t('attendance.importMoreIssues', { count: preview.additionalIssueCount }) }}</li> }</ul> }
                @if (preview.marks.length) {
                  <div class="quick-actions"><button type="button" (click)="applyImportPreview()" [disabled]="savingRegister()" [appAccess]="'student-attendance.edit'">{{ i18n.t(preview.marks.length === 1 ? 'attendance.importApplyOne' : 'attendance.importApplyOther', { count: preview.marks.length }) }}</button></div>
                  <p class="form-hint warning">{{ i18n.t('attendance.importSaveReminder') }} {{ i18n.t('attendance.importReplaceWarning') }}</p>
                }
              </section>
            }
            <div class="table-wrap">
              <table>
                <thead><tr><th>{{ i18n.t('attendance.student') }}</th><th>{{ i18n.t('attendance.studentNo') }}</th><th>{{ i18n.t('attendance.status') }}</th><th>{{ i18n.t('attendance.source') }}</th><th>{{ i18n.t('attendance.markedAt') }}</th><th>{{ i18n.t('attendance.markAttendance') }}</th></tr></thead>
                <tbody>
                  @for (row of activeRegister.rows; track row.studentId) {
                    <tr>
                      <td class="student">{{ row.fullName }}</td>
                      <td class="student-number">{{ row.studentNo || i18n.t('common.notAvailable') }}</td>
                      <td><span class="status" [class]="statusClass(displayStatus(row))">{{ statusLabel(displayStatus(row)) }}</span></td>
                      <td class="source">{{ sourceLabel(row.source) }}</td>
                      <td class="marked-at">{{ row.markedAt ? formatTime(row.markedAt) : i18n.t('attendance.notMarked') }}</td>
                      <td><div class="mark-actions">@for (status of statuses; track status) { <button type="button" [class.selected]="displayStatus(row) === status" (click)="setStatus(row, status)" [disabled]="savingRegister()" [appAccess]="'student-attendance.edit'">{{ statusLabel(status) }}</button> }</div></td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          } @else {
            <p id="attendance-roster-empty" class="empty">{{ i18n.t('attendance.rosterEmpty') }}</p>
          }
          }
        }
      </section>
    } @else {
      <section class="register-panel"><p class="empty">{{ i18n.t('attendance.selectSessionPrompt') }}</p></section>
    }
    }
  `,
})
export class AttendancePageComponent implements OnInit {
  readonly access = inject(AccessFacade);
  readonly i18n = inject(I18nService);
  private readonly attendanceApi = inject(AttendanceApi);
  private readonly academicApi = inject(AcademicApi);

  readonly classSummaries = signal<AcademicClassSummary[]>([]);
  readonly classLevels = computed(() => this.classSummaries().map((item) => item.classLevel));
  readonly classesLoading = signal(false);
  readonly classesLoaded = signal(false);
  readonly statuses: AttendanceStatus[] = ['Present', 'Late', 'Absent', 'Excused'];
  readonly selectedClassLevel = signal(0);
  readonly selectedDate = signal(localDateInput());
  readonly subjects = signal<AcademicSubject[]>([]);
  readonly batches = signal<AcademicBatch[]>([]);
  readonly sessions = signal<AttendanceSession[]>([]);
  readonly selectedSessionId = signal<string | null>(null);
  readonly register = signal<AttendanceRegister | null>(null);
  readonly drafts = signal<Record<string, AttendanceStatus>>({});
  readonly subjectsLoading = signal(false);
  readonly batchesLoading = signal(false);
  readonly sessionsLoading = signal(false);
  readonly registerLoading = signal(false);
  readonly creating = signal(false);
  readonly savingRegister = signal(false);
  readonly importReading = signal(false);
  readonly importPreview = signal<AttendanceImportPreview | null>(null);
  readonly error = signal<string | null>(null);
  readonly success = signal<string | null>(null);

  selectedSubjectId = '';
  sessionKind: AttendanceSessionKind = 'Subject';
  selectedBatchId = '';
  sessionListBatchId = '';
  roomCode = '';
  startTime = '09:00';
  endTime = '10:00';

  private sessionsLoadVersion = 0;
  private batchesLoadVersion = 0;
  private registerLoadVersion = 0;

  readonly selectedSession = computed(() => this.register()?.session
    ?? this.sessions().find((session) => session.id === this.selectedSessionId()) ?? null);
  readonly draftCount = computed(() => Object.keys(this.drafts()).length);
  readonly attendanceSummary = computed<AttendanceSummary>(() => {
    const draft = this.drafts();
    const summary: AttendanceSummary = { total: 0, present: 0, late: 0, absent: 0, excused: 0, unmarked: 0 };
    for (const row of this.register()?.rows ?? []) {
      summary.total++;
      const status = draft[row.studentId] ?? row.status;
      switch (status) {
        case 'Present': summary.present++; break;
        case 'Late': summary.late++; break;
        case 'Absent': summary.absent++; break;
        case 'Excused': summary.excused++; break;
        default: summary.unmarked++;
      }
    }
    return summary;
  });

  ngOnInit(): void {
    this.loadClasses();
  }

  loadClasses(): void {
    if (this.classesLoading() || this.creating() || this.savingRegister()) {
      return;
    }
    this.classesLoading.set(true);
    this.clearFeedback();
    this.academicApi.classes().subscribe({
      next: (classes) => {
        this.classSummaries.set([...classes].sort((left, right) => left.classLevel - right.classLevel));
        this.classesLoaded.set(true);
        this.classesLoading.set(false);
        const previous = this.selectedClassLevel();
        const selected = this.classLevels().includes(previous) ? previous : this.classLevels()[0] ?? 0;
        if (selected !== previous) {
          this.selectedClassLevel.set(selected);
          this.selectedSubjectId = '';
          this.selectedBatchId = '';
          this.sessionListBatchId = '';
          this.resetSelectedSession();
        }
        if (selected) {
          this.loadClassContext();
        } else {
          this.subjects.set([]);
          this.batches.set([]);
          this.sessions.set([]);
        }
      },
      error: () => {
        this.classesLoading.set(false);
        this.error.set(this.i18n.t('academic.error.unableLoadSetup'));
      },
    });
  }

  selectClass(classLevel: number): void {
    if (!this.classLevels().includes(classLevel) || classLevel === this.selectedClassLevel() || this.creating() || this.savingRegister()) {
      return;
    }

    this.selectedClassLevel.set(classLevel);
    this.selectedSubjectId = '';
    this.selectedBatchId = '';
    this.sessionListBatchId = '';
    this.resetSelectedSession();
    this.clearFeedback();
    this.loadClassContext();
  }

  selectSessionKind(sessionKind: AttendanceSessionKind): void {
    if (sessionKind === this.sessionKind || this.creating()) {
      return;
    }

    this.sessionKind = sessionKind;
    this.clearFeedback();
  }

  selectDate(date: string): void {
    if (!isDateInput(date) || date === this.selectedDate()) {
      return;
    }

    this.selectedDate.set(date);
    this.resetSelectedSession();
    this.clearFeedback();
    this.loadSessions();
  }

  reloadSessions(): void {
    this.clearFeedback();
    this.loadSessions(this.selectedSessionId());
  }

  selectSessionBatchFilter(batchId: string): void {
    if (batchId === this.sessionListBatchId) {
      return;
    }

    this.sessionListBatchId = batchId;
    this.resetSelectedSession();
    this.clearFeedback();
    this.loadSessions();
  }

  selectSession(sessionId: string): void {
    if (sessionId === this.selectedSessionId() && this.register() && !this.registerLoading()) {
      return;
    }

    this.selectedSessionId.set(sessionId);
    this.register.set(null);
    this.drafts.set({});
    this.importPreview.set(null);
    this.clearFeedback();
    this.loadRegister(sessionId);
  }

  createSession(): void {
    if (!(this.access.can('student-attendance.create'))) return;
    if (this.creating()) {
      return;
    }

    const sessionKind = this.sessionKind;
    const subject = this.subjects().find((candidate) => candidate.id === this.selectedSubjectId);
    const batch = this.batches().find((candidate) => candidate.id === this.selectedBatchId);
    const roomCode = normalize(this.roomCode);
    const startsAt = localDateTime(this.selectedDate(), this.startTime);
    const endsAt = localDateTime(this.selectedDate(), this.endTime);
    if (sessionKind === 'Subject' && !subject) {
      this.showError('attendance.error.chooseSubject');
      return;
    }
    if (!batch) {
      this.showError('attendance.error.chooseBatch');
      return;
    }
    if (!roomCode) {
      this.showError('attendance.error.roomRequired');
      return;
    }
    if (!startsAt || !endsAt || endsAt <= startsAt) {
      this.showError('attendance.error.timeRange');
      return;
    }

    this.creating.set(true);
    this.clearFeedback();
    const createRequest = sessionKind === 'Batch'
      ? this.attendanceApi.createBatchSession({
        classLevel: this.selectedClassLevel(),
        batchId: batch.id,
        batchName: batch.name,
        roomCode,
        startsAt: startsAt.toISOString(),
        endsAt: endsAt.toISOString(),
      })
      : this.attendanceApi.createSession({
        classLevel: this.selectedClassLevel(),
        batchId: batch.id,
        batchName: batch.name,
        subjectId: subject!.id,
        subjectName: subject!.name,
        roomCode,
        startsAt: startsAt.toISOString(),
        endsAt: endsAt.toISOString(),
      });

    createRequest.subscribe({
      next: ({ id }) => {
        this.creating.set(false);
        this.success.set(sessionKind === 'Batch'
          ? this.i18n.t('attendance.success.batchSessionCreated', { batchName: batch.name })
          : this.i18n.t('attendance.success.sessionCreated', { subjectName: subject!.name }));
        this.sessionListBatchId = batch.id;
        this.loadSessions(id);
      },
      error: (error: unknown) => {
        this.creating.set(false);
        this.error.set(this.apiError(error, 'attendance.error.unableCreateSession'));
      },
    });
  }

  setStatus(row: AttendanceRegisterRow, status: AttendanceStatus): void {
    if (!(this.access.can('student-attendance.edit'))) return;
    if (this.savingRegister()) {
      return;
    }

    this.drafts.update((current) => {
      const next = { ...current };
      if (row.status === status) {
        delete next[row.studentId];
      } else {
        next[row.studentId] = status;
      }
      return next;
    });
  }

  setAll(status: AttendanceStatus): void {
    if (!(this.access.can('student-attendance.edit'))) return;
    if (this.savingRegister()) {
      return;
    }

    const next: Record<string, AttendanceStatus> = {};
    for (const row of this.register()?.rows ?? []) {
      if (row.status !== status) {
        next[row.studentId] = status;
      }
    }
    this.drafts.set(next);
  }

  clearDrafts(): void {
    if (!this.savingRegister()) {
      this.drafts.set({});
    }
  }

  saveRegister(): void {
    if (!(this.access.can('student-attendance.edit'))) return;
    const session = this.selectedSession();
    const marks = Object.entries(this.drafts()).map(([studentId, status]) => ({ studentId, status }));
    if (!session || !marks.length || this.savingRegister()) {
      return;
    }

    this.savingRegister.set(true);
    this.importPreview.set(null);
    this.clearFeedback();
    this.attendanceApi.saveRegister(session.id, { marks }).subscribe({
      next: () => {
        this.savingRegister.set(false);
        this.drafts.set({});
        this.success.set(this.i18n.t(
          marks.length === 1 ? 'attendance.success.registerSavedOne' : 'attendance.success.registerSavedOther',
          { count: marks.length },
        ));
        this.loadRegister(session.id);
      },
      error: (error: unknown) => {
        this.savingRegister.set(false);
        this.error.set(this.apiError(error, 'attendance.error.unableSaveRegister'));
      },
    });
  }

  async onImportFileSelected(event: Event): Promise<void> {
    if (!(this.access.can('student-attendance.edit'))) return;
    const input = event.target;
    if (!(input instanceof HTMLInputElement)) {
      return;
    }

    const file = input.files?.item(0);
    // Allow the same file to be selected again after cancelling or fixing it.
    input.value = '';
    if (!file) {
      return;
    }

    await this.readAttendanceImport(file);
  }

  downloadImportTemplate(): void {
    if (typeof window === 'undefined' || typeof document === 'undefined' || !window.URL?.createObjectURL) {
      return;
    }

    const learnerRows = (this.register()?.rows ?? [])
      .filter((row): row is AttendanceRegisterRow & { studentNo: string } => !!row.studentNo)
      .map((row) => `${escapeCsvValue(row.studentNo)},`);
    const contents = ['studentNo,status', ...(learnerRows.length ? learnerRows : ['STUDENT-001,'])].join('\r\n') + '\r\n';
    const url = window.URL.createObjectURL(new Blob([contents], { type: 'text/csv;charset=utf-8' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = 'attendance-import-template.csv';
    link.style.display = 'none';
    document.body.appendChild(link);
    link.click();
    link.remove();
    window.setTimeout(() => window.URL.revokeObjectURL(url), 0);
  }

  applyImportPreview(): void {
    if (!(this.access.can('student-attendance.edit'))) return;
    const preview = this.importPreview();
    const register = this.register();
    if (!preview?.marks.length || this.savingRegister()) {
      return;
    }
    if (!register || register.session.id !== preview.sessionId) {
      this.importPreview.set(null);
      this.showError('attendance.error.importSessionChanged');
      return;
    }

    const rowsById = new Map(register.rows.map((row) => [row.studentId, row]));
    if (preview.marks.some((mark) => !rowsById.has(mark.studentId))) {
      this.importPreview.set(null);
      this.showError('attendance.error.importSessionChanged');
      return;
    }
    let changedCount = 0;
    this.drafts.update((current) => {
      const next = { ...current };
      for (const mark of preview.marks) {
        const row = rowsById.get(mark.studentId);
        const displayedStatus = current[mark.studentId] ?? row?.status;
        if (displayedStatus !== mark.status) {
          changedCount++;
        }
        if (row?.status === mark.status) {
          delete next[mark.studentId];
        } else {
          next[mark.studentId] = mark.status;
        }
      }
      return next;
    });
    this.importPreview.set(null);
    this.clearFeedback();
    this.success.set(changedCount
      ? this.i18n.t(
        changedCount === 1 ? 'attendance.success.importAppliedOne' : 'attendance.success.importAppliedOther',
        { count: changedCount },
      )
      : this.i18n.t('attendance.success.importNoChanges'));
  }

  cancelImport(): void {
    this.importPreview.set(null);
    this.clearFeedback();
  }

  importIssueLabel(issue: AttendanceImportIssue): string {
    switch (issue.kind) {
      case 'blank':
        return this.i18n.t('attendance.importIssueBlank', { row: issue.row });
      case 'unknown':
        return this.i18n.t('attendance.importIssueUnknown', { row: issue.row, studentNo: issue.studentNo! });
      case 'duplicate':
        return this.i18n.t('attendance.importIssueDuplicate', { row: issue.row, studentNo: issue.studentNo! });
      case 'invalidStatus':
        return this.i18n.t('attendance.importIssueInvalidStatus', { row: issue.row, status: issue.status! });
    }
  }

  printRegister(): void {
    const register = this.register();
    if (!register || typeof window === 'undefined') {
      return;
    }

    const printWindow = window.open('', '_blank', 'popup=yes,width=1024,height=900');
    if (!printWindow) {
      this.clearFeedback();
      this.error.set(this.i18n.t('attendance.error.unableOpenPrint'));
      return;
    }

    try {
      printWindow.opener = null;
      printWindow.document.open();
      printWindow.document.write(this.registerPrintDocument(register, new Date()));
      printWindow.document.close();
      printWindow.onafterprint = () => printWindow.close();
      window.setTimeout(() => {
        if (!printWindow.closed) {
          printWindow.focus();
          printWindow.print();
        }
      }, 120);
    } catch {
      printWindow.close();
      this.clearFeedback();
      this.error.set(this.i18n.t('attendance.error.unableOpenPrint'));
    }
  }

  displayStatus(row: AttendanceRegisterRow): AttendanceStatus | null {
    return this.drafts()[row.studentId] ?? row.status;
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

  statusClass(status: AttendanceStatus | null): string {
    return status ?? 'unmarked';
  }

  sourceLabel(source: AttendanceSource | null): string {
    if (source === 'Device') {
      return this.i18n.t('attendance.device');
    }
    if (source === 'Manual') {
      return this.i18n.t('attendance.manual');
    }
    return this.i18n.t('attendance.notMarked');
  }

  classLabel(classLevel: number): string {
    const name = this.classSummaries().find((item) => item.classLevel === classLevel)?.name;
    if (name && name !== `Class ${classLevel}`) {
      return name;
    }
    return this.i18n.t('attendance.classLabel', { classLevel });
  }

  batchLabel(batchName: string | null): string {
    return batchName || this.i18n.t('attendance.unassignedBatch');
  }

  sessionLabel(session: AttendanceSession): string {
    return session.sessionKind === 'Batch'
      ? this.i18n.t('attendance.batchAttendance')
      : session.subjectName || this.i18n.t('attendance.subjectAttendance');
  }

  dateLabel(value: string): string {
    const date = localDate(value);
    return date ? this.i18n.formatDate(date, { dateStyle: 'full' }) : value;
  }

  formatDateTime(value: string): string {
    return this.i18n.formatDate(new Date(value), { dateStyle: 'medium', timeStyle: 'short' });
  }

  formatTime(value: string): string {
    return new Intl.DateTimeFormat(this.i18n.language() === 'bn' ? 'bn-BD' : 'en-BD', {
      hour: 'numeric',
      minute: '2-digit',
    }).format(new Date(value));
  }

  private registerPrintDocument(register: AttendanceRegister, printedAt: Date): string {
    const session = register.session;
    const text = (key: string, params?: Record<string, string | number>) => escapeHtml(this.i18n.t(key, params));
    const rows = register.rows.length
      ? register.rows.map((row, index) => `
          <tr>
            <td>${index + 1}</td>
            <td>${escapeHtml(row.fullName)}</td>
            <td>${escapeHtml(row.studentNo || this.i18n.t('common.notAvailable'))}</td>
            <td>${escapeHtml(this.statusLabel(row.status))}</td>
            <td>${escapeHtml(this.sourceLabel(row.source))}</td>
            <td>${escapeHtml(row.markedAt ? this.formatDateTime(row.markedAt) : this.i18n.t('attendance.notMarked'))}</td>
          </tr>`).join('')
      : `<tr><td class="empty" colspan="6">${text('attendance.printNoLearners')}</td></tr>`;
    const title = `${this.i18n.t('app.name')} - ${this.i18n.t('attendance.printTitle')} - ${this.sessionLabel(session)}`;
    const printedAtLabel = this.i18n.formatDate(printedAt, { dateStyle: 'medium', timeStyle: 'short' });
    const sessionDateTime = `${this.formatDateTime(session.startsAt)} - ${this.formatTime(session.endsAt)}`;

    return `<!doctype html>
<html lang="${escapeHtml(this.i18n.language())}">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>${escapeHtml(title)}</title>
  <style>
    @page { size: A4 portrait; margin: 10mm; }
    * { box-sizing: border-box; }
    body { color: #1d2b44; font-family: Inter, "Noto Sans Bengali", "Segoe UI", sans-serif; font-size: 10pt; margin: 0; }
    .print-header { align-items: flex-start; border-bottom: 2px solid #6259e9; display: flex; gap: 12mm; justify-content: space-between; margin-bottom: 7mm; padding-bottom: 5mm; }
    .brand { color: #6259e9; font-size: 9pt; font-weight: 800; letter-spacing: .09em; text-transform: uppercase; }
    h1 { color: #172943; font-size: 21pt; letter-spacing: -.04em; margin: 2mm 0 0; }
    .metadata { display: grid; gap: 2mm; margin: 0; min-width: 72mm; }
    .metadata div { align-items: baseline; display: grid; gap: 4mm; grid-template-columns: 29mm 1fr; }
    .metadata dt { color: #64748b; font-size: 8pt; font-weight: 700; }
    .metadata dd { color: #273b59; font-size: 9pt; font-weight: 800; margin: 0; overflow-wrap: anywhere; }
    table { border-collapse: collapse; width: 100%; }
    th { background: #f0efff; border: 1px solid #d8d4fa; color: #5149bd; font-size: 8pt; padding: 2.7mm 2.3mm; text-align: left; }
    td { border: 1px solid #e1e6f0; color: #3e516b; font-size: 8.5pt; padding: 2.5mm 2.3mm; vertical-align: top; }
    th:first-child, td:first-child { text-align: center; width: 10mm; }
    th:nth-child(3), td:nth-child(3) { width: 30mm; }
    th:nth-child(4), th:nth-child(5), td:nth-child(4), td:nth-child(5) { width: 24mm; }
    th:nth-child(6), td:nth-child(6) { width: 36mm; }
    .empty { color: #8492a7; padding: 7mm; text-align: center !important; }
    .print-footer { border-top: 1px solid #e3e7ef; color: #7c8aa0; display: flex; font-size: 7pt; justify-content: space-between; margin-top: 6mm; padding-top: 3mm; }
    @media print { body { -webkit-print-color-adjust: exact; print-color-adjust: exact; } }
  </style>
</head>
<body>
  <main>
    <header class="print-header">
      <div><div class="brand">${text('app.name')}</div><h1>${text('attendance.printTitle')}</h1></div>
      <dl class="metadata">
        <div><dt>${text('attendance.printSession')}</dt><dd>${escapeHtml(this.sessionLabel(session))}</dd></div>
        <div><dt>${text('attendance.printClass')}</dt><dd>${escapeHtml(this.classLabel(session.classLevel))}</dd></div>
        <div><dt>${text('attendance.printBatch')}</dt><dd>${escapeHtml(this.batchLabel(session.batchName))}</dd></div>
        <div><dt>${text('attendance.printRoom')}</dt><dd>${escapeHtml(session.roomCode)}</dd></div>
        <div><dt>${text('attendance.printDateTime')}</dt><dd>${escapeHtml(sessionDateTime)}</dd></div>
        <div><dt>${text('attendance.printPrintedOn')}</dt><dd>${escapeHtml(printedAtLabel)}</dd></div>
      </dl>
    </header>
    <table>
      <thead><tr><th>${text('attendance.printNumber')}</th><th>${text('attendance.printLearner')}</th><th>${text('attendance.studentNo')}</th><th>${text('attendance.status')}</th><th>${text('attendance.source')}</th><th>${text('attendance.markedAt')}</th></tr></thead>
      <tbody>${rows}</tbody>
    </table>
    <footer class="print-footer"><span>${text('attendance.printFooter')}</span><span>${text('app.name')}</span></footer>
  </main>
</body>
</html>`;
  }

  private async readAttendanceImport(file: File): Promise<void> {
    const register = this.register();
    if (!register || this.savingRegister() || this.importReading()) {
      return;
    }

    this.clearFeedback();
    this.importPreview.set(null);
    if (!isCsvImportFile(file)) {
      this.showError('attendance.error.importFileType');
      return;
    }
    if (file.size === 0) {
      this.showError('attendance.error.importFileEmpty');
      return;
    }
    if (file.size > MAX_ATTENDANCE_IMPORT_FILE_BYTES) {
      this.showError('attendance.error.importFileTooLarge');
      return;
    }

    this.importReading.set(true);
    try {
      const contents = await file.text();
      if (!contents.replace(/^\uFEFF/, '').trim()) {
        this.showError('attendance.error.importFileEmpty');
        return;
      }

      const rows = parseAttendanceCsv(contents);
      if (!rows) {
        this.showError('attendance.error.importMalformed');
        return;
      }
      if (rows.length < 2) {
        this.showError('attendance.error.importNoValidRows');
        return;
      }
      if (rows.length - 1 > MAX_ATTENDANCE_IMPORT_ROWS) {
        this.showError('attendance.error.importTooManyRows');
        return;
      }

      const [header, ...dataRows] = rows;
      const studentNoIndex = findCsvColumn(header.values, 'studentno');
      const statusIndex = findCsvColumn(header.values, 'status');
      if (studentNoIndex === null || statusIndex === null) {
        this.showError('attendance.error.importHeaders');
        return;
      }

      const preview = createAttendanceImportPreview(file.name, dataRows, studentNoIndex, statusIndex, register);
      if (this.register()?.session.id !== register.session.id) {
        return;
      }
      this.importPreview.set(preview);
      if (!preview.marks.length) {
        this.error.set(this.i18n.t('attendance.error.importNoValidRows'));
      }
    } catch {
      this.showError('attendance.error.unableReadImport');
    } finally {
      this.importReading.set(false);
    }
  }

  clearFeedback(): void {
    this.error.set(null);
    this.success.set(null);
  }

  private loadClassContext(): void {
    if (!this.selectedClassLevel()) {
      return;
    }
    this.loadSubjects();
    this.loadBatches();
    this.loadSessions();
  }

  private loadSubjects(): void {
    const classLevel = this.selectedClassLevel();
    this.subjectsLoading.set(true);
    this.academicApi.subjects(classLevel).subscribe({
      next: (subjects) => {
        if (classLevel !== this.selectedClassLevel()) {
          return;
        }
        this.subjects.set(subjects);
        this.subjectsLoading.set(false);
        if (!subjects.some((subject) => subject.id === this.selectedSubjectId)) {
          this.selectedSubjectId = '';
        }
      },
      error: (error: unknown) => {
        if (classLevel !== this.selectedClassLevel()) {
          return;
        }
        this.subjects.set([]);
        this.subjectsLoading.set(false);
        this.error.set(this.apiError(error, 'attendance.error.unableLoadSubjects'));
      },
    });
  }

  private loadBatches(): void {
    const classLevel = this.selectedClassLevel();
    const version = ++this.batchesLoadVersion;
    this.batchesLoading.set(true);
    this.academicApi.batches(classLevel).subscribe({
      next: (batches) => {
        if (version !== this.batchesLoadVersion || classLevel !== this.selectedClassLevel()) {
          return;
        }
        this.batches.set(batches);
        this.batchesLoading.set(false);
        if (!batches.some((batch) => batch.id === this.selectedBatchId)) {
          this.selectedBatchId = '';
        }
        if (this.sessionListBatchId && !batches.some((batch) => batch.id === this.sessionListBatchId)) {
          this.sessionListBatchId = '';
          this.loadSessions();
        }
      },
      error: (error: unknown) => {
        if (version !== this.batchesLoadVersion || classLevel !== this.selectedClassLevel()) {
          return;
        }
        this.batches.set([]);
        this.batchesLoading.set(false);
        this.selectedBatchId = '';
        this.sessionListBatchId = '';
        this.error.set(this.apiError(error, 'attendance.error.unableLoadBatches'));
      },
    });
  }

  private loadSessions(selectAfterLoad: string | null = null): void {
    const classLevel = this.selectedClassLevel();
    if (!classLevel) {
      return;
    }
    const date = this.selectedDate();
    const batchId = this.sessionListBatchId || undefined;
    const { startsFrom, startsTo } = dayRange(date);
    const version = ++this.sessionsLoadVersion;
    this.sessionsLoading.set(true);
    this.attendanceApi.sessions(classLevel, startsFrom, startsTo, batchId).subscribe({
      next: (sessions) => {
        if (version !== this.sessionsLoadVersion
          || classLevel !== this.selectedClassLevel()
          || date !== this.selectedDate()) {
          return;
        }

        const visibleSessions = batchId
          ? sessions.filter((session) => session.batchId === batchId)
          : sessions;
        this.sessions.set(visibleSessions);
        this.sessionsLoading.set(false);
        const selectedId = selectAfterLoad ?? this.selectedSessionId();
        if (selectedId && visibleSessions.some((session) => session.id === selectedId)) {
          this.selectSession(selectedId);
        }
      },
      error: (error: unknown) => {
        if (version !== this.sessionsLoadVersion) {
          return;
        }
        this.sessions.set([]);
        this.sessionsLoading.set(false);
        this.error.set(this.apiError(error, 'attendance.error.unableLoadSessions'));
      },
    });
  }

  private loadRegister(sessionId: string): void {
    const version = ++this.registerLoadVersion;
    this.registerLoading.set(true);
    this.attendanceApi.register(sessionId).subscribe({
      next: (register) => {
        if (version !== this.registerLoadVersion || sessionId !== this.selectedSessionId()) {
          return;
        }
        this.register.set(register);
        this.registerLoading.set(false);
      },
      error: (error: unknown) => {
        if (version !== this.registerLoadVersion || sessionId !== this.selectedSessionId()) {
          return;
        }
        this.registerLoading.set(false);
        this.error.set(this.apiError(error, 'attendance.error.unableLoadRegister'));
      },
    });
  }

  private resetSelectedSession(): void {
    this.selectedSessionId.set(null);
    this.register.set(null);
    this.drafts.set({});
    this.importPreview.set(null);
    this.registerLoadVersion++;
  }

  private showError(key: string): void {
    this.clearFeedback();
    this.error.set(this.i18n.t(key));
  }

  private apiError(error: unknown, fallbackKey: string): string {
    if (!(error instanceof HttpErrorResponse)) {
      return this.i18n.t(fallbackKey);
    }

    const validation = validationMessage(error.error);
    if (validation) {
      return this.i18n.errorMessage(validation, fallbackKey);
    }

    const detail = problemDetail(error.error);
    if (detail) {
      return this.i18n.errorMessage(detail, fallbackKey);
    }

    return this.i18n.errorMessage(
      error.status === 0 ? this.i18n.t('attendance.error.serviceUnreachable') : this.i18n.t(fallbackKey),
      fallbackKey,
    );
  }
}

interface AttendanceSummary {
  total: number;
  present: number;
  late: number;
  absent: number;
  excused: number;
  unmarked: number;
}

type AttendanceImportIssueKind = 'blank' | 'unknown' | 'duplicate' | 'invalidStatus';

interface AttendanceImportIssue {
  kind: AttendanceImportIssueKind;
  row: number;
  studentNo?: string;
  status?: string;
}

interface AttendanceImportPreview {
  sessionId: string;
  fileName: string;
  dataRowCount: number;
  marks: Array<{ studentId: string; status: AttendanceStatus }>;
  blankRows: number;
  unknownRows: number;
  duplicateRows: number;
  invalidStatusRows: number;
  issues: AttendanceImportIssue[];
  additionalIssueCount: number;
}

interface CsvRow {
  line: number;
  values: string[];
}

const MAX_ATTENDANCE_IMPORT_FILE_BYTES = 1024 * 1024;
const MAX_ATTENDANCE_IMPORT_ROWS = 500;
const MAX_ATTENDANCE_IMPORT_ISSUES = 8;
const IMPORT_STATUS_BY_VALUE: Readonly<Record<string, AttendanceStatus>> = {
  present: 'Present',
  late: 'Late',
  absent: 'Absent',
  excused: 'Excused',
};

function createAttendanceImportPreview(
  fileName: string,
  rows: CsvRow[],
  studentNoIndex: number,
  statusIndex: number,
  register: AttendanceRegister,
): AttendanceImportPreview {
  const studentsByNumber = new Map<string, AttendanceRegisterRow>();
  for (const student of register.rows) {
    if (student.studentNo) {
      studentsByNumber.set(normalizeStudentNo(student.studentNo), student);
    }
  }

  const marks: Array<{ studentId: string; status: AttendanceStatus }> = [];
  const issues: AttendanceImportIssue[] = [];
  const seenStudentIds = new Set<string>();
  let blankRows = 0;
  let unknownRows = 0;
  let duplicateRows = 0;
  let invalidStatusRows = 0;
  let additionalIssueCount = 0;

  const addIssue = (issue: AttendanceImportIssue): void => {
    if (issues.length < MAX_ATTENDANCE_IMPORT_ISSUES) {
      issues.push(issue);
    } else {
      additionalIssueCount++;
    }
  };

  for (const row of rows) {
    if (row.values.every((value) => !value.trim())) {
      blankRows++;
      addIssue({ kind: 'blank', row: row.line });
      continue;
    }

    const studentNo = row.values[studentNoIndex]?.trim() ?? '';
    const rawStatus = row.values[statusIndex]?.trim() ?? '';
    if (!studentNo || !rawStatus) {
      blankRows++;
      addIssue({ kind: 'blank', row: row.line });
      continue;
    }

    const student = studentsByNumber.get(normalizeStudentNo(studentNo));
    if (!student) {
      unknownRows++;
      addIssue({ kind: 'unknown', row: row.line, studentNo });
      continue;
    }
    if (seenStudentIds.has(student.studentId)) {
      duplicateRows++;
      addIssue({ kind: 'duplicate', row: row.line, studentNo });
      continue;
    }

    const status = IMPORT_STATUS_BY_VALUE[rawStatus.toLowerCase()];
    if (!status) {
      invalidStatusRows++;
      addIssue({ kind: 'invalidStatus', row: row.line, status: rawStatus });
      continue;
    }

    seenStudentIds.add(student.studentId);
    marks.push({ studentId: student.studentId, status });
  }

  return {
    sessionId: register.session.id,
    fileName,
    dataRowCount: rows.length,
    marks,
    blankRows,
    unknownRows,
    duplicateRows,
    invalidStatusRows,
    issues,
    additionalIssueCount,
  };
}

function parseAttendanceCsv(source: string): CsvRow[] | null {
  const text = source.charCodeAt(0) === 0xFEFF ? source.slice(1) : source;
  const rows: CsvRow[] = [];
  let row: string[] = [];
  let value = '';
  let inQuotes = false;
  let quotedField = false;
  let line = 1;
  let rowLine = 1;

  const finishField = (): void => {
    row.push(value);
    value = '';
  };
  const finishRow = (): void => {
    rows.push({ line: rowLine, values: row });
    row = [];
  };

  for (let index = 0; index < text.length; index++) {
    const character = text[index];
    if (inQuotes) {
      if (character === '"') {
        if (text[index + 1] === '"') {
          value += '"';
          index++;
        } else {
          inQuotes = false;
        }
      } else if (character === '\r') {
        if (text[index + 1] === '\n') {
          index++;
        }
        value += '\n';
        line++;
      } else {
        value += character;
        if (character === '\n') {
          line++;
        }
      }
      continue;
    }

    if (quotedField && character !== ',' && character !== '\r' && character !== '\n') {
      return null;
    }
    if (character === '"') {
      if (value.length !== 0) {
        return null;
      }
      inQuotes = true;
      quotedField = true;
    } else if (character === ',') {
      finishField();
      quotedField = false;
    } else if (character === '\r' || character === '\n') {
      finishField();
      finishRow();
      quotedField = false;
      if (character === '\r' && text[index + 1] === '\n') {
        index++;
      }
      line++;
      rowLine = line;
    } else {
      value += character;
    }
  }

  if (inQuotes) {
    return null;
  }
  if (value.length || row.length || quotedField) {
    finishField();
    finishRow();
  }
  return rows;
}

function findCsvColumn(headers: string[], expected: string): number | null {
  const matches = headers
    .map((header, index) => ({ header: header.trim().toLowerCase().replace(/[\s._-]/g, ''), index }))
    .filter((entry) => entry.header === expected);
  return matches.length === 1 ? matches[0].index : null;
}

function isCsvImportFile(file: File): boolean {
  return /\.csv$/i.test(file.name);
}

function normalizeStudentNo(value: string): string {
  return value.trim().replace(/\s+/g, ' ').toLowerCase();
}

function escapeCsvValue(value: string): string {
  return /[",\r\n]/.test(value) ? `"${value.replace(/"/g, '""')}"` : value;
}

function localDateInput(): string {
  const now = new Date();
  const offset = now.getTimezoneOffset() * 60_000;
  return new Date(now.getTime() - offset).toISOString().slice(0, 10);
}

function isDateInput(value: string): boolean {
  return /^\d{4}-\d{2}-\d{2}$/.test(value) && localDate(value) !== null;
}

function localDate(value: string): Date | null {
  const [year, month, day] = value.split('-').map(Number);
  if (!year || !month || !day) {
    return null;
  }
  const date = new Date(year, month - 1, day);
  return Number.isNaN(date.getTime()) ? null : date;
}

function dayRange(value: string): { startsFrom: string; startsTo: string } {
  const start = localDate(value) ?? new Date();
  start.setHours(0, 0, 0, 0);
  const end = new Date(start);
  end.setDate(end.getDate() + 1);
  return { startsFrom: start.toISOString(), startsTo: end.toISOString() };
}

function localDateTime(date: string, time: string): Date | null {
  if (!isDateInput(date) || !/^\d{2}:\d{2}$/.test(time)) {
    return null;
  }

  const [year, month, day] = date.split('-').map(Number);
  const [hours, minutes] = time.split(':').map(Number);
  const value = new Date(year, month - 1, day, hours, minutes, 0);
  return Number.isNaN(value.getTime()) ? null : value;
}

function normalize(value: string): string {
  return value.trim().replace(/\s+/g, ' ');
}

function escapeHtml(value: string): string {
  return value.replace(/[&<>"']/g, (character) => ({
    '&': '&amp;',
    '<': '&lt;',
    '>': '&gt;',
    '"': '&quot;',
    "'": '&#39;',
  })[character]!);
}

function validationMessage(value: unknown): string | null {
  if (!isRecord(value) || !isRecord(value['errors'])) {
    return null;
  }

  for (const messages of Object.values(value['errors'])) {
    if (!Array.isArray(messages)) {
      continue;
    }
    const first = messages.find((message): message is string => typeof message === 'string' && message.trim().length > 0);
    if (first) {
      return first;
    }
  }
  return null;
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
