import { GlobalSearchItem, searchTarget } from './global-search.models';

describe('Global search navigation', () => {
  const id = 'f55e3f98-b0b8-4ce2-a398-b5786a42bc89';
  const item = (type: GlobalSearchItem['type'], extra: Partial<GlobalSearchItem> = {}): GlobalSearchItem => ({ id, type, title: 'Result', subtitle: null, ...extra });
  it('maps known record types to client-owned selection routes', () => {
    expect(searchTarget(item('student'))).toEqual({ commands: ['/students'], queryParams: { studentId: id } });
    expect(searchTarget(item('employee'))).toEqual({ commands: ['/staff'], queryParams: { staffId: id } });
    expect(searchTarget(item('invoice'))).toEqual({ commands: ['/finance'], queryParams: { invoiceId: id } });
    expect(searchTarget(item('exam'))).toEqual({ commands: ['/exams'], queryParams: { examId: id } });
    expect(searchTarget(item('user'))).toEqual({ commands: ['/users'], queryParams: { userId: id } });
    expect(searchTarget(item('own-student'))).toEqual({ commands: ['/portal'] });
  });
  it('requires class identity when selecting a batch or subject', () => {
    expect(searchTarget(item('batch'))).toBeNull();
    expect(searchTarget(item('subject', { classLevel: -1 }))).toBeNull();
    expect(searchTarget(item('batch', { classLevel: 101 }))).toEqual({ commands: ['/academic'], queryParams: { classLevel: 101, batchId: id } });
    expect(searchTarget(item('class', { id: '101' }))).toEqual({ commands: ['/academic'], queryParams: { classLevel: 101 } });
  });
  it('rejects malformed, empty, and arbitrary navigation identifiers', () => {
    expect(searchTarget(item('student', { id: 'javascript:alert(1)' }))).toBeNull();
    expect(searchTarget(item('user', { id: '00000000-0000-0000-0000-000000000000' }))).toBeNull();
    expect(searchTarget(item('class', { id: '1/../../users' }))).toBeNull();
    expect(searchTarget(item('unrecognized' as GlobalSearchItem['type']))).toBeNull();
  });
});
