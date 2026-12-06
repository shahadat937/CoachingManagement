import { AccessFacade } from '../../../core/access/access.facade';
import { createAccessStub } from '../../../core/access/access.testing';
import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import { LedgerApi } from '../data/ledger.api';
import { LedgerHead } from '../data/ledger.models';
import { ExpenseHeadsPageComponent } from './expense-heads-page.component';

describe('Expense head management', () => {
  let fixture: ComponentFixture<ExpenseHeadsPageComponent>;
  let component: ExpenseHeadsPageComponent;
  let api: jasmine.SpyObj<LedgerApi>;
  const manual: LedgerHead = { id: 'rent', name: 'Rent', kind: 'Expense', code: 'Custom', isSystem: false, isActive: true, revision: 4 };
  const automatic: LedgerHead = { id: 'salary', name: 'Teacher salary', kind: 'Expense', code: 'TeacherSalary', isSystem: true, isActive: true, revision: 0 };
  beforeEach(async () => {
    api = jasmine.createSpyObj<LedgerApi>('LedgerApi', ['heads', 'addHead', 'updateHead']);
    api.heads.and.returnValue(of([manual, automatic])); api.addHead.and.returnValue(of(manual)); api.updateHead.and.returnValue(of(manual));
    await TestBed.configureTestingModule({ imports: [ExpenseHeadsPageComponent], providers: [{ provide: AccessFacade, useValue: createAccessStub() }, provideRouter([]), { provide: LedgerApi, useValue: api }] }).compileComponents();
    TestBed.inject(I18nService).setLanguage('en');
    fixture = TestBed.createComponent(ExpenseHeadsPageComponent); component = fixture.componentInstance; fixture.detectChanges();
  });
  it('keeps automatic payment heads read-only', () => {
    component.edit(automatic); expect(component.editing()).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Automatic head');
  });
  it('freezes and retries an ambiguous create request using its original key and name', () => {
    component.setName('Electricity'); api.addHead.and.returnValue(throwError(() => new HttpErrorResponse({ status: 0 })));
    component.save(); const request = api.addHead.calls.mostRecent().args[0];
    component.setName('Changed'); component.discard(); component.edit(manual);
    expect(component.uncertain()).toBeTrue(); expect(component.draftName()).toBe('Electricity'); expect(component.canLeavePage()).toBeFalse();
    api.addHead.and.returnValue(of({ ...manual, name: 'Electricity' })); component.save();
    expect(api.addHead.calls.mostRecent().args[0]).toEqual(request); expect(component.uncertain()).toBeFalse();
  });
  it('updates a custom head with the selected revision and activation state', () => {
    component.edit(manual); component.setName('Office rent'); component.setActive(false); component.save();
    expect(api.updateHead).toHaveBeenCalledWith('rent', { revision: 4, name: 'Office rent', isActive: false });
  });
});
