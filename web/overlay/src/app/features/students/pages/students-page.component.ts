import { AccessFacade } from '../../../core/access/access.facade';
import { AccessDirective } from '../../../core/access/access.directive';
import { HttpErrorResponse } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, Injector, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Actions, ofType } from '@ngrx/effects';
import { Store } from '@ngrx/store';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AuthFacade } from '../../../core/auth/auth.facade';
import { AcademicApi } from '../../academic/data/academic.api';
import { AcademicBatch, AcademicClassSummary } from '../../academic/data/academic.models';
import { StudentPhotoUrls } from '../data/student-photo-urls.service';
import { Student } from '../data/student.models';
import { StudentsApi } from '../data/students.api';
import { StudentsActions } from '../store/students.actions';
import {
  selectCurrentPage,
  selectError,
  selectLoading,
  selectPageSize,
  selectPhotoUrls,
  selectSaving,
  selectStudents,
  selectSuccess,
  selectTotalCount,
  selectTotalPages,
  selectUploadingPhotoId,
} from '../store/students.reducer';

@Component({
  selector: 'app-students-page',
  standalone: true,
  imports: [AccessDirective, ReactiveFormsModule, NgTemplateOutlet],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    :host { display: block; }
    .field textarea { background: #fff; border: 1px solid #dce4f0; border-radius: .62rem; box-sizing: border-box; color: #30435f; font: inherit; font-size: .84rem; padding: .7rem .75rem; resize: vertical; width: 100%; }
    .field textarea::placeholder { color: #a7b1bf; } .field textarea.invalid { border-color: #df7180; } textarea:focus-visible { outline: 3px solid rgba(97, 89, 233, .28); outline-offset: 2px; }
    .search-result { background: #fff; border: 2px solid #c8c3fa; border-radius: 1rem; margin-bottom: 1rem; padding: 1rem 1.2rem; }
    .search-result header { align-items: start; display: flex; gap: 1rem; justify-content: space-between; }
    .search-result h2 { color: #263954; font-size: 1.05rem; margin: .3rem 0; }
    .search-result dl { display: grid; gap: 1rem; grid-template-columns: repeat(auto-fit, minmax(10rem, 1fr)); margin-bottom: .2rem; }
    .search-result dt { color: #7b88a0; font-size: .7rem; } .search-result dd { color: #30435f; font-size: .85rem; margin: .3rem 0 0; }
    .page-head { align-items: end; display: flex; gap: 1.5rem; justify-content: space-between; margin: .3rem 0 1.6rem; }
    .eyebrow { color: #7169eb; font-size: .72rem; font-weight: 800; letter-spacing: .09em; margin: 0 0 .48rem; text-transform: uppercase; }
    h1 { color: #162945; font-size: clamp(1.55rem, 3vw, 2.1rem); letter-spacing: -.045em; line-height: 1.08; margin: 0; }
    .description { color: #708099; font-size: .92rem; line-height: 1.55; margin: .55rem 0 0; max-width: 43rem; }
    .primary { align-items: center; background: #6159e9; border: 0; border-radius: .72rem; box-shadow: 0 10px 22px rgba(91, 80, 224, .22); color: #fff; cursor: pointer; display: inline-flex; font: inherit; font-size: .82rem; font-weight: 750; gap: .42rem; justify-content: center; padding: .78rem 1rem; white-space: nowrap; }
    .primary:focus-visible, button:focus-visible, input:focus-visible, select:focus-visible { outline: 3px solid rgba(97, 89, 233, .28); outline-offset: 2px; } button:disabled { cursor: default; opacity: .6; }
    .metrics { display: grid; gap: 1rem; grid-template-columns: repeat(3, minmax(0, 1fr)); margin-bottom: 1rem; }
    .metric { background: #fff; border: 1px solid #e8edf6; border-radius: .95rem; padding: 1rem 1.1rem; } .metric.indigo { border-top: 3px solid #6259e9; } .metric.cyan { border-top: 3px solid #27b9d9; } .metric.violet { border-top: 3px solid #9d73eb; }
    .metric span { color: #72819a; font-size: .75rem; font-weight: 700; } .metric strong { color: #263954; display: block; font-size: 1.35rem; letter-spacing: -.035em; margin: .48rem 0 .18rem; } .metric small { color: #8a97ab; font-size: .7rem; }
    .notice { align-items: flex-start; border: 1px solid; border-radius: .78rem; display: flex; font-size: .8rem; gap: .7rem; justify-content: space-between; margin: 0 0 1rem; padding: .78rem .92rem; } .notice span { line-height: 1.45; } .notice.error { background: #fff4f4; border-color: #ffd7dc; color: #ad4450; } .notice.success { background: #edfaf5; border-color: #ccefdc; color: #187654; } .notice button { background: transparent; border: 0; color: inherit; cursor: pointer; font: inherit; font-size: 1rem; line-height: 1; padding: 0; }
    .workspace { background: #fff; border: 1px solid #e8edf6; border-radius: 1rem; overflow: hidden; } .workspace-top { align-items: center; display: flex; gap: 1rem; justify-content: space-between; padding: 1.05rem 1.2rem; } .workspace-top h2 { color: #2b3e59; font-size: 1rem; letter-spacing: -.02em; margin: 0; } .workspace-top p { color: #8795a9; font-size: .72rem; margin: .25rem 0 0; } .directory-tools { align-items: center; display: flex; gap: .65rem; } .status-tabs { display: flex; } .status-tab.active { background: #6159e9; color: #fff; }
    .search { align-items: center; background: #f5f7fb; border: 1px solid #e9edf5; border-radius: .65rem; color: #8795aa; display: flex; gap: .45rem; padding: .5rem .65rem; width: min(100%, 17rem); } .search svg { fill: none; height: .95rem; stroke: currentColor; stroke-width: 2; width: .95rem; } .search input { background: transparent; border: 0; color: #344762; font: inherit; font-size: .76rem; min-width: 0; outline: 0; width: 100%; }
    .table-wrap { overflow-x: auto; } table { border-collapse: collapse; min-width: 44rem; width: 100%; } th { background: #fafbfe; border-bottom: 1px solid #e9edf5; color: #77869d; font-size: .68rem; font-weight: 800; letter-spacing: .05em; padding: .72rem 1.1rem; text-align: left; text-transform: uppercase; } td { border-bottom: 1px solid #eef1f6; color: #445570; font-size: .78rem; padding: .92rem 1.1rem; white-space: nowrap; } tr:last-child td { border-bottom: 0; } .student-name { color: #2f415d; font-weight: 750; } .student-identity { align-items: center; display: flex; gap: .6rem; } .avatar { align-items: center; background: linear-gradient(135deg, #eeeefe, #dceff7); border-radius: 50%; color: #5d58c9; display: inline-flex; font-weight: 800; height: 2rem; justify-content: center; overflow: hidden; width: 2rem; } .avatar img { height: 100%; object-fit: cover; width: 100%; } .student-number { color: #635be8; font-family: ui-monospace, SFMono-Regular, Menlo, monospace; font-size: .72rem; font-weight: 700; } .muted { color: #8290a5; } .device { background: #f1efff; border-radius: 100px; color: #655cdb; display: inline-flex; font-size: .67rem; font-weight: 750; padding: .25rem .5rem; }
    .photo-avatar { cursor: zoom-in; } .photo-avatar:focus-visible { outline: 3px solid rgba(97, 89, 233, .42); outline-offset: 3px; } .passport-photo-popover { background: #fff; border: 1px solid #dfe5f0; border-radius: .85rem; box-shadow: 0 18px 40px rgba(28, 43, 70, .25); box-sizing: border-box; padding: .45rem; pointer-events: none; position: fixed; width: 8rem; z-index: 40; } .passport-photo-popover img { aspect-ratio: 7 / 9; border-radius: .5rem; display: block; object-fit: cover; width: 100%; } .passport-photo-popover strong { color: #2d405c; display: block; font-size: .68rem; margin: .48rem .15rem 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; } .passport-photo-popover span { color: #7d8ba0; display: block; font-size: .62rem; margin: .18rem .15rem .05rem; }
    .row-actions { align-items: center; display: flex; gap: .4rem; } .danger-action { color: #b64d5c; } .danger-primary { background: #c84e5f; box-shadow: 0 10px 22px rgba(184, 69, 84, .18); }
    .footer { align-items: center; border-top: 1px solid #eef1f6; color: #8391a5; display: flex; font-size: .72rem; justify-content: space-between; padding: .8rem 1.2rem; } .empty { color: #8492a7; font-size: .82rem; padding: 2.4rem 1.2rem; text-align: center; } .empty strong { color: #40536e; display: block; font-size: .92rem; margin-bottom: .3rem; }
    .dialog-backdrop { align-items: stretch; background: rgba(18, 32, 55, .45); display: flex; justify-content: flex-end; inset: 0; padding: 0; position: fixed; z-index: 30; } .dialog { background: #fff; box-shadow: -16px 0 44px rgba(20, 36, 62, .2); display: flex; flex-direction: column; max-width: 31rem; overflow-y: auto; padding: 1.3rem; width: min(100%, 31rem); } .dialog-head { align-items: flex-start; display: flex; gap: 1rem; justify-content: space-between; margin-bottom: 1.35rem; } .dialog-head h2 { color: #20334f; font-size: 1.2rem; letter-spacing: -.03em; margin: .15rem 0 0; } .dialog-head p { color: #78879e; font-size: .77rem; line-height: 1.45; margin: .4rem 0 0; } .close { align-items: center; background: #f4f6fa; border: 0; border-radius: .55rem; color: #63738c; cursor: pointer; display: inline-flex; font-size: 1.18rem; height: 2rem; justify-content: center; width: 2rem; }
    form { display: grid; gap: 1rem; } .field { display: grid; gap: .42rem; } .field label, .photo-label { color: #40536e; font-size: .76rem; font-weight: 750; } .optional { color: #91a0b2; font-size: .68rem; font-weight: 600; } .field input, .field select { background: #fff; border: 1px solid #dce4f0; border-radius: .62rem; box-sizing: border-box; color: #30435f; font: inherit; font-size: .84rem; padding: .7rem .75rem; width: 100%; } .field select { appearance: none; background-image: linear-gradient(45deg, transparent 50%, #71819a 50%), linear-gradient(135deg, #71819a 50%, transparent 50%); background-position: calc(100% - 15px) calc(50% - 2px), calc(100% - 10px) calc(50% - 2px); background-repeat: no-repeat; background-size: 5px 5px, 5px 5px; } .field input::placeholder { color: #a7b1bf; } .field input.invalid, .field select.invalid { border-color: #df7180; } .help, .field-error { font-size: .7rem; line-height: 1.35; margin: 0; } .help { color: #8997aa; } .field-error { color: #c54c5a; }
    .photo-field { display: grid; gap: .5rem; } .visually-hidden { clip: rect(0 0 0 0); clip-path: inset(50%); height: 1px; overflow: hidden; position: absolute; white-space: nowrap; width: 1px; } .photo-dropzone { align-items: center; background: #fafbff; border: 1px dashed #bfc8ed; border-radius: .8rem; cursor: pointer; display: flex; gap: .8rem; padding: .85rem; } .photo-dropzone:hover, .photo-dropzone.dragging { background: #f2f1ff; border-color: #7169eb; color: #5750c7; } .photo-dropzone svg { fill: none; flex: 0 0 auto; height: 1.5rem; stroke: currentColor; stroke-width: 1.8; width: 1.5rem; } .photo-dropzone strong { color: #465a78; display: block; font-size: .77rem; } .photo-dropzone span { display: block; font-size: .68rem; line-height: 1.35; } .photo-preview { align-items: center; background: #f8faff; border: 1px solid #e2e8f5; border-radius: .8rem; display: flex; gap: .8rem; padding: .7rem; } .preview-image { background: #e9edfa; border-radius: .58rem; height: 3.4rem; object-fit: cover; width: 3.4rem; } .preview-details { min-width: 0; } .preview-details strong { color: #40536e; display: block; font-size: .74rem; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; } .preview-details span { color: #8694a9; display: block; font-size: .68rem; margin-top: .18rem; } .preview-actions { display: flex; gap: .35rem; margin-left: auto; } .text-button { background: transparent; border: 0; color: #6159e9; cursor: pointer; font: inherit; font-weight: 800; padding: .3rem; } .text-button.danger { color: #bd5964; } .photo-error, .form-error { background: #fff4f4; border: 1px solid #ffd7dc; border-radius: .55rem; color: #ad4450; font-size: .7rem; line-height: 1.4; margin: 0; padding: .52rem .62rem; }
    .form-actions { align-items: center; border-top: 1px solid #edf0f5; display: flex; gap: .65rem; justify-content: flex-end; margin-top: .35rem; padding-top: 1rem; } .secondary { background: #f4f6fa; border: 1px solid #e4e9f1; border-radius: .65rem; color: #596b84; cursor: pointer; font: inherit; font-size: .78rem; font-weight: 750; padding: .7rem .85rem; } .saving-dot { animation: pulse 1s ease-in-out infinite alternate; background: currentColor; border-radius: 50%; display: inline-block; height: .42rem; margin-right: .35rem; width: .42rem; } @keyframes pulse { from { opacity: .35; } to { opacity: 1; } }
    @media (max-width: 700px) { .page-head { align-items: stretch; display: grid; grid-template-columns: 1fr; } .primary { width: 100%; } .metrics { grid-template-columns: 1fr; } .workspace-top, .directory-tools { align-items: stretch; flex-direction: column; } .search, .status-tabs { width: 100%; } .status-tab { flex: 1; } .dialog { max-width: none; width: 100%; } } @media (max-width: 420px) { .dialog { padding: 1rem; } .form-actions { align-items: stretch; flex-direction: column-reverse; } .form-actions button { width: 100%; } }
  `,
  template: `
    <section class="page-head">
      <div>
        <p class="eyebrow">{{ i18n.t('students.management') }}</p>
        <h1>{{ i18n.t('students.directory') }}</h1>
        <p class="description">{{ i18n.t('students.description') }}</p>
      </div>
      @if (isActiveDirectory()) { <button class="primary" type="button" (click)="openCreateForm()" [appAccess]="'students.create'"><span aria-hidden="true">+</span> {{ i18n.t('students.add') }}</button> }
    </section>

    <section class="metrics" [attr.aria-label]="i18n.t('students.summary')">
      <article class="metric indigo"><span>{{ i18n.t(isActiveDirectory() ? 'students.activeLearners' : 'students.inactiveLearners') }}</span><strong>{{ totalCount() }}</strong><small>{{ i18n.t(isActiveDirectory() ? 'students.recordsForAttendance' : 'students.archivedRecords') }}</small></article>
      <article class="metric cyan"><span>{{ i18n.t('students.classLevels') }}</span><strong>{{ classCount() }}</strong><small>{{ i18n.t('students.classLevelsDetail') }}</small></article>
      <article class="metric violet"><span>{{ i18n.t('students.guardianContacts') }}</span><strong>{{ contactCoverage() }}%</strong><small>{{ i18n.t('students.contactsDetail') }}</small></article>
    </section>

    @if (success(); as message) { <div class="notice success" role="status"><span>{{ feedbackMessage(message) }}</span><button type="button" (click)="clearFeedback()" [attr.aria-label]="i18n.t('students.dismissConfirmation')">×</button></div> }
    @if (error(); as message) { <div class="notice error" role="alert"><span>{{ feedbackMessage(message) }}</span><button type="button" (click)="clearFeedback()" [attr.aria-label]="i18n.t('students.dismissError')">×</button></div> }

    @if (linkedStudentLoading() || linkedStudentError() || linkedStudent()) {
      <section class="search-result" aria-labelledby="student-search-result-title">
        <header><div><p class="eyebrow">{{ i18n.t('students.searchResult') }}</p><h2 id="student-search-result-title">{{ linkedStudent()?.fullName || i18n.t('students.fullName') }}</h2></div><button class="close" type="button" (click)="closeSearchResult()" [attr.aria-label]="i18n.t('students.closeSearchResult')">×</button></header>
        @if (linkedStudentLoading()) { <p role="status">{{ i18n.t('students.loading') }}</p> }
        @else if (linkedStudentError()) { <p class="form-error" role="alert">{{ i18n.t(linkedStudentError()!) }}</p> }
        @else { @if (linkedStudent(); as record) {
          <dl><div><dt>{{ i18n.t('students.studentNumber') }}</dt><dd>{{ record.studentNo }}</dd></div><div><dt>{{ i18n.t('students.class') }}</dt><dd>{{ classLabel(record.classLevel) }}</dd></div><div><dt>{{ i18n.t('students.batch') }}</dt><dd>{{ record.batchName || i18n.t('common.notAvailable') }}</dd></div><div><dt>{{ i18n.t('students.guardianPhone') }}</dt><dd>{{ record.guardianPhone }}</dd></div><div><dt>{{ i18n.t('students.recordStatus') }}</dt><dd>{{ i18n.t(record.isActive ? 'students.active' : 'students.inactive') }}</dd></div></dl>
        } }
      </section>
    }

    <section class="workspace" aria-labelledby="directory-heading">
      <div class="workspace-top">
        <div><h2 id="directory-heading">{{ i18n.t(isActiveDirectory() ? 'students.activeRecords' : 'students.inactiveRecords') }}</h2><p>{{ i18n.t(loading() ? 'students.refreshing' : isActiveDirectory() ? 'students.activeIntro' : 'students.inactiveIntro') }}</p></div>
        <div class="directory-tools">
          <div class="status-tabs" [attr.aria-label]="i18n.t('students.recordStatus')">
            <button class="secondary status-tab" [class.active]="isActiveDirectory()" [attr.aria-pressed]="isActiveDirectory()" type="button" (click)="setDirectoryStatus('active')" [disabled]="isSubmitting()">{{ i18n.t('students.active') }}</button>
            <button class="secondary status-tab" [class.active]="!isActiveDirectory()" [attr.aria-pressed]="!isActiveDirectory()" type="button" (click)="setDirectoryStatus('inactive')" [disabled]="isSubmitting()">{{ i18n.t('students.inactive') }}</button>
          </div>
          <label class="search"><svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="11" cy="11" r="6" /><path d="m16 16 4 4" /></svg><input [value]="query()" (input)="setQuery($any($event.target).value)" type="search" [placeholder]="i18n.t('students.filterPlaceholder')" [attr.aria-label]="i18n.t('students.filterAria')" /></label>
        </div>
      </div>
      <div class="table-wrap">
        @if (loading() && !students().length) {
          <p class="empty">{{ i18n.t('students.loading') }}</p>
        } @else if (filteredStudents().length) {
          <table>
            <thead><tr><th>{{ i18n.t('students.student') }}</th><th>{{ i18n.t('students.studentNumber') }}</th><th>{{ i18n.t('students.class') }}</th><th>{{ i18n.t('students.batch') }}</th><th>{{ i18n.t('students.guardianPhone') }}</th><th>{{ i18n.t('students.deviceIdentity') }}</th><th>{{ i18n.t(isActiveDirectory() ? 'students.added' : 'students.inactivated') }}</th><th>{{ i18n.t('students.actions') }}</th></tr></thead>
            <tbody>
              @for (student of filteredStudents(); track student.id) {
                <tr>
                  <td class="student-name"><div class="student-identity">@if (photoUrl(student.id); as imageUrl) { <span class="avatar photo-avatar" tabindex="0" role="img" [attr.aria-label]="i18n.t('students.previewPhoto', { name: student.fullName })" [attr.title]="i18n.t('students.previewPhotoTitle')" (mouseenter)="showPhotoPreview(student, imageUrl, $event)" (mouseleave)="hidePhotoPreview()" (focus)="showPhotoPreview(student, imageUrl, $event)" (blur)="hidePhotoPreview()" (keydown.escape)="hidePhotoPreview()"><img [src]="imageUrl" alt="" /></span> } @else { <span class="avatar" aria-hidden="true">{{ initials(student.fullName) }}</span> }<span>{{ student.fullName }}</span></div></td>
                  <td class="student-number">{{ student.studentNo }}</td>
                  <td>{{ classLabel(student.classLevel) }}</td>
                  <td>@if (student.batchName) { {{ student.batchName }} } @else { <span class="muted">{{ i18n.t('students.notAssigned') }}</span> }</td>
                  <td>{{ student.guardianPhone }}</td>
                  <td>@if (student.deviceUserId) { <span class="device">{{ student.deviceUserId }}</span> } @else { <span class="muted">{{ i18n.t('students.notAssigned') }}</span> }</td>
                  <td class="muted">@if (isActiveDirectory()) { {{ displayDate(student.createdAt) }} } @else if (student.deactivatedAt) { {{ displayDate(student.deactivatedAt) }} } @else { {{ i18n.t('students.notRecorded') }} }</td>
                  <td>@if (isActiveDirectory()) { <div class="row-actions"><button class="secondary" type="button" (click)="openEditForm(student)" [disabled]="isSubmitting()" [attr.aria-label]="i18n.t('students.editAria', { name: student.fullName })" [appAccess]="'students.edit'">{{ i18n.t('students.edit') }}</button><button class="secondary danger-action" type="button" (click)="openDeactivateDialog(student)" [disabled]="isSubmitting()" [attr.aria-label]="i18n.t('students.deactivateAria', { name: student.fullName })" [appAccess]="'students.status'">{{ i18n.t('students.deactivate') }}</button></div> } @else { <button class="secondary activate-action" type="button" (click)="openActivateDialog(student)" [disabled]="isSubmitting()" [attr.aria-label]="i18n.t('students.reactivateAria', { name: student.fullName })" [appAccess]="'students.status'">{{ i18n.t('students.reactivate') }}</button> }</td>
                </tr>
              }
            </tbody>
          </table>
        } @else {
          <div class="empty"><strong>{{ i18n.t(query().trim() ? 'students.emptySearchTitle' : isActiveDirectory() ? 'students.emptyActiveTitle' : 'students.emptyInactiveTitle') }}</strong>{{ i18n.t(query().trim() ? 'students.emptySearchDetail' : isActiveDirectory() ? 'students.emptyActiveDetail' : 'students.emptyInactiveDetail') }}</div>
        }
      </div>
      <footer class="footer"><span>{{ paginationSummary() }}</span><div class="row-actions" [attr.aria-label]="i18n.t('students.pagination')"><label class="muted">{{ i18n.t('students.rows') }} <select class="secondary" [value]="pageSize()" (change)="setPageSize($any($event.target).value)" [disabled]="loading() || isSubmitting()" [attr.aria-label]="i18n.t('students.rowsPerPage')">@for (size of pageSizes; track size) { <option [value]="size">{{ size }}</option> }</select></label><button class="secondary" type="button" (click)="goToPage(currentPage() - 1)" [disabled]="!canGoPrevious()">{{ i18n.t('students.previous') }}</button><span class="muted">{{ i18n.t('students.pageOf', { page: currentPage(), total: displayTotalPages() }) }}</span><button class="secondary" type="button" (click)="goToPage(currentPage() + 1)" [disabled]="!canGoNext()">{{ i18n.t('students.next') }}</button></div></footer>
    </section>

    @if (hoveredPhoto(); as photo) {
      <aside class="passport-photo-popover" [style.left.px]="photo.left" [style.top.px]="photo.top" aria-hidden="true">
        <img [src]="photo.imageUrl" alt="" />
        <strong>{{ photo.fullName }}</strong>
        <span>{{ i18n.t('students.photoPreviewCaption', { className: classLabel(photo.classLevel) }) }}</span>
      </aside>
    }

    @if (formOpen()) {
      <div class="dialog-backdrop" (click)="closeFromBackdrop($event)">
        <section class="dialog" role="dialog" aria-modal="true" aria-labelledby="add-student-title">
          <header class="dialog-head">
            <div><p class="eyebrow">{{ i18n.t('students.newLearner') }}</p><h2 id="add-student-title">{{ i18n.t('students.add') }}</h2><p>{{ i18n.t('students.addDescription') }}</p></div>
            <button class="close" type="button" (click)="closeCreateForm()" [disabled]="isSubmitting()" [attr.aria-label]="i18n.t('students.closeAdd')">×</button>
          </header>
          <form [formGroup]="studentForm" (ngSubmit)="createStudent()" novalidate [appAccess]="'students.create'">
            <div class="photo-field" [appAccess]="'students.edit'">
              <span class="photo-label">{{ i18n.t('students.studentPhoto') }} <span class="optional">{{ i18n.t('students.optional') }}</span></span>
              <input #photoInput class="visually-hidden" type="file" accept="image/jpeg,image/png,image/webp" (change)="onPhotoInput($event)" [appAccess]="'students.edit'" />
              @if (photoPreviewUrl(); as previewUrl) {
                <div class="photo-preview">
                  <img class="preview-image" [src]="previewUrl" [alt]="i18n.t('students.selectedPhoto')" />
                  <div class="preview-details">@if (selectedPhoto(); as photo) { <strong>{{ photo.name }}</strong><span>{{ i18n.t('students.photoReadyUpload', { size: formatPhotoSize(photo.size) }) }}</span> }</div>
                  <div class="preview-actions"><button class="text-button" type="button" (click)="photoInput.click()" [disabled]="isSubmitting()">{{ i18n.t('students.replace') }}</button><button class="text-button danger" type="button" (click)="removeSelectedPhoto()" [disabled]="isSubmitting()">{{ i18n.t('students.remove') }}</button></div>
                </div>
              } @else {
                <button class="photo-dropzone" [class.dragging]="photoDropActive()" type="button" (click)="photoInput.click()" (dragover)="onPhotoDragOver($event)" (dragleave)="onPhotoDragLeave($event)" (drop)="onPhotoDrop($event)" [disabled]="isSubmitting()">
                  <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 16V4m0 0-4 4m4-4 4 4" /><path d="M5 14v4a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2v-4" /></svg>
                  <span><strong>{{ i18n.t('students.dropPhoto') }}</strong>{{ i18n.t('students.photoFormat') }}</span>
                </button>
              }
              @if (photoError(); as message) { <p class="photo-error" role="alert">{{ message }}</p> }
            </div>
            @if (error(); as message) { <p class="form-error" role="alert">{{ feedbackMessage(message) }}</p> }
            <div class="field">
              <label for="studentNo">{{ i18n.t('students.studentNumberLabel') }}</label>
              <input id="studentNo" formControlName="studentNo" autocomplete="off" [placeholder]="i18n.t('students.studentNumberPlaceholder')" [class.invalid]="isInvalid('studentNo')" />
              @if (isInvalid('studentNo')) { <p class="field-error">{{ i18n.t('students.studentNumberError') }}</p> }
            </div>
            <div class="field">
              <label for="fullName">{{ i18n.t('students.fullName') }}</label>
              <input id="fullName" formControlName="fullName" autocomplete="name" [placeholder]="i18n.t('students.fullNamePlaceholder')" [class.invalid]="isInvalid('fullName')" />
              @if (isInvalid('fullName')) { <p class="field-error">{{ i18n.t('students.fullNameError') }}</p> }
            </div>
            <div class="field">
              <label for="fullNameBangla">{{ i18n.t('students.fullNameBangla') }} <span class="optional">{{ i18n.t('students.optional') }}</span></label>
              <input id="fullNameBangla" formControlName="fullNameBangla" lang="bn" maxlength="256" autocomplete="off" [placeholder]="i18n.t('students.fullNameBanglaPlaceholder')" [class.invalid]="isInvalid('fullNameBangla')" />
              @if (isInvalid('fullNameBangla')) { <p class="field-error">{{ i18n.t('students.fullNameBanglaError') }}</p> }
            </div>
            <div class="field">
              <div class="setup-label row-actions"><label for="classLevel">{{ i18n.t('students.classLevel') }}</label>@if (canManageAcademic()) { <button class="text-button" type="button" (click)="openAcademicSetup('create', 'class')" [disabled]="isSubmitting() || classesLoading()">{{ i18n.t('students.addClassLevel') }}</button> }</div>
              <select id="classLevel" formControlName="classLevel" [attr.disabled]="classesLoading() || isSubmitting() ? '' : null" [class.invalid]="isInvalid('classLevel')">
                <option [ngValue]="0" disabled>{{ i18n.t(classesLoading() ? 'students.loadingClasses' : 'students.chooseClass') }}</option>
                @for (level of classLevels(); track level) { <option [ngValue]="level">{{ classLabel(level) }}</option> }
              </select>
              <ng-container [ngTemplateOutlet]="classLoadFeedback" />
              @if (isInvalid('classLevel')) { <p class="field-error">{{ i18n.t('students.classLevelError') }}</p> }
            </div>
            <div class="field">
              <div class="setup-label row-actions"><label for="batchId">{{ i18n.t('students.batch') }}</label>@if (canManageAcademic()) { <button class="text-button" type="button" (click)="openAcademicSetup('create', 'batch')" [disabled]="isSubmitting() || !studentForm.controls.classLevel.value || createBatchesLoading()">{{ i18n.t('students.addBatch') }}</button> }</div>
              <select id="batchId" formControlName="batchId" [attr.disabled]="createBatchesLoading() || !studentForm.controls.classLevel.value || isSubmitting() ? '' : null" [class.invalid]="isInvalid('batchId')">
                <option value="" disabled>{{ createBatchesLoading() ? i18n.t('students.loadingBatches') : i18n.t('students.chooseBatch') }}</option>
                @for (batch of createBatches(); track batch.id) { <option [value]="batch.id">{{ batch.name }}</option> }
              </select>
              @if (createBatchesFailed()) { <p class="field-error">{{ i18n.t('students.batchLoadError') }}</p> } @else if (!createBatchesLoading() && studentForm.controls.classLevel.value && !createBatches().length) { <p class="field-error">{{ i18n.t('students.noBatches') }}</p> } @else if (isInvalid('batchId')) { <p class="field-error">{{ i18n.t('students.batchError') }}</p> }
              @if (createBatchesFailed()) { <button class="text-button" type="button" (click)="retryBatches('create')" [disabled]="isSubmitting()">{{ i18n.t('students.retrySetup') }}</button> }
            </div>
            <ng-container [ngTemplateOutlet]="academicSetupEditor" [ngTemplateOutletContext]="{ target: 'create' }" />
            <div class="field">
              <label for="educationSession">{{ i18n.t('students.educationSession') }} <span class="optional">{{ i18n.t('students.optional') }}</span></label>
              <input id="educationSession" formControlName="educationSession" maxlength="64" autocomplete="off" [placeholder]="i18n.t('students.educationSessionPlaceholder')" [class.invalid]="isInvalid('educationSession')" />
              @if (isInvalid('educationSession')) { <p class="field-error">{{ i18n.t('students.educationSessionError') }}</p> }
            </div>
            <div class="field">
              <label for="guardianPhone">{{ i18n.t('students.guardianPhoneLabel') }}</label>
              <input id="guardianPhone" formControlName="guardianPhone" autocomplete="tel" inputmode="tel" [placeholder]="i18n.t('students.guardianPhonePlaceholder')" [class.invalid]="isInvalid('guardianPhone')" />
              @if (isInvalid('guardianPhone')) { <p class="field-error">{{ i18n.t('students.guardianPhoneError') }}</p> }
            </div>
            <div class="field">
              <label for="deviceUserId">{{ i18n.t('students.deviceIdentityLabel') }} <span class="optional">{{ i18n.t('students.optional') }}</span></label>
              <input id="deviceUserId" formControlName="deviceUserId" autocomplete="off" [placeholder]="i18n.t('students.deviceIdentityPlaceholder')" [class.invalid]="isInvalid('deviceUserId')" />
              <p class="help">{{ i18n.t('students.deviceIdentityHelp') }}</p>
              @if (isInvalid('deviceUserId')) { <p class="field-error">{{ i18n.t('students.deviceIdentityError') }}</p> }
            </div>
            <div class="field">
              <label for="presentAddress">{{ i18n.t('students.presentAddress') }} <span class="optional">{{ i18n.t('students.optional') }}</span></label>
              <textarea id="presentAddress" formControlName="presentAddress" rows="3" maxlength="1000" autocomplete="off" [placeholder]="i18n.t('students.presentAddressPlaceholder')" [class.invalid]="isInvalid('presentAddress')"></textarea>
              @if (isInvalid('presentAddress')) { <p class="field-error">{{ i18n.t('students.presentAddressError') }}</p> }
            </div>
            <div class="field">
              <label for="permanentAddress">{{ i18n.t('students.permanentAddress') }} <span class="optional">{{ i18n.t('students.optional') }}</span></label>
              <textarea id="permanentAddress" formControlName="permanentAddress" rows="3" maxlength="1000" autocomplete="off" [placeholder]="i18n.t('students.permanentAddressPlaceholder')" [class.invalid]="isInvalid('permanentAddress')"></textarea>
              @if (isInvalid('permanentAddress')) { <p class="field-error">{{ i18n.t('students.permanentAddressError') }}</p> }
            </div>
            <div class="form-actions">
              <button class="secondary" type="button" (click)="closeCreateForm()" [disabled]="isSubmitting()">{{ i18n.t('students.cancel') }}</button>
              <button class="primary" type="submit" [disabled]="isSubmitting() || classesLoading() || createBatchesLoading()">@if (saving()) { <span class="saving-dot"></span>{{ i18n.t('students.savingStudent') }} } @else if (uploadingPhotoId()) { <span class="saving-dot"></span>{{ i18n.t('students.uploadingPhoto') }} } @else if (createdStudentId() && selectedPhoto()) { {{ i18n.t('students.retryPhoto') }} } @else if (createdStudentId()) { {{ i18n.t('students.done') }} } @else { {{ i18n.t('students.add') }} }</button>
            </div>
          </form>
        </section>
      </div>
    }

    @if (editingStudent(); as student) {
      <div class="dialog-backdrop" (click)="closeEditFromBackdrop($event)">
        <section class="dialog" role="dialog" aria-modal="true" aria-labelledby="edit-student-title">
          <header class="dialog-head">
            <div><p class="eyebrow">{{ i18n.t('students.editRecord') }}</p><h2 id="edit-student-title">{{ i18n.t('students.editStudent') }}</h2><p>{{ i18n.t('students.editDescription', { name: student.fullName }) }}</p></div>
            <button class="close" type="button" (click)="closeEditForm()" [disabled]="isSubmitting()" [attr.aria-label]="i18n.t('students.closeEdit')">&times;</button>
          </header>
          <form [formGroup]="editStudentForm" (ngSubmit)="updateStudent()" novalidate [appAccess]="'students.edit'">
            <div class="photo-field" [appAccess]="'students.edit'">
              <span class="photo-label">{{ i18n.t('students.passportPhoto') }} <span class="optional">{{ i18n.t('students.optional') }}</span></span>
              <input #editPhotoInput class="visually-hidden" type="file" accept="image/jpeg,image/png,image/webp" (change)="onEditPhotoInput($event)" [appAccess]="'students.edit'" />
              @if (editPhotoPreviewUrl(); as previewUrl) {
                <div class="photo-preview">
                  <img class="preview-image" [src]="previewUrl" [alt]="i18n.t('students.selectedReplacementPhoto')" />
                  <div class="preview-details">@if (editSelectedPhoto(); as photo) { <strong>{{ photo.name }}</strong><span>{{ i18n.t('students.photoReadyReplace', { size: formatPhotoSize(photo.size) }) }}</span> }</div>
                  <div class="preview-actions"><button class="text-button" type="button" (click)="editPhotoInput.click()" [disabled]="isSubmitting()">{{ i18n.t('students.replace') }}</button><button class="text-button danger" type="button" (click)="removeEditSelectedPhoto()" [disabled]="isSubmitting()">{{ i18n.t('students.keepCurrent') }}</button></div>
                </div>
              } @else {
                @if (photoUrl(student.id); as currentPhotoUrl) {
                  <div class="photo-preview">
                    <img class="preview-image" [src]="currentPhotoUrl" [alt]="i18n.t('students.currentPhotoAria', { name: student.fullName })" />
                    <div class="preview-details"><strong>{{ i18n.t('students.currentPhoto') }}</strong><span>{{ i18n.t('students.chooseNewPhoto') }}</span></div>
                    <div class="preview-actions"><button class="text-button" type="button" (click)="editPhotoInput.click()" [disabled]="isSubmitting()">{{ i18n.t('students.change') }}</button></div>
                  </div>
                }
                <button class="photo-dropzone" [class.dragging]="editPhotoDropActive()" type="button" (click)="editPhotoInput.click()" (dragover)="onEditPhotoDragOver($event)" (dragleave)="onEditPhotoDragLeave($event)" (drop)="onEditPhotoDrop($event)" [disabled]="isSubmitting()">
                  <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 16V4m0 0-4 4m4-4 4 4" /><path d="M5 14v4a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2v-4" /></svg>
                  <span><strong>{{ i18n.t(student.hasPhoto ? 'students.dropReplacementPhoto' : 'students.dropPhoto') }}</strong>{{ i18n.t('students.photoFormat') }}</span>
                </button>
              }
              @if (editPhotoError(); as message) { <p class="photo-error" role="alert">{{ message }}</p> }
            </div>
            @if (error(); as message) { <p class="form-error" role="alert">{{ feedbackMessage(message) }}</p> }
            <div class="field">
              <label for="edit-studentNo">{{ i18n.t('students.studentNumberLabel') }}</label>
              <input id="edit-studentNo" formControlName="studentNo" autocomplete="off" [class.invalid]="isEditInvalid('studentNo')" />
              @if (isEditInvalid('studentNo')) { <p class="field-error">{{ i18n.t('students.studentNumberError') }}</p> }
            </div>
            <div class="field">
              <label for="edit-fullName">{{ i18n.t('students.fullName') }}</label>
              <input id="edit-fullName" formControlName="fullName" autocomplete="name" [class.invalid]="isEditInvalid('fullName')" />
              @if (isEditInvalid('fullName')) { <p class="field-error">{{ i18n.t('students.fullNameError') }}</p> }
            </div>
            <div class="field">
              <label for="edit-fullNameBangla">{{ i18n.t('students.fullNameBangla') }} <span class="optional">{{ i18n.t('students.optional') }}</span></label>
              <input id="edit-fullNameBangla" formControlName="fullNameBangla" lang="bn" maxlength="256" autocomplete="off" [placeholder]="i18n.t('students.fullNameBanglaPlaceholder')" [class.invalid]="isEditInvalid('fullNameBangla')" />
              @if (isEditInvalid('fullNameBangla')) { <p class="field-error">{{ i18n.t('students.fullNameBanglaError') }}</p> }
            </div>
            <div class="field">
              <div class="setup-label row-actions"><label for="edit-classLevel">{{ i18n.t('students.classLevel') }}</label>@if (canManageAcademic()) { <button class="text-button" type="button" (click)="openAcademicSetup('edit', 'class')" [disabled]="isSubmitting() || classesLoading()">{{ i18n.t('students.addClassLevel') }}</button> }</div>
              <select id="edit-classLevel" formControlName="classLevel" [attr.disabled]="classesLoading() || isSubmitting() ? '' : null" [class.invalid]="isEditInvalid('classLevel')">
                <option [ngValue]="0" disabled>{{ i18n.t(classesLoading() ? 'students.loadingClasses' : 'students.chooseClass') }}</option>
                @for (level of editClassLevels(); track level) { <option [ngValue]="level">{{ classLabel(level) }}</option> }
              </select>
              <ng-container [ngTemplateOutlet]="classLoadFeedback" />
              @if (isEditInvalid('classLevel')) { <p class="field-error">{{ i18n.t('students.classLevelError') }}</p> }
            </div>
            <div class="field">
              <div class="setup-label row-actions"><label for="edit-batchId">{{ i18n.t('students.batch') }}</label>@if (canManageAcademic()) { <button class="text-button" type="button" (click)="openAcademicSetup('edit', 'batch')" [disabled]="isSubmitting() || !editStudentForm.controls.classLevel.value || editBatchesLoading()">{{ i18n.t('students.addBatch') }}</button> }</div>
              <select id="edit-batchId" formControlName="batchId" [attr.disabled]="editBatchesLoading() || !editStudentForm.controls.classLevel.value || isSubmitting() ? '' : null" [class.invalid]="isEditInvalid('batchId')">
                <option value="" disabled>{{ editBatchesLoading() ? i18n.t('students.loadingBatches') : i18n.t('students.chooseBatch') }}</option>
                @for (batch of editBatches(); track batch.id) { <option [value]="batch.id">{{ batch.name }}</option> }
              </select>
              @if (editBatchesFailed()) { <p class="field-error">{{ i18n.t('students.batchLoadError') }}</p> } @else if (!editBatchesLoading() && editStudentForm.controls.classLevel.value && !editBatches().length) { <p class="field-error">{{ i18n.t('students.noBatches') }}</p> } @else if (isEditInvalid('batchId')) { <p class="field-error">{{ i18n.t('students.batchError') }}</p> }
              @if (editBatchesFailed()) { <button class="text-button" type="button" (click)="retryBatches('edit')" [disabled]="isSubmitting()">{{ i18n.t('students.retrySetup') }}</button> }
            </div>
            <ng-container [ngTemplateOutlet]="academicSetupEditor" [ngTemplateOutletContext]="{ target: 'edit' }" />
            <div class="field">
              <label for="edit-educationSession">{{ i18n.t('students.educationSession') }} <span class="optional">{{ i18n.t('students.optional') }}</span></label>
              <input id="edit-educationSession" formControlName="educationSession" maxlength="64" autocomplete="off" [placeholder]="i18n.t('students.educationSessionPlaceholder')" [class.invalid]="isEditInvalid('educationSession')" />
              @if (isEditInvalid('educationSession')) { <p class="field-error">{{ i18n.t('students.educationSessionError') }}</p> }
            </div>
            <div class="field">
              <label for="edit-guardianPhone">{{ i18n.t('students.guardianPhoneLabel') }}</label>
              <input id="edit-guardianPhone" formControlName="guardianPhone" autocomplete="tel" inputmode="tel" [class.invalid]="isEditInvalid('guardianPhone')" />
              @if (isEditInvalid('guardianPhone')) { <p class="field-error">{{ i18n.t('students.guardianPhoneError') }}</p> }
            </div>
            <div class="field">
              <label for="edit-deviceUserId">{{ i18n.t('students.deviceIdentityLabel') }} <span class="optional">{{ i18n.t('students.optional') }}</span></label>
              <input id="edit-deviceUserId" formControlName="deviceUserId" autocomplete="off" [class.invalid]="isEditInvalid('deviceUserId')" />
              <p class="help">{{ i18n.t('students.deviceIdentityHelp') }}</p>
              @if (isEditInvalid('deviceUserId')) { <p class="field-error">{{ i18n.t('students.deviceIdentityError') }}</p> }
            </div>
            <div class="field">
              <label for="edit-presentAddress">{{ i18n.t('students.presentAddress') }} <span class="optional">{{ i18n.t('students.optional') }}</span></label>
              <textarea id="edit-presentAddress" formControlName="presentAddress" rows="3" maxlength="1000" autocomplete="off" [placeholder]="i18n.t('students.presentAddressPlaceholder')" [class.invalid]="isEditInvalid('presentAddress')"></textarea>
              @if (isEditInvalid('presentAddress')) { <p class="field-error">{{ i18n.t('students.presentAddressError') }}</p> }
            </div>
            <div class="field">
              <label for="edit-permanentAddress">{{ i18n.t('students.permanentAddress') }} <span class="optional">{{ i18n.t('students.optional') }}</span></label>
              <textarea id="edit-permanentAddress" formControlName="permanentAddress" rows="3" maxlength="1000" autocomplete="off" [placeholder]="i18n.t('students.permanentAddressPlaceholder')" [class.invalid]="isEditInvalid('permanentAddress')"></textarea>
              @if (isEditInvalid('permanentAddress')) { <p class="field-error">{{ i18n.t('students.permanentAddressError') }}</p> }
            </div>
            <div class="form-actions">
              <button class="secondary" type="button" (click)="closeEditForm()" [disabled]="isSubmitting()">{{ i18n.t('students.cancel') }}</button>
              <button class="primary" type="submit" [disabled]="isSubmitting() || classesLoading() || editBatchesLoading()">@if (saving()) { <span class="saving-dot"></span>{{ i18n.t('students.savingChanges') }} } @else if (uploadingPhotoId()) { <span class="saving-dot"></span>{{ i18n.t('students.uploadingPhoto') }} } @else if (editPhotoUploadStudentId() && editSelectedPhoto()) { {{ i18n.t('students.retryPhoto') }} } @else { {{ i18n.t('students.savingChanges') }} }</button>
            </div>
          </form>
        </section>
      </div>
    }

    @if (deactivatingStudent(); as student) {
      <div class="dialog-backdrop" (click)="closeDeactivateFromBackdrop($event)">
        <section class="dialog" role="alertdialog" aria-modal="true" aria-labelledby="deactivate-student-title" aria-describedby="deactivate-student-description">
          <header class="dialog-head">
            <div><p class="eyebrow">{{ i18n.t('students.studentStatus') }}</p><h2 id="deactivate-student-title">{{ i18n.t('students.makeInactiveTitle') }}</h2><p id="deactivate-student-description">{{ i18n.t('students.makeInactiveDescription', { name: student.fullName }) }}</p></div>
            <button class="close" type="button" (click)="closeDeactivateDialog()" [disabled]="isSubmitting()" [attr.aria-label]="i18n.t('students.closeInactive')">&times;</button>
          </header>
          @if (error(); as message) { <p class="form-error" role="alert">{{ feedbackMessage(message) }}</p> }
          <p class="description">{{ i18n.t('students.notPermanentDeletion') }}</p>
          <p class="help"><strong>{{ i18n.t('students.whatChanges') }}</strong> {{ i18n.t('students.inactiveImpact') }}</p>
          <div class="form-actions">
            <button class="secondary" type="button" (click)="closeDeactivateDialog()" [disabled]="isSubmitting()">{{ i18n.t('students.cancel') }}</button>
            <button class="primary danger-primary" type="button" (click)="deactivateStudent()" [disabled]="isSubmitting()" [appAccess]="'students.status'">@if (saving()) { <span class="saving-dot"></span>{{ i18n.t('students.makingInactive') }} } @else { {{ i18n.t('students.deactivate') }} }</button>
          </div>
        </section>
      </div>
    }

    @if (activatingStudent(); as student) {
      <div class="dialog-backdrop" (click)="closeActivateFromBackdrop($event)">
        <section class="dialog" role="alertdialog" aria-modal="true" aria-labelledby="activate-student-title" aria-describedby="activate-student-description">
          <header class="dialog-head">
            <div><p class="eyebrow">{{ i18n.t('students.studentStatus') }}</p><h2 id="activate-student-title">{{ i18n.t('students.reactivateTitle') }}</h2><p id="activate-student-description">{{ i18n.t('students.reactivateDescription', { name: student.fullName }) }}</p></div>
            <button class="close" type="button" (click)="closeActivateDialog()" [disabled]="isSubmitting()" [attr.aria-label]="i18n.t('students.closeReactivate')">&times;</button>
          </header>
          @if (error(); as message) { <p class="form-error" role="alert">{{ feedbackMessage(message) }}</p> }
          <p class="description">{{ i18n.t('students.reactivateImpact') }}</p>
          <p class="help"><strong>{{ i18n.t('students.whatChanges') }}</strong> {{ i18n.t('students.reactivateWhatChanges') }}</p>
          <div class="form-actions">
            <button class="secondary" type="button" (click)="closeActivateDialog()" [disabled]="isSubmitting()">{{ i18n.t('students.cancel') }}</button>
            <button class="primary" type="button" (click)="activateStudent()" [disabled]="isSubmitting()" [appAccess]="'students.status'">@if (saving()) { <span class="saving-dot"></span>{{ i18n.t('students.reactivating') }} } @else { {{ i18n.t('students.reactivate') }} }</button>
          </div>
        </section>
      </div>
    }
    <ng-template #classLoadFeedback>
      @if (classesFailed()) { <p class="field-error" role="alert">{{ i18n.t('students.classLoadError') }}</p><button class="text-button" type="button" (click)="loadClassLevels()" [disabled]="isSubmitting()">{{ i18n.t('students.retrySetup') }}</button> }
      @else if (!classesLoading() && !classLevels().length) { <p class="help">{{ i18n.t(canManageAcademic() ? 'students.noClassLevels' : 'students.askAdminForClass') }}</p> }
    </ng-template>
    <ng-template #academicSetupEditor let-target="target">
      @if (academicEditor(); as editor) {
        @if (editor.target === target) {
          <section class="inline-setup field" [formGroup]="academicSetupForm" (keydown.enter)="$event.preventDefault(); saveAcademicSetup()" [attr.aria-label]="i18n.t(editor.kind === 'class' ? 'students.addClassLevel' : 'students.addBatch')">
            <h3 class="help">{{ i18n.t(editor.kind === 'class' ? 'students.addClassLevel' : 'students.addBatch') }}</h3>
            @if (editor.kind === 'class') {
              <div class="row-actions" role="group" [attr.aria-label]="i18n.t('students.classType')"><button [class]="classCreationMode() === 'numbered' ? 'primary' : 'secondary'" type="button" (click)="setClassCreationMode('numbered')" [attr.aria-pressed]="classCreationMode() === 'numbered'" [disabled]="academicSaving()">{{ i18n.t('students.numberedClass') }}</button><button [class]="classCreationMode() === 'custom' ? 'primary' : 'secondary'" type="button" (click)="setClassCreationMode('custom')" [attr.aria-pressed]="classCreationMode() === 'custom'" [disabled]="academicSaving()">{{ i18n.t('students.customClass') }}</button></div>
              @if (classCreationMode() === 'numbered') {
                <div class="field"><label [for]="target + '-new-class'">{{ i18n.t('students.newClassNumber') }}</label><input [id]="target + '-new-class'" type="number" formControlName="classLevel" min="1" max="12" step="1" [readOnly]="academicSaving()" /></div>
              } @else {
                <div class="field"><label [for]="target + '-new-class-name'">{{ i18n.t('students.newClassName') }}</label><input [id]="target + '-new-class-name'" formControlName="name" maxlength="100" [placeholder]="i18n.t('students.newClassNamePlaceholder')" [readOnly]="academicSaving()" /></div>
              }
            } @else {
              <p class="help">{{ classLabel(academicSetupForm.controls.classLevel.value) }}</p>
              <div class="field"><label [for]="target + '-new-batch'">{{ i18n.t('students.newBatchName') }}</label><input [id]="target + '-new-batch'" formControlName="name" maxlength="100" [readOnly]="academicSaving()" /></div>
              <div class="field"><label [for]="target + '-new-batch-code'">{{ i18n.t('students.newBatchCode') }}</label><input [id]="target + '-new-batch-code'" formControlName="code" maxlength="32" [readOnly]="academicSaving()" /></div>
            }
            @if (academicError(); as message) { <p class="field-error" role="alert">{{ message }}</p> }
            <div class="setup-actions form-actions"><button class="secondary" type="button" (click)="closeAcademicSetup()" [disabled]="academicSaving()">{{ i18n.t('students.cancel') }}</button><button class="primary" type="button" (click)="saveAcademicSetup()" [disabled]="isSubmitting()">{{ i18n.t(academicSaving() ? 'students.savingSetup' : 'students.saveAndSelect') }}</button></div>
          </section>
        }
      }
      @if (academicSuccess(); as message) { <p class="help" role="status">{{ message }}</p> }
    </ng-template>
  `,
})
export class StudentsPageComponent implements OnInit, OnDestroy {
  readonly access = inject(AccessFacade);
  readonly i18n = inject(I18nService);
  private readonly store = inject(Store);
  private readonly actions$ = inject(Actions);
  private readonly destroyRef = inject(DestroyRef);
  private readonly formBuilder = inject(FormBuilder);
  private readonly photoUrlService = inject(StudentPhotoUrls);
  private readonly academicApi = inject(AcademicApi);
  private readonly auth = inject(AuthFacade);
  private readonly injector = inject(Injector);
  private readonly route = inject(ActivatedRoute, { optional: true });
  private readonly router = inject(Router, { optional: true });
  readonly linkedStudent = signal<Student | null>(null);
  readonly linkedStudentLoading = signal(false);
  readonly linkedStudentError = signal<string | null>(null);
  private linkedStudentVersion = 0;

  readonly students = this.store.selectSignal(selectStudents);
  readonly loading = this.store.selectSignal(selectLoading);
  readonly saving = this.store.selectSignal(selectSaving);
  readonly uploadingPhotoId = this.store.selectSignal(selectUploadingPhotoId);
  readonly photoUrls = this.store.selectSignal(selectPhotoUrls);
  readonly currentPage = this.store.selectSignal(selectCurrentPage);
  readonly pageSize = this.store.selectSignal(selectPageSize);
  readonly totalCount = this.store.selectSignal(selectTotalCount);
  readonly totalPages = this.store.selectSignal(selectTotalPages);
  readonly hoveredPhoto = signal<{ fullName: string; classLevel: number; imageUrl: string; left: number; top: number } | null>(null);
  readonly error = this.store.selectSignal(selectError);
  readonly success = this.store.selectSignal(selectSuccess);
  readonly query = signal('');
  readonly formOpen = signal(false);
  readonly editingStudent = signal<Student | null>(null);
  readonly deactivatingStudent = signal<Student | null>(null);
  readonly activatingStudent = signal<Student | null>(null);
  readonly directoryStatus = signal<'active' | 'inactive'>('active');
  readonly selectedPhoto = signal<File | null>(null);
  readonly photoPreviewUrl = signal<string | null>(null);
  readonly photoError = signal<string | null>(null);
  readonly photoDropActive = signal(false);
  readonly createdStudentId = signal<string | null>(null);
  readonly editSelectedPhoto = signal<File | null>(null);
  readonly editPhotoPreviewUrl = signal<string | null>(null);
  readonly editPhotoError = signal<string | null>(null);
  readonly editPhotoDropActive = signal(false);
  readonly editPhotoUploadStudentId = signal<string | null>(null);
  readonly createBatches = signal<AcademicBatch[]>([]);
  readonly editBatches = signal<AcademicBatch[]>([]);
  readonly createBatchesLoading = signal(false);
  readonly editBatchesLoading = signal(false);
  readonly createBatchesFailed = signal(false);
  readonly editBatchesFailed = signal(false);
  readonly classLevels = signal<number[]>([]);
  readonly academicClasses = signal<AcademicClassSummary[]>([]);
  readonly classCreationMode = signal<'numbered' | 'custom'>('numbered');
  readonly classesLoading = signal(false);
  readonly classesFailed = signal(false);
  readonly academicSaving = signal(false);
  readonly canManageAcademic = computed(() => this.access.can('academics.create'));
  readonly editClassLevels = computed(() => {
    const current = this.editingStudent()?.classLevel;
    return [...new Set([...this.classLevels(), ...(current ? [current] : [])])].sort((left, right) => left - right);
  });
  readonly academicEditor = signal<{ target: 'create' | 'edit'; kind: 'class' | 'batch' } | null>(null);
  readonly academicError = signal<string | null>(null);
  readonly academicSuccess = signal<string | null>(null);
  readonly academicSetupForm = this.formBuilder.nonNullable.group({
    classLevel: [1, [Validators.required, Validators.min(1), Validators.pattern(/^\d+$/)]],
    name: ['', [Validators.maxLength(100)]],
    code: ['', [Validators.maxLength(32), Validators.pattern(/^$|^[A-Za-z0-9_-]+$/)]],
  });
  readonly pageSizes = [10, 25, 50];
  readonly filteredStudents = computed(() => filterStudents(this.students(), this.query(), (level) => this.classLabel(level)));
  readonly isActiveDirectory = computed(() => this.directoryStatus() === 'active');
  readonly displayTotalPages = computed(() => Math.max(1, this.totalPages()));
  readonly canGoPrevious = computed(() => this.currentPage() > 1 && !this.loading() && !this.isSubmitting());
  readonly canGoNext = computed(() => this.currentPage() < this.totalPages() && !this.loading() && !this.isSubmitting());
  readonly classCount = computed(() => new Set(this.students().map((student) => student.classLevel)).size);
  readonly isSubmitting = computed(() => this.saving() || this.uploadingPhotoId() !== null || this.academicSaving());
  readonly contactCoverage = computed(() => {
    const students = this.students();
    return students.length ? Math.round((students.filter((student) => !!student.guardianPhone.trim()).length / students.length) * 100) : 0;
  });
  readonly paginationSummary = computed(() => {
    const total = this.totalCount();
    const students = this.students();
    const matches = this.filteredStudents().length;
    const status = this.i18n.t(this.isActiveDirectory() ? 'students.active' : 'students.inactive');

    if (!total || !students.length) {
      return this.i18n.t('students.showingNone', { total, status });
    }

    if (this.query().trim()) {
      return this.i18n.t('students.showingMatches', {
        matches,
        studentWord: this.i18n.t(matches === 1 ? 'students.singularStudent' : 'students.pluralStudents'),
        total,
        status,
      });
    }

    const first = (this.currentPage() - 1) * this.pageSize() + 1;
    const last = Math.min(first + students.length - 1, total);
    return this.i18n.t('students.showingRange', { first, last, total, status });
  });
  readonly studentForm = this.formBuilder.nonNullable.group({
    studentNo: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(64), Validators.pattern(/^[A-Za-z0-9][A-Za-z0-9 -]*$/)]],
    fullName: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(256)]],
    fullNameBangla: ['', [Validators.maxLength(256)]],
    educationSession: ['', [Validators.maxLength(64)]],
    presentAddress: ['', [Validators.maxLength(1000)]],
    permanentAddress: ['', [Validators.maxLength(1000)]],
    classLevel: [0, [Validators.required, Validators.min(1), Validators.pattern(/^\d+$/)]],
    batchId: ['', [Validators.required]],
    guardianPhone: ['', [Validators.required, Validators.maxLength(64), Validators.pattern(/^(?=(?:.*\d){6})\+?[0-9][0-9 ()-]*$/)]],
    deviceUserId: ['', [Validators.maxLength(128)]],
  });
  readonly editStudentForm = this.formBuilder.nonNullable.group({
    studentNo: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(64), Validators.pattern(/^[A-Za-z0-9][A-Za-z0-9 -]*$/)]],
    fullName: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(256)]],
    fullNameBangla: ['', [Validators.maxLength(256)]],
    educationSession: ['', [Validators.maxLength(64)]],
    presentAddress: ['', [Validators.maxLength(1000)]],
    permanentAddress: ['', [Validators.maxLength(1000)]],
    classLevel: [0, [Validators.required, Validators.min(1), Validators.pattern(/^\d+$/)]],
    batchId: ['', [Validators.required]],
    guardianPhone: ['', [Validators.required, Validators.maxLength(64), Validators.pattern(/^(?=(?:.*\d){6})\+?[0-9][0-9 ()-]*$/)]],
    deviceUserId: ['', [Validators.maxLength(128)]],
  });

  private createBatchesLoadVersion = 0;
  private editBatchesLoadVersion = 0;
  private classesLoadVersion = 0;
  private academicContextVersion = 0;

  constructor() {
    this.studentForm.controls.classLevel.valueChanges.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((value) => this.onCreateClassChanged(value));
    this.editStudentForm.controls.classLevel.valueChanges.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((value) => this.onEditClassChanged(value));
    this.actions$.pipe(
      ofType(StudentsActions.createSuccess),
      takeUntilDestroyed(this.destroyRef),
    ).subscribe(({ student }) => {
      const photo = this.selectedPhoto();
      if (photo && this.access.can('students.edit')) {
        this.createdStudentId.set(student.id);
        this.store.dispatch(StudentsActions.uploadPhoto({ studentId: student.id, photo }));
        return;
      }

      this.completeStudentCreation();
    });

    this.actions$.pipe(
      ofType(StudentsActions.uploadPhotoSuccess),
      takeUntilDestroyed(this.destroyRef),
    ).subscribe(({ studentId }) => {
      if (this.createdStudentId() === studentId) {
        this.completeStudentCreation();
      }

      if (this.editPhotoUploadStudentId() === studentId && this.editingStudent()?.id === studentId) {
        this.completeStudentEdit();
      }
    });

    this.actions$.pipe(
      ofType(StudentsActions.updateSuccess),
      takeUntilDestroyed(this.destroyRef),
    ).subscribe(({ student }) => {
      if (this.editingStudent()?.id === student.id) {
        this.editingStudent.set(student);
        this.editStudentForm.reset({
          studentNo: student.studentNo,
          fullName: student.fullName,
          fullNameBangla: student.fullNameBangla ?? '',
          educationSession: student.educationSession ?? '',
          presentAddress: student.presentAddress ?? '',
          permanentAddress: student.permanentAddress ?? '',
          classLevel: student.classLevel,
          batchId: student.batchId ?? '',
          guardianPhone: student.guardianPhone,
          deviceUserId: student.deviceUserId ?? '',
        }, { emitEvent: false });
        const photo = this.editSelectedPhoto();
        if (photo && this.access.can('students.edit')) {
          this.editPhotoUploadStudentId.set(student.id);
          this.store.dispatch(StudentsActions.uploadPhoto({ studentId: student.id, photo }));
          return;
        }

        this.completeStudentEdit();
      }
    });

    this.actions$.pipe(
      ofType(StudentsActions.deactivateSuccess),
      takeUntilDestroyed(this.destroyRef),
    ).subscribe(({ student }) => {
      if (this.deactivatingStudent()?.id === student.id) {
        this.completeStudentDeactivation();
      }
    });

    this.actions$.pipe(
      ofType(StudentsActions.activateSuccess),
      takeUntilDestroyed(this.destroyRef),
    ).subscribe(({ student }) => {
      if (this.activatingStudent()?.id === student.id) {
        this.completeStudentActivation();
      }
    });
  }

  ngOnInit(): void {
    this.store.dispatch(StudentsActions.load({ isActive: true, page: 1, pageSize: this.pageSize() }));
    this.loadClassLevels();
    this.route?.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => this.openSearchResult(params.get('studentId')));
  }

  openSearchResult(id: string | null): void {
    const version = ++this.linkedStudentVersion;
    this.linkedStudent.set(null); this.linkedStudentLoading.set(false); this.linkedStudentError.set(null);
    if (!id) return;
    if (!/^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i.test(id) || !this.access.can('students.view')) {
      this.linkedStudentError.set('students.searchResultUnavailable'); return;
    }
    const owner = this.auth.session()?.user.id;
    this.linkedStudentLoading.set(true);
    this.injector.get(StudentsApi).get(id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (student) => {
        if (version !== this.linkedStudentVersion || owner !== this.auth.session()?.user.id || !this.access.can('students.view')) return;
        this.linkedStudentLoading.set(false);
        if (student.id !== id) { this.linkedStudentError.set('students.searchResultUnavailable'); return; }
        this.linkedStudent.set(student);
      },
      error: () => { if (version === this.linkedStudentVersion) { this.linkedStudentLoading.set(false); this.linkedStudentError.set('students.searchResultUnavailable'); } },
    });
  }
  closeSearchResult(): void {
    ++this.linkedStudentVersion; this.linkedStudent.set(null); this.linkedStudentLoading.set(false); this.linkedStudentError.set(null);
    if (this.route) void this.router?.navigate([], { relativeTo: this.route, queryParams: { studentId: null }, queryParamsHandling: 'merge', replaceUrl: true });
  }

  openCreateForm(): void {
    if (!(this.access.can('students.create'))) return;
    if (this.isSubmitting() || !this.isActiveDirectory()) {
      return;
    }

    this.store.dispatch(StudentsActions.clearFeedback());
    this.resetCreateForm();
    this.formOpen.set(true);
    this.loadClassLevels();
  }

  openEditForm(student: Student): void {
    if (!(this.access.can('students.edit'))) return;
    if (this.isSubmitting()) {
      return;
    }

    this.store.dispatch(StudentsActions.clearFeedback());
    this.clearEditSelectedPhoto();
    this.resetAcademicContext();
    this.editStudentForm.reset({
      studentNo: student.studentNo,
      fullName: student.fullName,
      fullNameBangla: student.fullNameBangla ?? '',
      educationSession: student.educationSession ?? '',
      presentAddress: student.presentAddress ?? '',
      permanentAddress: student.permanentAddress ?? '',
      classLevel: student.classLevel,
      batchId: student.batchId ?? '',
      guardianPhone: student.guardianPhone,
      deviceUserId: student.deviceUserId ?? '',
    }, { emitEvent: false });
    this.editingStudent.set(student);
    this.loadClassLevels();
    this.loadEditBatches(student.classLevel);
    if (student.hasPhoto && !this.photoUrl(student.id)) {
      this.store.dispatch(StudentsActions.loadPhoto({ studentId: student.id }));
    }
  }

  openDeactivateDialog(student: Student): void {
    if (!(this.access.can('students.status'))) return;
    if (this.isSubmitting() || !this.isActiveDirectory()) {
      return;
    }

    this.store.dispatch(StudentsActions.clearFeedback());
    this.deactivatingStudent.set(student);
  }

  openActivateDialog(student: Student): void {
    if (!(this.access.can('students.status'))) return;
    if (this.isSubmitting() || this.isActiveDirectory()) {
      return;
    }

    this.store.dispatch(StudentsActions.clearFeedback());
    this.activatingStudent.set(student);
  }

  closeCreateForm(): void {
    if (!this.isSubmitting()) {
      this.formOpen.set(false);
      this.resetCreateForm();
    }
  }

  closeFromBackdrop(event: MouseEvent): void {
    if (event.target === event.currentTarget) {
      this.closeCreateForm();
    }
  }

  closeEditForm(): void {
    if (!this.isSubmitting()) {
      this.completeStudentEdit();
    }
  }

  closeEditFromBackdrop(event: MouseEvent): void {
    if (event.target === event.currentTarget) {
      this.closeEditForm();
    }
  }

  closeDeactivateDialog(): void {
    if (!this.isSubmitting()) {
      this.completeStudentDeactivation();
    }
  }

  closeDeactivateFromBackdrop(event: MouseEvent): void {
    if (event.target === event.currentTarget) {
      this.closeDeactivateDialog();
    }
  }

  closeActivateDialog(): void {
    if (!this.isSubmitting()) {
      this.completeStudentActivation();
    }
  }

  closeActivateFromBackdrop(event: MouseEvent): void {
    if (event.target === event.currentTarget) {
      this.closeActivateDialog();
    }
  }

  setDirectoryStatus(status: 'active' | 'inactive'): void {
    if (status === this.directoryStatus() || this.isSubmitting()) {
      return;
    }

    this.store.dispatch(StudentsActions.clearFeedback());
    this.query.set('');
    this.hidePhotoPreview();
    this.directoryStatus.set(status);
    this.store.dispatch(StudentsActions.load({ isActive: status === 'active', page: 1, pageSize: this.pageSize() }));
  }

  goToPage(page: number): void {
    if (!Number.isInteger(page) || page < 1 || page === this.currentPage() || this.loading() || this.isSubmitting()) {
      return;
    }

    this.hidePhotoPreview();
    this.store.dispatch(StudentsActions.load({
      isActive: this.isActiveDirectory(),
      page,
      pageSize: this.pageSize(),
    }));
  }

  setPageSize(value: string): void {
    const pageSize = Number(value);
    if (!this.pageSizes.includes(pageSize) || pageSize === this.pageSize() || this.loading() || this.isSubmitting()) {
      return;
    }

    this.hidePhotoPreview();
    this.store.dispatch(StudentsActions.load({
      isActive: this.isActiveDirectory(),
      page: 1,
      pageSize,
    }));
  }

  setQuery(value: string): void {
    this.query.set(value);
  }

  classLabel(level: number): string {
    const name = this.academicClasses().find((item) => item.classLevel === level)?.name?.trim();
    return name && name.toLowerCase() !== `class ${level}`
      ? name : this.i18n.t('students.classLabel', { level });
  }

  onCreateClassChanged(value: string | number): void {
    const classLevel = Number(value);
    this.closeAcademicSetup();
    this.studentForm.controls.batchId.setValue('');
    this.loadCreateBatches(classLevel);
  }

  onEditClassChanged(value: string | number): void {
    const classLevel = Number(value);
    this.closeAcademicSetup();
    this.editStudentForm.controls.batchId.setValue('');
    this.loadEditBatches(classLevel);
  }

  isInvalid(name: keyof typeof this.studentForm.controls): boolean {
    const control = this.studentForm.controls[name];
    return control.invalid && (control.touched || control.dirty);
  }

  isEditInvalid(name: keyof typeof this.editStudentForm.controls): boolean {
    const control = this.editStudentForm.controls[name];
    return control.invalid && (control.touched || control.dirty);
  }

  clearFeedback(): void {
    this.store.dispatch(StudentsActions.clearFeedback());
  }

  createStudent(): void {
    if (!(this.access.can('students.create'))) return;
    if (this.isSubmitting() || this.classesLoading() || this.createBatchesLoading()) {
      return;
    }
    const existingStudentId = this.createdStudentId();
    if (existingStudentId) {
      const photo = this.selectedPhoto();
      if (photo && this.access.can('students.edit')) {
        this.store.dispatch(StudentsActions.uploadPhoto({ studentId: existingStudentId, photo }));
      } else {
        this.completeStudentCreation();
      }
      return;
    }

    if (this.studentForm.invalid) {
      this.studentForm.markAllAsTouched();
      return;
    }

    const value = this.studentForm.getRawValue();
    const batch = this.findBatch(this.createBatches(), value.classLevel, value.batchId);
    if (!batch) {
      this.studentForm.controls.batchId.setErrors({ required: true });
      this.studentForm.controls.batchId.markAsTouched();
      return;
    }
    this.store.dispatch(StudentsActions.create({
      request: {
        studentNo: value.studentNo.trim(),
        fullName: value.fullName.trim(),
        fullNameBangla: value.fullNameBangla.trim() || null,
        educationSession: value.educationSession.trim() || null,
        presentAddress: value.presentAddress.trim() || null,
        permanentAddress: value.permanentAddress.trim() || null,
        classLevel: value.classLevel,
        batchId: batch.id,
        batchName: batch.name,
        guardianPhone: value.guardianPhone.trim(),
        deviceUserId: value.deviceUserId.trim() || null,
      },
    }));
  }

  updateStudent(): void {
    if (!(this.access.can('students.edit'))) return;
    const student = this.editingStudent();
    if (!student || this.isSubmitting() || this.classesLoading() || this.editBatchesLoading()) {
      return;
    }

    if (this.editStudentForm.invalid) {
      this.editStudentForm.markAllAsTouched();
      return;
    }

    const photo = this.editSelectedPhoto();
    if (photo && this.editPhotoUploadStudentId() === student.id && !this.editStudentForm.dirty) {
      this.store.dispatch(StudentsActions.uploadPhoto({ studentId: student.id, photo }));
      return;
    }

    if (photo && !this.editStudentForm.dirty) {
      this.editPhotoUploadStudentId.set(student.id);
      this.store.dispatch(StudentsActions.uploadPhoto({ studentId: student.id, photo }));
      return;
    }

    const value = this.editStudentForm.getRawValue();
    const batch = this.findBatch(this.editBatches(), value.classLevel, value.batchId);
    if (!batch) {
      this.editStudentForm.controls.batchId.setErrors({ required: true });
      this.editStudentForm.controls.batchId.markAsTouched();
      return;
    }
    this.store.dispatch(StudentsActions.update({
      studentId: student.id,
      request: {
        studentNo: value.studentNo.trim(),
        fullName: value.fullName.trim(),
        fullNameBangla: value.fullNameBangla.trim() || null,
        educationSession: value.educationSession.trim() || null,
        presentAddress: value.presentAddress.trim() || null,
        permanentAddress: value.permanentAddress.trim() || null,
        classLevel: value.classLevel,
        batchId: batch.id,
        batchName: batch.name,
        guardianPhone: value.guardianPhone.trim(),
        deviceUserId: value.deviceUserId.trim() || null,
      },
    }));
  }

  deactivateStudent(): void {
    if (!(this.access.can('students.status'))) return;
    const student = this.deactivatingStudent();
    if (!student || this.isSubmitting()) {
      return;
    }

    this.store.dispatch(StudentsActions.deactivate({ student }));
  }

  activateStudent(): void {
    if (!(this.access.can('students.status'))) return;
    const student = this.activatingStudent();
    if (!student || this.isSubmitting()) {
      return;
    }

    this.store.dispatch(StudentsActions.activate({ student }));
  }

  onPhotoInput(event: Event): void {
    if (!(this.access.can('students.edit'))) return;
    const input = event.target as HTMLInputElement;
    const photo = input.files?.item(0) ?? null;
    input.value = '';
    if (photo && this.access.can('students.edit')) {
      this.selectPhoto(photo);
    }
  }

  onPhotoDragOver(event: DragEvent): void {
    event.preventDefault();
    if (!this.isSubmitting()) {
      this.photoDropActive.set(true);
    }
  }

  onPhotoDragLeave(event: DragEvent): void {
    event.preventDefault();
    this.photoDropActive.set(false);
  }

  onPhotoDrop(event: DragEvent): void {
    if (!(this.access.can('students.edit'))) return;
    event.preventDefault();
    this.photoDropActive.set(false);
    if (this.isSubmitting()) {
      return;
    }

    const files = event.dataTransfer?.files;
    if (!files?.length) {
      this.photoError.set(this.i18n.t('students.photoDropEmpty'));
      return;
    }

    if (files.length > 1) {
      this.photoError.set(this.i18n.t('students.photoDropMultiple'));
      return;
    }

    this.selectPhoto(files.item(0)!);
  }

  removeSelectedPhoto(): void {
    if (this.isSubmitting()) {
      return;
    }

    this.clearSelectedPhoto();
  }

  onEditPhotoInput(event: Event): void {
    if (!(this.access.can('students.edit'))) return;
    const input = event.target as HTMLInputElement;
    const photo = input.files?.item(0) ?? null;
    input.value = '';
    if (photo && this.access.can('students.edit')) {
      this.selectEditPhoto(photo);
    }
  }

  onEditPhotoDragOver(event: DragEvent): void {
    event.preventDefault();
    if (!this.isSubmitting()) {
      this.editPhotoDropActive.set(true);
    }
  }

  onEditPhotoDragLeave(event: DragEvent): void {
    event.preventDefault();
    this.editPhotoDropActive.set(false);
  }

  onEditPhotoDrop(event: DragEvent): void {
    if (!(this.access.can('students.edit'))) return;
    event.preventDefault();
    this.editPhotoDropActive.set(false);
    if (this.isSubmitting()) {
      return;
    }

    const files = event.dataTransfer?.files;
    if (!files?.length) {
      this.editPhotoError.set(this.i18n.t('students.photoDropEmpty'));
      return;
    }

    if (files.length > 1) {
      this.editPhotoError.set(this.i18n.t('students.photoDropMultiple'));
      return;
    }

    this.selectEditPhoto(files.item(0)!);
  }

  removeEditSelectedPhoto(): void {
    if (!this.isSubmitting()) {
      this.clearEditSelectedPhoto();
    }
  }

  photoUrl(studentId: string): string | null {
    return this.photoUrls()[studentId] ?? null;
  }

  showPhotoPreview(student: Student, imageUrl: string, event: MouseEvent | FocusEvent): void {
    const trigger = event.currentTarget;
    if (!(trigger instanceof HTMLElement)) {
      return;
    }

    const rect = trigger.getBoundingClientRect();
    const previewWidth = 128;
    const previewHeight = 198;
    const gutter = 12;
    const maxLeft = Math.max(gutter, window.innerWidth - previewWidth - gutter);
    const maxTop = Math.max(gutter, window.innerHeight - previewHeight - gutter);
    const preferredLeft = rect.right + gutter;
    const fallbackLeft = rect.left - previewWidth - gutter;
    const left = Math.min(Math.max(gutter, preferredLeft + previewWidth <= window.innerWidth ? preferredLeft : fallbackLeft), maxLeft);
    const top = Math.min(Math.max(gutter, rect.top + (rect.height - previewHeight) / 2), maxTop);

    this.hoveredPhoto.set({ fullName: student.fullName, classLevel: student.classLevel, imageUrl, left, top });
  }

  hidePhotoPreview(): void {
    this.hoveredPhoto.set(null);
  }

  initials(name: string): string {
    return name
      .trim()
      .split(/\s+/)
      .filter(Boolean)
      .slice(0, 2)
      .map((part) => part[0]?.toUpperCase() ?? '')
      .join('') || '•';
  }

  formatPhotoSize(bytes: number): string {
    const formatter = new Intl.NumberFormat(this.i18n.language() === 'bn' ? 'bn-BD' : 'en-BD', {
      maximumFractionDigits: 1,
      minimumFractionDigits: 0,
    });
    if (bytes < 1024 * 1024) {
      return this.i18n.t('students.kilobytes', { value: formatter.format(Math.max(1, Math.round(bytes / 1024))) });
    }

    return this.i18n.t('students.megabytes', { value: formatter.format(bytes / (1024 * 1024)) });
  }

  displayDate(value: string | Date): string {
    return new Intl.DateTimeFormat(this.i18n.language() === 'bn' ? 'bn-BD' : 'en-BD', {
      day: '2-digit',
      month: 'short',
      year: 'numeric',
    }).format(new Date(value));
  }

  feedbackMessage(message: string): string {
    if (this.i18n.language() === 'en') {
      return message;
    }

    const fieldErrorKeys: Record<string, string> = {
      'Student name in Bangla must be 256 characters or fewer.': 'students.fullNameBanglaError',
      'Education session must be 64 characters or fewer.': 'students.educationSessionError',
      'Present address must be 1000 characters or fewer.': 'students.presentAddressError',
      'Permanent address must be 1000 characters or fewer.': 'students.permanentAddressError',
    };
    if (fieldErrorKeys[message]) return this.i18n.t(fieldErrorKeys[message]);

    const added = /^(.+) was added to the student directory\.$/.exec(message);
    if (added) return this.i18n.t('students.successAdded', { name: added[1] });
    const updated = /^(.+) was updated\.$/.exec(message);
    if (updated) return this.i18n.t('students.successUpdated', { name: updated[1] });
    const deactivated = /^(.+) was made inactive\. Their record was not erased\.$/.exec(message);
    if (deactivated) return this.i18n.t('students.successDeactivated', { name: deactivated[1] });
    const reactivated = /^(.+) was reactivated and returned to the active directory\.$/.exec(message);
    if (reactivated) return this.i18n.t('students.successReactivated', { name: reactivated[1] });
    const photoSaved = /^The photo for (.+) was saved\.$/.exec(message);
    if (photoSaved) return this.i18n.t('students.successPhoto', { name: photoSaved[1] });
    return this.i18n.errorMessage(message, 'students.requestFailed');
  }

  ngOnDestroy(): void {
    this.clearSelectedPhoto();
    this.clearEditSelectedPhoto();
    this.photoUrlService.releaseAll();
    this.store.dispatch(StudentsActions.clearPhotoUrls());
  }

  private selectPhoto(photo: File): void {
    const message = this.photoValidationMessage(photo);
    if (message) {
      this.photoError.set(message);
      return;
    }

    this.clearSelectedPhoto();
    this.selectedPhoto.set(photo);
    this.photoPreviewUrl.set(URL.createObjectURL(photo));
    this.photoError.set(null);
    this.store.dispatch(StudentsActions.clearFeedback());
  }

  private clearSelectedPhoto(): void {
    const previewUrl = this.photoPreviewUrl();
    if (previewUrl) {
      URL.revokeObjectURL(previewUrl);
    }
    this.selectedPhoto.set(null);
    this.photoPreviewUrl.set(null);
    this.photoError.set(null);
  }

  private selectEditPhoto(photo: File): void {
    const message = this.photoValidationMessage(photo);
    if (message) {
      this.editPhotoError.set(message);
      return;
    }

    this.clearEditSelectedPhoto();
    this.editSelectedPhoto.set(photo);
    this.editPhotoPreviewUrl.set(URL.createObjectURL(photo));
    this.store.dispatch(StudentsActions.clearFeedback());
  }

  private clearEditSelectedPhoto(): void {
    const previewUrl = this.editPhotoPreviewUrl();
    if (previewUrl) {
      URL.revokeObjectURL(previewUrl);
    }
    this.editSelectedPhoto.set(null);
    this.editPhotoPreviewUrl.set(null);
    this.editPhotoError.set(null);
    this.editPhotoDropActive.set(false);
    this.editPhotoUploadStudentId.set(null);
  }

  private photoValidationMessage(photo: File): string | null {
    const acceptedTypes = ['image/jpeg', 'image/png', 'image/webp'];
    if (!acceptedTypes.includes(photo.type.toLocaleLowerCase())) {
      return this.i18n.t('students.photoInvalidType');
    }

    if (photo.size > 2 * 1024 * 1024) {
      return this.i18n.t('students.photoTooLarge');
    }

    return null;
  }

  private completeStudentCreation(): void {
    this.formOpen.set(false);
    this.resetCreateForm();
  }

  loadClassLevels(): void {
    const version = ++this.classesLoadVersion;
    const context = this.academicContextVersion;
    this.classesLoading.set(true);
    this.classesFailed.set(false);
    this.academicApi.classes().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (classes) => {
        if (version !== this.classesLoadVersion || context !== this.academicContextVersion) return;
        this.academicClasses.set(classes);
        this.classLevels.set([...new Set(classes.map((item) => item.classLevel))].sort((left, right) => left - right));
        this.classesLoading.set(false);
      },
      error: () => {
        if (version !== this.classesLoadVersion || context !== this.academicContextVersion) return;
        this.classesLoading.set(false);
        this.classesFailed.set(true);
      },
    });
  }

  retryBatches(target: 'create' | 'edit'): void {
    const classLevel = this.formFor(target).controls.classLevel.value;
    if (target === 'create') this.loadCreateBatches(classLevel);
    else this.loadEditBatches(classLevel);
  }

  openAcademicSetup(target: 'create' | 'edit', kind: 'class' | 'batch'): void {
    if (!this.canManageAcademic() || this.isSubmitting() || !this.isAcademicContextOpen(target)) return;
    const selectedLevel = this.formFor(target).controls.classLevel.value;
    if (kind === 'batch' && !isClassLevel(selectedLevel)) return;
    const nextLevel = Array.from({ length: 12 }, (_, index) => index + 1).find((level) => !this.classLevels().includes(level)) ?? 1;
    this.academicSetupForm.reset({ classLevel: kind === 'batch' ? selectedLevel : nextLevel, name: '', code: '' });
    this.classCreationMode.set('numbered');
    this.academicError.set(null);
    this.academicSuccess.set(null);
    this.academicEditor.set({ target, kind });
  }

  closeAcademicSetup(): void {
    if (this.academicSaving()) return;
    this.academicEditor.set(null);
    this.academicError.set(null);
    this.academicSuccess.set(null);
  }

  setClassCreationMode(mode: 'numbered' | 'custom'): void {
    if (this.academicSaving()) return;
    this.classCreationMode.set(mode);
    this.academicError.set(null);
  }

  saveAcademicSetup(): void {
    const editor = this.academicEditor();
    if (!editor || !this.canManageAcademic() || this.isSubmitting() || !this.isAcademicContextOpen(editor.target)) return;
    const { classLevel, name, code } = this.academicSetupForm.getRawValue();
    this.academicError.set(null);
    const customClass = editor.kind === 'class' && this.classCreationMode() === 'custom';
    if (!customClass && (!isClassLevel(classLevel) || (editor.kind === 'class' && classLevel > 12))) {
      this.academicError.set(this.i18n.t('students.newClassNumberError'));
      return;
    }
    const normalizedName = name.trim().replace(/\s+/g, ' ');
    if (customClass && (!normalizedName || normalizedName.length > 100)) {
      this.academicError.set(this.i18n.t('students.classNameError'));
      return;
    }
    if (editor.kind === 'batch' && (!normalizedName || normalizedName.length > 100 || this.academicSetupForm.controls.code.invalid)) {
      this.academicError.set(this.i18n.t('students.batchSetupInvalid'));
      return;
    }
    if (editor.kind === 'batch' && this.formFor(editor.target).controls.classLevel.value !== classLevel) {
      this.closeAcademicSetup();
      return;
    }

    const existingClass = editor.kind === 'class' ? this.academicClasses().find((item) => customClass
      ? item.name?.trim().toLowerCase() === normalizedName.toLowerCase() : item.classLevel === classLevel) : null;
    if (existingClass) {
      this.selectSavedClass(editor.target, existingClass.classLevel, existingClass);
      return;
    }
    const existingBatch = (editor.target === 'create' ? this.createBatches() : this.editBatches())
      .find((batch) => batch.classLevel === classLevel && (batch.name.toLowerCase() === normalizedName.toLowerCase()
        || (!!code.trim() && batch.code?.toLowerCase() === code.trim().toLowerCase())));
    if (editor.kind === 'batch' && existingBatch) {
      this.selectSavedBatch(editor.target, existingBatch);
      return;
    }

    const context = this.academicContextVersion;
    this.academicSaving.set(true);
    if (editor.kind === 'class') {
      this.academicApi.createClass(customClass ? { name: normalizedName } : { classLevel }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: (saved) => {
          this.academicSaving.set(false);
          if (context !== this.academicContextVersion || !this.isAcademicContextOpen(editor.target)) return;
          this.selectSavedClass(editor.target, saved.classLevel, saved);
        },
        error: (error: unknown) => this.academicSetupFailed(error, context),
      });
    } else {
      this.academicApi.createBatch({ classLevel, name: normalizedName, code: code.trim() || null })
        .pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
          next: (batch) => {
            this.academicSaving.set(false);
            if (context !== this.academicContextVersion || !this.isAcademicContextOpen(editor.target)
              || this.formFor(editor.target).controls.classLevel.value !== classLevel) return;
            this.selectSavedBatch(editor.target, batch);
          },
          error: (error: unknown) => this.academicSetupFailed(error, context),
        });
    }
  }

  private formFor(target: 'create' | 'edit') {
    return target === 'create' ? this.studentForm : this.editStudentForm;
  }

  private isAcademicContextOpen(target: 'create' | 'edit'): boolean {
    return target === 'create' ? this.formOpen() : this.editingStudent() !== null;
  }

  private selectSavedClass(target: 'create' | 'edit', classLevel: number, saved: AcademicClassSummary): void {
    this.classesLoadVersion++;
    this.classLevels.update((levels) => [...new Set([...levels, classLevel])].sort((left, right) => left - right));
    this.academicClasses.update((classes) => [...classes.filter((item) => item.classLevel !== classLevel), saved]
      .sort((left, right) => left.classLevel - right.classLevel));
    this.classesFailed.set(false);
    this.classesLoading.set(false);
    this.academicEditor.set(null);
    const control = this.formFor(target).controls.classLevel;
    control.setValue(classLevel);
    control.markAsDirty();
    this.academicSuccess.set(this.i18n.t('students.classSavedSelected'));
  }

  private selectSavedBatch(target: 'create' | 'edit', batch: AcademicBatch): void {
    const list = target === 'create' ? this.createBatches : this.editBatches;
    if (target === 'create') this.createBatchesFailed.set(false);
    else this.editBatchesFailed.set(false);
    list.update((batches) => [...batches.filter((item) => item.id !== batch.id), batch].sort((left, right) => left.name.localeCompare(right.name)));
    this.academicEditor.set(null);
    this.academicError.set(null);
    const control = this.formFor(target).controls.batchId;
    control.setValue(batch.id);
    control.markAsDirty();
    this.academicSuccess.set(this.i18n.t('students.batchSavedSelected'));
  }

  private academicSetupFailed(error: unknown, context: number): void {
    this.academicSaving.set(false);
    if (context !== this.academicContextVersion) return;
    const body: unknown = error instanceof HttpErrorResponse ? error.error : null;
    const detail = body && typeof body === 'object' && 'detail' in body && typeof body.detail === 'string' ? body.detail : null;
    this.academicError.set(detail || this.i18n.t(error instanceof HttpErrorResponse && error.status === 409
      ? 'students.setupAlreadyExists' : 'students.setupSaveError'));
  }

  private resetAcademicContext(): void {
    this.academicContextVersion++;
    this.classesLoadVersion++;
    this.createBatchesLoadVersion++;
    this.editBatchesLoadVersion++;
    this.classesLoading.set(false);
    this.classesFailed.set(false);
    this.academicEditor.set(null);
    this.academicError.set(null);
    this.academicSuccess.set(null);
  }

  private loadCreateBatches(classLevel: number): void {
    const version = ++this.createBatchesLoadVersion;
    if (!isClassLevel(classLevel)) {
      this.createBatches.set([]);
      this.createBatchesLoading.set(false);
      this.createBatchesFailed.set(false);
      return;
    }

    this.createBatchesLoading.set(true);
    this.createBatchesFailed.set(false);
    this.academicApi.batches(classLevel).subscribe({
      next: (batches) => {
        if (version !== this.createBatchesLoadVersion || this.studentForm.controls.classLevel.value !== classLevel) {
          return;
        }
        this.createBatches.set(batches);
        this.createBatchesLoading.set(false);
        if (!batches.some((batch) => batch.id === this.studentForm.controls.batchId.value)) {
          this.studentForm.controls.batchId.setValue('', { emitEvent: false });
        }
      },
      error: () => {
        if (version !== this.createBatchesLoadVersion || this.studentForm.controls.classLevel.value !== classLevel) {
          return;
        }
        this.createBatches.set([]);
        this.createBatchesLoading.set(false);
        this.createBatchesFailed.set(true);
      },
    });
  }

  private loadEditBatches(classLevel: number): void {
    const version = ++this.editBatchesLoadVersion;
    if (!isClassLevel(classLevel)) {
      this.editBatches.set([]);
      this.editBatchesLoading.set(false);
      this.editBatchesFailed.set(false);
      return;
    }

    this.editBatchesLoading.set(true);
    this.editBatchesFailed.set(false);
    this.editBatches.set(this.withHistoricalBatch([], classLevel));
    this.academicApi.batches(classLevel).subscribe({
      next: (batches) => {
        if (version !== this.editBatchesLoadVersion || this.editStudentForm.controls.classLevel.value !== classLevel) {
          return;
        }
        const available = this.withHistoricalBatch(batches, classLevel);
        this.editBatches.set(available);
        this.editBatchesLoading.set(false);
        if (!available.some((batch) => batch.id === this.editStudentForm.controls.batchId.value)) {
          this.editStudentForm.controls.batchId.setValue('', { emitEvent: false });
        }
      },
      error: () => {
        if (version !== this.editBatchesLoadVersion || this.editStudentForm.controls.classLevel.value !== classLevel) {
          return;
        }
        this.editBatches.set(this.withHistoricalBatch([], classLevel));
        this.editBatchesLoading.set(false);
        this.editBatchesFailed.set(true);
      },
    });
  }

  private findBatch(batches: AcademicBatch[], classLevel: number, batchId: string): AcademicBatch | null {
    return batches.find((batch) => batch.id === batchId && batch.classLevel === classLevel) ?? null;
  }

  private withHistoricalBatch(batches: AcademicBatch[], classLevel: number): AcademicBatch[] {
    const student = this.editingStudent();
    if (!student?.batchId || !student.batchName || student.classLevel !== classLevel
      || batches.some((batch) => batch.id === student.batchId)) return batches;
    return [...batches, {
      id: student.batchId,
      classLevel,
      name: student.batchName,
      code: null,
      coordinatorUserId: null,
      coordinatorName: null,
    }];
  }

  private completeStudentEdit(): void {
    this.resetAcademicContext();
    this.editingStudent.set(null);
    this.editStudentForm.reset({
      studentNo: '', fullName: '', fullNameBangla: '', educationSession: '', presentAddress: '', permanentAddress: '',
      classLevel: 0, batchId: '', guardianPhone: '', deviceUserId: '',
    }, { emitEvent: false });
    this.editBatches.set([]);
    this.editBatchesFailed.set(false);
    this.clearEditSelectedPhoto();
  }

  private completeStudentDeactivation(): void {
    this.deactivatingStudent.set(null);
    this.hidePhotoPreview();
  }

  private completeStudentActivation(): void {
    this.activatingStudent.set(null);
    this.hidePhotoPreview();
  }

  private resetCreateForm(): void {
    this.resetAcademicContext();
    this.studentForm.reset({
      studentNo: '', fullName: '', fullNameBangla: '', educationSession: '', presentAddress: '', permanentAddress: '',
      classLevel: 0, batchId: '', guardianPhone: '', deviceUserId: '',
    }, { emitEvent: false });
    this.createBatches.set([]);
    this.createBatchesFailed.set(false);
    this.createdStudentId.set(null);
    this.clearSelectedPhoto();
  }
}
function filterStudents<T extends { studentNo: string; fullName: string; classLevel: number; batchName: string | null; guardianPhone: string; deviceUserId: string | null }>(students: T[], query: string, classLabel: (level: number) => string): T[] {
  const term = query.trim().toLocaleLowerCase();
  if (!term) {
    return students;
  }

  return students.filter((student) => [
    student.studentNo,
    student.fullName,
    String(student.classLevel),
    classLabel(student.classLevel),
    student.batchName ?? '',
    student.guardianPhone,
    student.deviceUserId ?? '',
  ].some((value) => value.toLocaleLowerCase().includes(term)));
}

function isClassLevel(value: number): boolean {
  return Number.isInteger(value) && value >= 1;
}
