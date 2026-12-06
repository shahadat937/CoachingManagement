import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { StudentPortalApi } from './student-portal.api';

describe('Private Student portal API', () => {
  let api: StudentPortalApi; let http: HttpTestingController;
  beforeEach(() => { TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] }); api = TestBed.inject(StudentPortalApi); http = TestBed.inject(HttpTestingController); });
  afterEach(() => http.verify());

  it('derives profile ownership from the session and never sends a student target ID', () => {
    api.profile().subscribe(); const profile = http.expectOne('/api/students/me'); expect(profile.request.method).toBe('GET'); profile.flush({});
    api.photo().subscribe(); const photo = http.expectOne('/api/students/me/photo'); expect(photo.request.responseType).toBe('blob'); photo.flush(new Blob());
    api.attendance('2026-12').subscribe(); const attendance = http.expectOne('/api/attendance/me?month=2026-12');
    expect(attendance.request.params.keys()).toEqual(['month']); attendance.flush({});
  });

  it('uses only owner-scoped exam and fee endpoints with bounded display filters', () => {
    api.results(2026, 2, 10).subscribe(); const results = http.expectOne('/api/exams/me?year=2026&page=2&pageSize=10');
    expect(results.request.params.has('studentId')).toBeFalse(); results.flush({});
    api.invoices('Paid', 2, 10).subscribe(); const invoices = http.expectOne('/api/fee-invoices/me?page=2&pageSize=10&status=Paid');
    expect(invoices.request.params.has('studentId')).toBeFalse(); invoices.flush({});
    api.invoice('invoice/with space').subscribe(); const detail = http.expectOne('/api/fee-invoices/me/invoice%2Fwith%20space'); expect(detail.request.method).toBe('GET'); detail.flush({});
  });
});
