import { AccessFacade } from '../../../core/access/access.facade';
import { AccessDirective } from '../../../core/access/access.directive';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, HostListener, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { I18nService } from '../../../core/i18n/i18n.service';
import { StaffApi } from '../data/staff.api';
import { TeacherAssignmentsComponent } from './teacher-assignments.component';
import { EmploymentType, PayPayrollRequest, PayrollDetail, PayrollPayment, PreparePayrollRequest, StaffDetail, StaffFilters, StaffPage, StaffPaymentMethod, StaffPaymentType, StaffProfile, StaffProfileRequest, StaffType, TeacherPayrollPreview } from '../data/staff.models';

interface ProfileDraft {
  staffNo: string; fullName: string; staffType: StaffType; employmentType: EmploymentType;
  paymentType: StaffPaymentType; rate: string; phone: string; designation: string; joinedOn: string;
}
interface PaymentDraft { amount: string; paidOn: string; method: StaffPaymentMethod; reference: string; notes: string; }
interface CorrectionDraft { rate: string; units: string; reason: string; }

@Component({
  selector: 'app-staff-page', standalone: true, imports: [AccessDirective, FormsModule, RouterLink, TeacherAssignmentsComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './staff-page.component.html', styleUrl: './staff-page.component.scss',
})
export class StaffPageComponent implements OnInit {
  readonly access = inject(AccessFacade);
  readonly i18n = inject(I18nService);
  private readonly api = inject(StaffApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute, { optional: true });
  readonly page = signal<StaffPage | null>(null);
  readonly staffDetail = signal<StaffDetail | null>(null);
  readonly payrollDetail = signal<PayrollDetail | null>(null);
  readonly selectedStaffId = signal<string | null>(null);
  readonly selectedPayrollId = signal<string | null>(null);
  readonly loading = signal(false);
  readonly listFailed = signal(false);
  readonly staffLoading = signal(false);
  readonly staffFailed = signal(false);
  readonly payrollLoading = signal(false);
  readonly payrollFailed = signal(false);
  readonly payrollPreview = signal<TeacherPayrollPreview | null>(null);
  readonly previewLoading = signal(false);
  readonly previewFailed = signal(false);
  readonly savingProfile = signal(false);
  readonly changingStatus = signal(false);
  readonly preparing = signal(false);
  readonly correcting = signal(false);
  readonly paying = signal(false);
  readonly assignmentSaving = signal(false);
  readonly assignmentDirty = signal(false);
  readonly assignmentCount = signal<number | null>(null);
  readonly prepareUncertain = signal(false);
  readonly paymentUncertain = signal(false);
  readonly busy = computed(() => this.savingProfile() || this.changingStatus() || this.preparing() || this.correcting() || this.paying() || this.assignmentSaving());
  readonly locked = computed(() => this.busy() || this.prepareUncertain() || this.paymentUncertain() || this.assignmentDirty());
  readonly profileOpen = signal(false);
  readonly editingProfile = signal<StaffProfile | null>(null);
  readonly profile = signal<ProfileDraft>(emptyProfile());
  private readonly profileBaseline = signal(JSON.stringify(emptyProfile()));
  readonly profileDirty = computed(() => this.profileOpen() && JSON.stringify(this.profile()) !== this.profileBaseline());
  readonly payment = signal<PaymentDraft>(emptyPayment());
  readonly paymentDirty = computed(() => {
    const draft = this.payment();
    return !!draft.amount.trim() || !!draft.reference.trim() || !!draft.notes.trim() || draft.method !== 'Cash' || draft.paidOn !== businessDate();
  });
  readonly correctionOpen = signal(false);
  readonly correction = signal<CorrectionDraft>({ rate: '', units: '', reason: '' });
  private readonly correctionBaseline = signal('');
  readonly correctionDirty = computed(() => this.correctionOpen() && JSON.stringify(this.correction()) !== this.correctionBaseline());
  readonly error = signal<string | null>(null);
  readonly success = signal<string | null>(null);
  readonly staffTypes: StaffType[] = ['Teacher', 'OfficeStaff'];
  readonly employmentTypes: EmploymentType[] = ['FullTime', 'PartTime'];
  readonly paymentTypes: StaffPaymentType[] = ['FixedSalary', 'PerClass'];
  readonly methods: StaffPaymentMethod[] = ['Cash', 'bKash', 'Nagad', 'Bank'];
  readonly today = businessDate();
  readonly currentMonth = businessDate().slice(0, 7);
  readonly historyTotals = computed(() => (this.staffDetail()?.payrolls ?? []).reduce((sum, item) => ({
    amount: sum.amount + item.amount, paid: sum.paid + item.paidAmount, balance: sum.balance + item.balance,
  }), { amount: 0, paid: 0, balance: 0 }));
  filters: StaffFilters = { search: '', staffType: '', employmentType: '', paymentType: '', isActive: true };
  private appliedFilters: StaffFilters = { ...this.filters };
  pageSize = 10;
  historyYear = Number(businessDate().slice(0, 4));
  prepareMonth = businessDate().slice(0, 7);
  prepareUnits = '1';
  private listVersion = 0;
  private staffVersion = 0;
  private payrollVersion = 0;
  private previewVersion = 0;
  private prepareAttempt: { staffId: string; fingerprint: string; request: PreparePayrollRequest } | null = null;
  private paymentAttempt: { payrollId: string; fingerprint: string; request: PayPayrollRequest } | null = null;

  ngOnInit(): void {
    this.loadStaff();
    this.route?.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const id = params.get('staffId');
      if (!id) return;
      if (!/^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i.test(id)
        || !this.access.can(['employees.view', 'payroll.view'])) { this.showError('staff.error.detail'); return; }
      this.selectStaff(id);
    });
  }

  loadStaff(page = this.page()?.page ?? 1): void {
    const version = ++this.listVersion;
    this.loading.set(true); this.listFailed.set(false);
    this.api.list(this.appliedFilters, page, this.pageSize).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (result) => {
        if (version !== this.listVersion) return;
        this.loading.set(false);
        if (!result.items.length && result.totalCount > 0 && page > result.totalPages) { this.loadStaff(Math.max(1, result.totalPages)); return; }
        this.page.set(result);
      },
      error: (error: unknown) => { if (version !== this.listVersion) return; this.loading.set(false); this.listFailed.set(true); this.error.set(this.apiError(error, 'staff.error.list')); },
    });
  }

  applyFilters(): void {
    if (this.locked() || !this.canLeaveDetail()) return;
    if (this.filters.search.trim().length > 100) { this.showError('staff.error.search'); return; }
    this.appliedFilters = { ...this.filters, search: this.filters.search.trim() };
    this.loadStaff(1);
  }

  changePage(page: number): void {
    if (this.locked() || this.loading() || !this.canLeaveDetail() || page < 1 || page > (this.page()?.totalPages ?? 1)) return;
    this.loadStaff(page);
  }

  selectStaff(id: string): void {
    if (this.locked() || (id === this.selectedStaffId() && this.staffDetail()) || !this.canLeaveDetail()) return;
    this.closeDrafts(); this.clearFeedback(); this.selectedStaffId.set(id); this.staffDetail.set(null);
    this.assignmentCount.set(null);
    ++this.previewVersion; this.payrollPreview.set(null); this.previewLoading.set(false); this.previewFailed.set(false);
    this.clearPayroll(); this.loadStaffDetail(id, true);
  }

  refreshStaff(): void {
    if (this.locked() || !this.canLeaveDetail()) return;
    const id = this.selectedStaffId(); if (id) this.loadStaffDetail(id);
  }

  changeYear(value: string): void {
    if (this.locked() || !this.canLeaveDetail()) return;
    const year = Number(value);
    if (!Number.isInteger(year) || year < 2000 || year > 2100) { this.showError('staff.error.year'); return; }
    this.historyYear = year; this.clearPayroll();
    const id = this.selectedStaffId(); if (id) this.loadStaffDetail(id);
  }

  private loadStaffDetail(id: string, initializePrepare = false): void {
    const version = ++this.staffVersion; const year = this.historyYear;
    this.staffLoading.set(true); this.staffFailed.set(false);
    this.api.detail(id, year).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (detail) => {
        if (version !== this.staffVersion || id !== this.selectedStaffId() || year !== this.historyYear) return;
        this.staffLoading.set(false);
        // A staff refresh can overlap a payroll save. Retain every locally newer
        // payroll revision, even if another payslip has since been selected.
        const current = this.staffDetail();
        const merged = new Map(detail.payrolls.map((payroll) => [payroll.id, payroll]));
        if (current?.staff.id === id && current.year === year) {
          for (const payroll of current.payrolls) {
            const incoming = merged.get(payroll.id);
            if (!incoming || payroll.revision > incoming.revision) merged.set(payroll.id, payroll);
          }
        }
        const staff = current?.staff.id === id && current.staff.revision > detail.staff.revision ? current.staff : detail.staff;
        this.staffDetail.set({ ...detail, staff, payrolls: [...merged.values()].sort((left, right) => right.month.localeCompare(left.month)) });
        if (initializePrepare && !this.prepareAttempt) this.prepareUnits = detail.staff.paymentType === 'FixedSalary' ? '1' : '';
        this.loadPayrollPreview();
      },
      error: (error: unknown) => { if (version !== this.staffVersion || id !== this.selectedStaffId()) return; this.staffLoading.set(false); this.staffFailed.set(true); this.error.set(this.apiError(error, 'staff.error.detail')); },
    });
  }

  startCreate(): void {
    if (!(this.access.can('employees.create'))) return;
    if (this.locked() || this.staffLoading() || !this.canLeaveDetail()) return;
    this.editingProfile.set(null); this.openProfile(emptyProfile());
  }
  startEdit(): void {
    if (!(this.access.can('employees.edit'))) return;
    const staff = this.staffDetail()?.staff;
    if (!staff || this.locked() || this.staffLoading() || !this.canLeaveDetail()) return;
    this.editingProfile.set(staff);
    this.openProfile({ staffNo: staff.staffNo, fullName: staff.fullName, staffType: staff.staffType,
      employmentType: staff.employmentType, paymentType: staff.paymentType, rate: String(staff.rate),
      phone: staff.phone ?? '', designation: staff.designation ?? '', joinedOn: staff.joinedOn });
  }
  private openProfile(draft: ProfileDraft): void { this.profile.set(draft); this.profileBaseline.set(JSON.stringify(draft)); this.profileOpen.set(true); this.clearFeedback(); }
  setProfile(field: keyof ProfileDraft, value: string): void { if (!this.locked()) this.profile.update((draft) => ({ ...draft, [field]: value })); }
  discardProfile(): void { if (!this.locked()) { this.profileOpen.set(false); this.editingProfile.set(null); } }

  saveProfile(): void {
    if (!(this.access.can(this.editingProfile() ? 'employees.edit' : 'employees.create'))) return;
    if (this.locked() || this.paymentDirty() || this.correctionDirty()) return;
    const draft = this.profile();
    if (this.editingProfile()?.staffType === 'Teacher' && draft.staffType === 'OfficeStaff' && (this.assignmentCount() ?? 0) > 0) {
      this.showError('staff.assignments.clearBeforeOffice'); return;
    }
    if (!normalized(draft.staffNo) || draft.staffNo.trim().length > 32 || normalized(draft.fullName).length < 2 || normalized(draft.fullName).length > 256
      || !this.staffTypes.includes(draft.staffType) || !this.employmentTypes.includes(draft.employmentType) || !this.paymentTypes.includes(draft.paymentType)
      || !positiveMoney(draft.rate, 10000000) || draft.phone.trim().length > 32 || normalized(draft.designation).length > 100 || !validDate(draft.joinedOn) || draft.joinedOn > businessDate()) {
      this.showError('staff.error.profileInput'); return;
    }
    const request: StaffProfileRequest = { ...draft, staffNo: normalized(draft.staffNo).toUpperCase(), fullName: normalized(draft.fullName), rate: Number(draft.rate), phone: draft.phone.trim() || null, designation: normalized(draft.designation) || null };
    const editing = this.editingProfile(); this.savingProfile.set(true); ++this.staffVersion; this.staffLoading.set(false); this.clearFeedback();
    const operation = editing ? this.api.update(editing.id, { ...request, revision: editing.revision }) : this.api.create(request);
    operation.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (staff) => {
        this.savingProfile.set(false); this.profileOpen.set(false); this.editingProfile.set(null);
        if (staff.id === this.selectedStaffId() && this.staffDetail()) this.staffDetail.update((detail) => detail ? { ...detail, staff } : detail);
        else { this.selectedStaffId.set(staff.id); this.clearPayroll(); this.staffDetail.set({ staff, payrolls: [], year: this.historyYear }); this.loadStaffDetail(staff.id); }
        this.prepareAttempt = null; this.prepareUnits = staff.paymentType === 'FixedSalary' ? '1' : '';
        this.loadPayrollPreview();
        this.success.set(this.i18n.t('staff.success.profile')); this.loadStaff(1);
      },
      error: (error: unknown) => { this.savingProfile.set(false); this.error.set(this.apiError(error, 'staff.error.save')); },
    });
  }

  changeActive(): void {
    if (!(this.access.can('employees.status'))) return;
    const staff = this.staffDetail()?.staff;
    if (!staff || this.locked() || this.staffLoading() || !this.canLeaveDetail()) return;
    this.profileOpen.set(false); this.editingProfile.set(null);
    this.changingStatus.set(true); ++this.staffVersion; this.clearFeedback();
    this.api.setActive(staff.id, !staff.isActive, staff.revision).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (updated) => { this.changingStatus.set(false); this.staffDetail.update((detail) => detail ? { ...detail, staff: updated } : detail); this.loadPayrollPreview(); this.success.set(this.i18n.t('staff.success.status')); this.loadStaff(); },
      error: (error: unknown) => { this.changingStatus.set(false); this.error.set(this.apiError(error, 'staff.error.status')); },
    });
  }

  setPrepare(field: 'month' | 'units', value: string): void {
    if (this.locked() || this.staffLoading()) return;
    if (field === 'month') { this.prepareMonth = value; this.loadPayrollPreview(); }
    else if (!this.usesVerifiedClasses()) this.prepareUnits = value;
  }
  usesVerifiedClasses(): boolean {
    const staff = this.staffDetail()?.staff;
    return staff?.staffType === 'Teacher' && staff.paymentType === 'PerClass';
  }
  loadPayrollPreview(): void {
    if (!(this.access.can('payroll.view'))) return;
    const staff = this.staffDetail()?.staff; const month = this.prepareMonth; const version = ++this.previewVersion;
    this.payrollPreview.set(null); this.previewLoading.set(false); this.previewFailed.set(false);
    if (!staff || !this.usesVerifiedClasses() || !validMonth(month)) return;
    this.previewLoading.set(true);
    this.api.payrollPreview(staff.id, month).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (preview) => {
        if (version !== this.previewVersion || staff.id !== this.selectedStaffId() || month !== this.prepareMonth || !this.usesVerifiedClasses()) return;
        this.previewLoading.set(false);
        if (preview.teacherId !== staff.id || preview.month !== month) { this.previewFailed.set(true); return; }
        this.payrollPreview.set(preview);
      },
      error: (error: unknown) => { if (version !== this.previewVersion) return; this.previewLoading.set(false); this.previewFailed.set(true); this.error.set(this.apiError(error, 'staff.previewFailed')); },
    });
  }
  verifiedPayrollReady(): boolean {
    const preview = this.payrollPreview();
    return !!preview && preview.teacherId === this.selectedStaffId() && preview.month === this.prepareMonth && preview.canPrepare && !this.previewLoading() && !this.previewFailed();
  }
  prepareAmount(): number {
    const staff = this.staffDetail()?.staff; if (!staff) return 0;
    const units = staff.paymentType === 'FixedSalary' ? 1 : this.usesVerifiedClasses() ? (this.payrollPreview()?.verifiedClasses ?? 0) : Number(this.prepareUnits);
    return Number.isFinite(units) ? Math.round(staff.rate * units * 100) / 100 : 0;
  }
  preparePayroll(): void {
    if (!(this.access.can('payroll.create'))) return;
    const staff = this.staffDetail()?.staff;
    if (!staff || this.busy() || this.paymentUncertain() || this.staffLoading() || !this.canLeaveOtherDrafts()) return;
    if (!this.prepareUncertain()) {
      const attendanceBased = this.usesVerifiedClasses();
      if (attendanceBased && !this.verifiedPayrollReady()) { this.showError('staff.error.verifiedPayroll'); return; }
      const units = staff.paymentType === 'FixedSalary' ? 1 : attendanceBased ? 0 : Number(this.prepareUnits);
      if (!validMonth(this.prepareMonth) || this.prepareMonth > businessDate().slice(0, 7) || this.prepareMonth < staff.joinedOn.slice(0, 7)
        || (!staff.isActive && !!staff.deactivatedAt && this.prepareMonth > businessDate(new Date(staff.deactivatedAt)).slice(0, 7))
        || !Number.isInteger(units) || (!attendanceBased && units < 1) || units > 1000 || this.prepareAmount() > 10000000) { this.showError('staff.error.prepareInput'); return; }
      const payload = { month: this.prepareMonth, units }; const fingerprint = JSON.stringify(payload);
      if (!this.prepareAttempt || this.prepareAttempt.staffId !== staff.id || this.prepareAttempt.fingerprint !== fingerprint)
        this.prepareAttempt = { staffId: staff.id, fingerprint, request: { requestId: crypto.randomUUID(), ...payload } };
    }
    const attempt = this.prepareAttempt; if (!attempt || attempt.staffId !== staff.id) return;
    // A pristine profile editor holds an expected revision which preparation
    // changes. Close it before refreshing the canonical employee revision.
    this.profileOpen.set(false); this.editingProfile.set(null); this.correctionOpen.set(false);
    this.preparing.set(true); ++this.payrollVersion; this.payrollLoading.set(false); this.clearFeedback();
    this.api.prepare(attempt.staffId, attempt.request).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (detail) => {
        this.preparing.set(false); this.prepareUncertain.set(false); this.prepareAttempt = null;
        this.selectedPayrollId.set(detail.payroll.id); this.payrollDetail.set(detail); this.payrollFailed.set(false); this.resetPayment();
        this.historyYear = Number(detail.payroll.month.slice(0, 4));
        this.staffDetail.update((current) => current ? {
          ...current, year: this.historyYear,
          payrolls: [detail.payroll, ...(current.year === this.historyYear ? current.payrolls.filter((item) => item.id !== detail.payroll.id) : [])],
        } : current);
        this.loadStaffDetail(staff.id);
        this.success.set(this.i18n.t('staff.success.prepared'));
      },
      error: (error: unknown) => { this.preparing.set(false); this.prepareUncertain.set(isAmbiguous(error)); this.error.set(this.apiError(error, 'staff.error.prepare')); },
    });
  }

  selectPayroll(id: string): void {
    if (!(this.access.can('payroll.view'))) return;
    if (this.locked() || !this.canLeaveDetail() || (id === this.selectedPayrollId() && this.payrollDetail())) return;
    this.clearPayroll(); this.selectedPayrollId.set(id); this.clearFeedback(); this.loadPayroll(id);
  }
  refreshPayroll(): void { const id = this.selectedPayrollId(); if (id && !this.locked() && this.canLeaveDetail()) this.loadPayroll(id); }
  private loadPayroll(id: string): void {
    if (!(this.access.can('payroll.view'))) return;
    const version = ++this.payrollVersion; this.payrollLoading.set(true); this.payrollFailed.set(false);
    this.api.payroll(id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (detail) => { if (version !== this.payrollVersion || id !== this.selectedPayrollId()) return; this.payrollLoading.set(false); this.payrollDetail.set(detail); },
      error: (error: unknown) => { if (version !== this.payrollVersion || id !== this.selectedPayrollId()) return; this.payrollLoading.set(false); this.payrollFailed.set(true); this.error.set(this.apiError(error, 'staff.error.payroll')); },
    });
  }

  startCorrection(): void {
    if (!(this.access.can('payroll.edit'))) return;
    const payroll = this.payrollDetail()?.payroll;
    if (!payroll || payroll.paidAmount !== 0 || this.locked() || this.payrollLoading() || !this.canLeaveDetail()) return;
    const draft = { rate: String(payroll.rate), units: String(payroll.units), reason: '' };
    this.correction.set(draft); this.correctionBaseline.set(JSON.stringify(draft)); this.correctionOpen.set(true);
  }
  setCorrection(field: keyof CorrectionDraft, value: string): void { if (!this.locked() && !(field === 'units' && this.payrollDetail()?.payroll.isAttendanceBased)) this.correction.update((draft) => ({ ...draft, [field]: value })); }
  discardCorrection(): void { if (!this.locked()) this.correctionOpen.set(false); }
  saveCorrection(): void {
    if (!(this.access.can('payroll.edit'))) return;
    const payroll = this.payrollDetail()?.payroll; const draft = this.correction();
    if (!payroll || this.locked() || this.payrollLoading() || payroll.paidAmount !== 0 || this.profileDirty() || this.paymentDirty()) return;
    const units = payroll.paymentType === 'FixedSalary' ? 1 : payroll.isAttendanceBased ? payroll.units : Number(draft.units); const reason = normalized(draft.reason);
    if (!positiveMoney(draft.rate, 10000000) || !Number.isInteger(units) || units < 1 || units > 1000 || Number(draft.rate) * units > 10000000 || reason.length < 2 || reason.length > 500) { this.showError('staff.error.correctionInput'); return; }
    this.correcting.set(true); ++this.payrollVersion; this.clearFeedback();
    this.api.correct(payroll.id, { revision: payroll.revision, rate: Number(draft.rate), units, reason }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (detail) => { this.correcting.set(false); this.correctionOpen.set(false); this.acceptPayroll(detail); this.success.set(this.i18n.t('staff.success.corrected')); },
      error: (error: unknown) => { this.correcting.set(false); this.error.set(this.apiError(error, 'staff.error.correct')); },
    });
  }

  setPayment(field: keyof PaymentDraft, value: string): void {
    if (!this.locked() && !this.payrollLoading() && (this.payrollDetail()?.payroll.balance ?? 0) > 0) this.payment.update((draft) => ({ ...draft, [field]: value }));
  }
  discardPayment(): void { if (!this.locked()) this.resetPayment(); }
  payPayroll(): void {
    if (!(this.access.can('payroll.create'))) return;
    const payroll = this.payrollDetail()?.payroll;
    if (!payroll || this.busy() || this.prepareUncertain() || this.payrollLoading() || payroll.balance <= 0 || this.profileDirty() || this.correctionDirty() || this.assignmentDirty()) return;
    if (!this.paymentUncertain()) {
      const draft = this.payment();
      if (!positiveMoney(draft.amount, payroll.balance) || !validDate(draft.paidOn) || draft.paidOn > businessDate()
        || !this.methods.includes(draft.method) || draft.reference.trim().length > 100 || draft.notes.trim().length > 500) { this.showError('staff.error.paymentInput'); return; }
      const payload = { amount: Number(draft.amount), paidOn: draft.paidOn, method: draft.method, reference: draft.reference.trim() || null, notes: draft.notes.trim() || null };
      const fingerprint = JSON.stringify(payload);
      if (!this.paymentAttempt || this.paymentAttempt.payrollId !== payroll.id || this.paymentAttempt.fingerprint !== fingerprint)
        this.paymentAttempt = { payrollId: payroll.id, fingerprint, request: { requestId: crypto.randomUUID(), ...payload } };
    }
    const attempt = this.paymentAttempt; if (!attempt || attempt.payrollId !== payroll.id) return;
    this.paying.set(true); ++this.payrollVersion; this.clearFeedback();
    this.api.pay(attempt.payrollId, attempt.request).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (detail) => { this.paying.set(false); this.acceptPayroll(detail); this.resetPayment(); this.success.set(this.i18n.t('staff.success.payment')); },
      error: (error: unknown) => { this.paying.set(false); this.paymentUncertain.set(isAmbiguous(error)); this.error.set(this.apiError(error, 'staff.error.payment')); },
    });
  }
  private acceptPayroll(detail: PayrollDetail): void {
    this.payrollDetail.set(detail);
    this.staffDetail.update((current) => {
      if (!current || current.staff.id !== detail.payroll.staffId || current.year !== Number(detail.payroll.month.slice(0, 4))) return current;
      return { ...current, payrolls: [detail.payroll, ...current.payrolls.filter((item) => item.id !== detail.payroll.id)].sort((left, right) => right.month.localeCompare(left.month)) };
    });
  }

  canLeavePage(): boolean { return !this.busy() && this.canLeaveDetail(); }
  @HostListener('window:beforeunload', ['$event'])
  beforeUnload(event: BeforeUnloadEvent): void {
    if (this.locked() || this.profileDirty() || this.paymentDirty() || this.correctionDirty()) { event.preventDefault(); event.returnValue = ''; }
  }
  private canLeaveOtherDrafts(): boolean {
    if (this.profileDirty() || this.paymentDirty() || this.correctionDirty() || this.assignmentDirty()) { this.showError('staff.error.unsaved'); return false; }
    return true;
  }
  private canLeaveDetail(): boolean {
    if (this.prepareUncertain() || this.paymentUncertain()) { this.showError('staff.error.unconfirmed'); return false; }
    return this.canLeaveOtherDrafts();
  }
  private closeDrafts(): void { this.profileOpen.set(false); this.editingProfile.set(null); this.correctionOpen.set(false); this.prepareAttempt = null; }

  onTeachingEditStarted(): void {
    if (!this.profileDirty()) { this.profileOpen.set(false); this.editingProfile.set(null); }
    if (!this.correctionDirty()) this.correctionOpen.set(false);
  }

  onTeachingChanged(staff: StaffProfile): void {
    if (staff.id !== this.selectedStaffId()) return;
    this.staffDetail.update((current) => current && staff.revision >= current.staff.revision ? { ...current, staff } : current);
    this.onTeachingEditStarted();
    this.page.update((page) => page ? { ...page, items: page.items.map((item) => item.id === staff.id ? staff : item) } : page);
  }
  private clearPayroll(): void {
    ++this.payrollVersion; this.payrollDetail.set(null); this.selectedPayrollId.set(null); this.payrollLoading.set(false); this.payrollFailed.set(false); this.correctionOpen.set(false); this.resetPayment();
  }
  private resetPayment(): void { this.payment.set(emptyPayment()); this.paymentAttempt = null; this.paymentUncertain.set(false); }
  clearFeedback(): void { this.error.set(null); this.success.set(null); }
  private showError(key: string): void { this.error.set(this.i18n.t(key)); this.success.set(null); }
  private apiError(error: unknown, fallback: string): string {
    if (!(error instanceof HttpErrorResponse)) return this.i18n.t(fallback);
    const body = error.error; const validation = body?.errors && typeof body.errors === 'object' ? Object.values(body.errors).flat().find((value) => typeof value === 'string') : null;
    return this.i18n.errorMessage(typeof validation === 'string' ? validation : body?.detail, fallback);
  }
  label(value: string): string { return this.i18n.t('staff.value.' + value); }
  money(value: number): string { return new Intl.NumberFormat(this.i18n.locale(), { style: 'currency', currency: 'BDT', currencyDisplay: 'narrowSymbol', minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(value); }
  date(value: string): string { return this.i18n.formatDate(value + 'T12:00:00', { day: 'numeric', month: 'short', year: 'numeric' }); }
  month(value: string): string { return this.i18n.formatDate(value + '-15T12:00:00', { month: 'long', year: 'numeric' }); }

  printPayroll(payment?: PayrollPayment): void {
    if (!(this.access.can('payroll.view'))) return;
    const detail = this.payrollDetail();
    if (!detail || this.busy() || this.payrollLoading()) return;
    const saved = payment ? detail.payments.find((item) => item.id === payment.id) : null;
    if (payment && !saved) return;
    const popup = window.open('', '_blank', 'width=950,height=700'); if (!popup) { this.showError('staff.error.print'); return; }
    const e = escapeHtml; const t = (key: string) => e(this.i18n.t('staff.' + key)); const payroll = detail.payroll;
    const title = this.i18n.t(saved ? 'staff.voucher' : 'staff.payslip'); const payments = saved ? [saved] : detail.payments;
    const rows = payments.map((item) => `<tr><td>${e(item.voucherNo)}</td><td>${e(this.date(item.paidOn))}</td><td>${e(this.label(item.method))}</td><td>${e(item.reference || '—')}</td><td>${e(this.money(item.amount))}</td></tr>`).join('');
    const notes = saved?.notes ? `<p>${t('notes')}: ${e(saved.notes)}</p>` : '';
    const correction = payroll.adjustmentReason ? `<p>${t('adjustmentReason')}: ${e(payroll.adjustmentReason)}</p>` : '';
    popup.document.open();
    popup.document.write(`<!doctype html><html lang="${this.i18n.language()}"><head><meta charset="utf-8"><title>${e(title)}</title><style>@page{size:A4;margin:16mm}body{font:14px Arial,sans-serif;color:#203148;line-height:1.5}h1,h2{overflow-wrap:anywhere}table{width:100%;border-collapse:collapse;table-layout:fixed;margin:18px 0}th,td{border:1px solid #dce3ec;padding:9px;text-align:left;overflow-wrap:anywhere}th{background:#f4f6fa}.totals{display:flex;gap:25px;flex-wrap:wrap}button{padding:10px 18px;background:#6159e9;color:white;border:0;cursor:pointer}@media print{button{display:none}}</style></head><body><button onclick="window.print()">${t('print')}</button><h1>${e(this.i18n.t('app.name'))}</h1><h2>${e(title)} · ${e(this.month(payroll.month))}</h2>${saved ? `<p>${e(saved.voucherNo)}</p>` : ''}<p><strong>${e(payroll.staffName)}</strong> · ${e(payroll.staffNo)}<br>${e(this.label(payroll.staffType))} · ${e(this.label(payroll.employmentType))} · ${e(this.label(payroll.paymentType))}</p><table><thead><tr><th>${t('rate')}</th><th>${t('units')}</th><th>${t('earned')}</th></tr></thead><tbody><tr><td>${e(this.money(payroll.rate))}</td><td>${e(this.i18n.formatNumber(payroll.units))}</td><td>${e(this.money(payroll.amount))}</td></tr></tbody></table><div class="totals"><p>${t('paid')}: <strong>${e(this.money(payroll.paidAmount))}</strong></p><p>${t('balance')}: <strong>${e(this.money(payroll.balance))}</strong></p><p>${t('status')}: <strong>${e(this.label(payroll.status))}</strong></p></div>${payroll.paymentType === 'PerClass' ? `<p>${t(payroll.isAttendanceBased ? 'attendanceSource' : 'manualSource')}</p>` : ''}${correction}<h2>${t('payments')}</h2><table><thead><tr><th>${t('voucherNo')}</th><th>${t('paidOn')}</th><th>${t('method')}</th><th>${t('reference')}</th><th>${t('amount')}</th></tr></thead><tbody>${rows || `<tr><td colspan="5">${t('noPayments')}</td></tr>`}</tbody></table>${notes}<p>${t('savedRecord')}</p></body></html>`);
    popup.document.close(); popup.focus();
  }
}

function businessDate(date = new Date()): string { return new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Dhaka', year: 'numeric', month: '2-digit', day: '2-digit' }).format(date); }
function emptyProfile(): ProfileDraft { return { staffNo: '', fullName: '', staffType: 'Teacher', employmentType: 'FullTime', paymentType: 'FixedSalary', rate: '', phone: '', designation: '', joinedOn: businessDate() }; }
function emptyPayment(): PaymentDraft { return { amount: '', paidOn: businessDate(), method: 'Cash', reference: '', notes: '' }; }
function normalized(value: string): string { return value.trim().replace(/\s+/g, ' '); }
function positiveMoney(value: string, max: number): boolean { return /^\d+(?:\.\d{1,2})?$/.test(value.trim()) && Number.isFinite(Number(value)) && Number(value) > 0 && Number(value) <= max; }
function validMonth(value: string): boolean { return /^\d{4}-(0[1-9]|1[0-2])$/.test(value) && value >= '2000-01' && value <= '2100-12'; }
function validDate(value: string): boolean {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value) || value < '2000-01-01' || value > '2100-12-31') return false;
  const date = new Date(value + 'T12:00:00Z'); return !Number.isNaN(date.getTime()) && date.toISOString().slice(0, 10) === value;
}
function isAmbiguous(error: unknown): boolean { return !(error instanceof HttpErrorResponse) || ![400, 401, 403, 404, 409, 422].includes(error.status); }
function escapeHtml(value: string): string { return value.replace(/[&<>"']/g, (character) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[character]!); }
