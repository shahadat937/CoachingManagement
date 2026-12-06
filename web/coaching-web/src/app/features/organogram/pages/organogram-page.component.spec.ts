import { AccessFacade } from '../../../core/access/access.facade';
import { createAccessStub } from '../../../core/access/access.testing';
import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Subject, of } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import { OrganogramApi } from '../data/organogram.api';
import { OrgChart, OrgPosition, OrgStaffReference } from '../data/organogram.models';
import { OrganogramPageComponent } from './organogram-page.component';

describe('Organization organogram workflow', () => {
  let api: jasmine.SpyObj<OrganogramApi>;
  let fixture: ComponentFixture<OrganogramPageComponent>;
  let component: OrganogramPageComponent;
  const id = (number: number) => 'ce000000-0000-4000-8000-' + String(number).padStart(12, '0');
  const staff: OrgStaffReference[] = [
    { id: id(90), staffNo: 'DEMO-TCH-0001', fullName: 'Amina Rahman', staffType: 'Teacher', designation: 'Teacher', isActive: true },
    { id: id(91), staffNo: 'OLD-OFF-001', fullName: 'Former Officer', staffType: 'OfficeStaff', designation: null, isActive: false },
  ];
  function position(number: number, title: string, parentId: string | null, extra: Partial<OrgPosition> = {}): OrgPosition {
    return { id: id(number), title, department: null, parentId, staffId: null, sortOrder: number, isActive: true, notes: null, ...extra };
  }
  function chart(overrides: Partial<OrgChart> = {}): OrgChart {
    return {
      revision: 4, canManage: true, lastUpdatedAt: '2026-12-05T03:00:00Z', lastUpdatedByName: 'Administrator', staff,
      positions: [position(1, 'Director', null), position(2, 'Academic coordinator', id(1)),
        position(3, 'Teacher', id(2), { staffId: id(90) }), position(4, 'Office administrator', id(1)),
        position(5, 'Previous office position', id(1), { staffId: id(91), isActive: false })],
      ...overrides,
    };
  }
  beforeEach(async () => {
    localStorage.removeItem('coaching-hub.language');
    api = jasmine.createSpyObj<OrganogramApi>('OrganogramApi', ['get', 'save']);
    api.get.and.returnValue(of(chart()));
    api.save.and.callFake((request) => of(chart({ revision: request.revision + 1, positions: request.positions })));
    await TestBed.configureTestingModule({ imports: [OrganogramPageComponent], providers: [{ provide: AccessFacade, useValue: createAccessStub() }, { provide: OrganogramApi, useValue: api }] }).compileComponents();
    TestBed.inject(I18nService).setLanguage('en');
  });
  afterEach(() => localStorage.removeItem('coaching-hub.language'));
  function create(): void { fixture = TestBed.createComponent(OrganogramPageComponent); component = fixture.componentInstance; fixture.detectChanges(); }

  it('shows people and vacant positions while keeping archived positions in the editor draft', () => {
    create();
    expect(component.activePositions().length).toBe(4);
    expect(component.uniquePeople()).toBe(1);
    expect(component.vacancies()).toBe(3);
    expect(component.positions().length).toBe(5);
    expect(fixture.nativeElement.querySelectorAll('.org-card').length).toBe(4);
    expect(component.hasChanges()).toBeFalse();
  });

  it('gives teachers a read-only chart without editor, template or save controls', () => {
    api.get.and.returnValue(of(chart({ canManage: false })));
    create();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('.workspace')).toBeNull();
    expect(root.textContent).not.toContain('Save all changes');
    component.useTemplate(); component.setDraft('title', 'Unauthorized title'); component.saveAll();
    expect(component.positions().length).toBe(5);
    expect(component.draft().title).toBe('');
    expect(api.save).not.toHaveBeenCalled();
    expect(component.canPrint()).toBeTrue();
  });

  it('keeps the starting template unsaved until the user explicitly saves the whole chart', () => {
    api.get.and.returnValue(of(chart({ revision: 0, positions: [] })));
    create(); component.useTemplate(); fixture.detectChanges();
    expect(component.positions().length).toBe(7);
    expect(component.vacancies()).toBe(7);
    expect(component.hasDraft()).toBeTrue();
    expect(api.save).not.toHaveBeenCalled();
    expect(component.canPrint()).toBeFalse();
    component.saveAll();
    expect(api.save.calls.mostRecent().args[0].positions.length).toBe(7);
    expect(component.chart()!.revision).toBe(1);
    expect(component.hasChanges()).toBeFalse();
  });

  it('excludes self and descendant parent choices and rejects a forged cycle before saving', () => {
    create(); component.editPosition(component.positions()[1]);
    expect(component.parentChoices().map((item) => item.id)).not.toContain(id(2));
    expect(component.parentChoices().map((item) => item.id)).not.toContain(id(3));
    expect(component.parentChoices().map((item) => item.id)).toContain(id(1));
    component.setDraft('parentId', id(3));
    expect(component.applyPosition()).toBeFalse();
    expect(component.error()).toContain('descendants');
    expect(api.save).not.toHaveBeenCalled();
  });

  it('requires active children to be reassigned before archiving a parent and preserves saved archived IDs', () => {
    create(); component.setPositionActive(component.positions()[1], false);
    expect(component.positions()[1].isActive).toBeTrue();
    expect(component.hasDraft()).toBeFalse();
    component.setPositionActive(component.positions()[2], false); component.saveAll();
    const request = api.save.calls.mostRecent().args[0];
    expect(request.positions.length).toBe(5);
    expect(request.positions.find((item) => item.id === id(3))!.isActive).toBeFalse();
    expect(request.positions.some((item) => item.id === id(5))).toBeTrue();
  });

  it('includes a pending position edit in the one-click Save all request', () => {
    create(); component.editPosition(component.positions()[2]); component.setDraft('title', 'Senior subject teacher');
    expect(component.hasDraft()).toBeFalse(); expect(component.formDirty()).toBeTrue();
    component.saveAll();
    const request = api.save.calls.mostRecent().args[0];
    expect(request.revision).toBe(4);
    expect(request.positions.find((item) => item.id === id(3))!.title).toBe('Senior subject teacher');
    expect(component.hasChanges()).toBeFalse();
  });

  it('freezes the exact request on an ambiguous save and blocks edits, refresh, printing and leaving until retry resolves', () => {
    const pending = new Subject<OrgChart>();
    api.save.and.returnValues(pending.asObservable(), of(chart({ revision: 5, positions: [
      ...chart().positions.slice(0, 2), { ...chart().positions[2], title: 'Updated teacher' }, ...chart().positions.slice(3),
    ] })));
    create(); component.editPosition(component.positions()[2]); component.setDraft('title', 'Updated teacher'); component.saveAll();
    const original = JSON.stringify(api.save.calls.first().args[0]);
    pending.error(new HttpErrorResponse({ status: 0 }));
    expect(component.uncertain()).toBeTrue();
    component.setDraft('title', 'Do not send this'); component.loadChart(); component.discardAll();
    expect(api.get.calls.count()).toBe(1);
    expect(component.canLeavePage()).toBeFalse(); expect(component.canPrint()).toBeFalse();
    component.saveAll();
    expect(JSON.stringify(api.save.calls.mostRecent().args[0])).toBe(original);
    expect(component.uncertain()).toBeFalse(); expect(component.hasChanges()).toBeFalse();
    expect(component.chart()!.revision).toBe(5);
  });

  it('expands matching ancestors while search preserves the complete chart', () => {
    create(); component.collapseAll();
    expect(component.isCollapsed(id(1))).toBeTrue(); expect(component.isCollapsed(id(2))).toBeTrue();
    component.setQuery('Amina'); fixture.detectChanges();
    expect(component.matchingIds().has(id(3))).toBeTrue();
    expect(component.isCollapsed(id(1))).toBeFalse(); expect(component.isCollapsed(id(2))).toBeFalse();
    expect(component.activePositions().length).toBe(4);
    expect(fixture.nativeElement.querySelectorAll('.org-card').length).toBe(4);
  });

  it('ignores an earlier load response after a newer refresh has completed', () => {
    const first = new Subject<OrgChart>(), second = new Subject<OrgChart>();
    api.get.and.returnValues(first.asObservable(), second.asObservable());
    create(); component.loadChart();
    second.next(chart({ revision: 8 })); first.next(chart({ revision: 4 }));
    expect(component.chart()!.revision).toBe(8);
    expect(component.loading()).toBeFalse();
  });
});
