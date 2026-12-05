import { OrgChart, OrgPosition, OrgStaffReference } from './data/organogram.models';
import { canonicalPositions, orgPrintDocument, validatePositions } from './organogram.helpers';

describe('Organogram draft and printing rules', () => {
  const id = (number: number) => 'd1ec0000-0000-4000-8000-' + String(number).padStart(12, '0');
  const person: OrgStaffReference = { id: id(90), staffNo: 'DEMO-TCH-0001', fullName: 'Demo Teacher', staffType: 'Teacher', designation: null, isActive: true };
  const inactive: OrgStaffReference = { ...person, id: id(91), fullName: 'Former Teacher', isActive: false };
  const labels = { title: 'Organization chart', vacant: 'Vacant', inactive: 'Inactive staff', print: 'Print hierarchy', updated: 'Updated' };

  function position(number: number, changes: Partial<OrgPosition> = {}): OrgPosition {
    return { id: id(number), title: 'Position ' + number, department: null, parentId: null, staffId: null, sortOrder: number, isActive: true, notes: null, ...changes };
  }

  function chart(positions: OrgPosition[], staff: OrgStaffReference[] = [person]): OrgChart {
    return { revision: 1, positions, staff, lastUpdatedAt: null, lastUpdatedByName: null, canManage: true };
  }

  function chain(length: number): OrgPosition[] {
    return Array.from({ length }, (_, index) => position(index + 1, { parentId: index ? id(index) : null }));
  }

  it('rejects self-reporting and circular reporting relationships', () => {
    expect(validatePositions([position(1, { parentId: id(1) })], [], [])).toBe('organogram.error.cycle');
    expect(validatePositions([position(1, { parentId: id(2) }), position(2, { parentId: id(1) })], [], []))
      .toBe('organogram.error.cycle');
  });

  it('allows twelve reporting levels and rejects a thirteenth level', () => {
    expect(validatePositions(chain(12), [], [])).toBeNull();
    expect(validatePositions(chain(13), [], [])).toBe('organogram.error.depth');
  });

  it('rejects an active child beneath an archived parent while retaining archived branches', () => {
    const parent = position(1, { isActive: false });
    const child = position(2, { parentId: parent.id });
    expect(validatePositions([parent, child], [], [])).toBe('organogram.error.parent');
    expect(validatePositions([parent, { ...child, isActive: false }], [], [])).toBeNull();
  });

  it('retains an existing inactive assignment but rejects assigning an inactive person to a new position', () => {
    const saved = position(1, { staffId: inactive.id });
    expect(validatePositions([{ ...saved, title: 'Revised position title' }], [inactive], [saved])).toBeNull();
    expect(validatePositions([position(2, { staffId: inactive.id })], [inactive], [])).toBe('organogram.error.staff');
    expect(validatePositions([{ ...saved, staffId: id(92) }], [inactive], [saved])).toBe('organogram.error.staff');
  });

  it('requires saved positions to remain in the draft and permits archiving them', () => {
    const saved = [position(1), position(2)];
    expect(validatePositions([saved[0]], [], saved)).toBe('organogram.error.removal');
    expect(validatePositions([saved[0], { ...saved[1], isActive: false }], [], saved)).toBeNull();
  });

  it('rejects duplicate position identifiers and missing parents', () => {
    expect(validatePositions([position(1), position(1, { title: 'Different position' })], [], []))
      .toBe('organogram.error.position');
    expect(validatePositions([position(1, { parentId: id(99) })], [], []))
      .toBe('organogram.error.parent');
  });

  it('enforces the maximum chart size before rendering or saving', () => {
    expect(validatePositions(Array.from({ length: 500 }, (_, index) => position(index + 1)), [], [])).toBeNull();
    expect(validatePositions(Array.from({ length: 501 }, (_, index) => position(index + 1)), [], []))
      .toBe('organogram.error.limit');
  });

  it('compares draft content independently of array order and harmless surrounding whitespace', () => {
    const first = position(1, { title: '  Academic   coordinator  ', department: ' Academic ', notes: ' Primary   contact ' });
    const second = position(2);
    expect(canonicalPositions([first, second])).toBe(canonicalPositions([second, { ...first, title: 'Academic coordinator', department: 'Academic', notes: 'Primary contact' }]));
    expect(canonicalPositions([first])).not.toBe(canonicalPositions([{ ...first, sortOrder: first.sortOrder + 1 }]));
  });

  it('escapes organization, position, department, person and translated label text in printable output', () => {
    const name = 'Care <Academy> & "Partners"';
    const unsafePerson = { ...person, fullName: '<img src=x onerror=alert(1)>', staffNo: 'ST<&>01' };
    const node = position(1, { title: '<script>alert(1)</script>', department: '<b>Academic</b>', staffId: person.id });
    const html = orgPrintDocument(chart([node], [unsafePerson]), name, 'en', { ...labels, title: '<svg onload=alert(1)>', print: '<img src=x>' });
    const document = new DOMParser().parseFromString(html, 'text/html');
    expect(document.querySelectorAll('script, img, svg, b').length).toBe(0);
    expect(document.querySelector('h1')?.textContent).toBe(name);
    expect(document.querySelector('.node strong')?.textContent).toBe(node.title);
    expect(document.querySelector('.node')?.textContent).toContain(unsafePerson.fullName);
    expect(document.querySelector('.node')?.textContent).toContain(node.department!);
    expect(document.querySelector('button')?.textContent).toBe('<img src=x>');
  });

  it('prints every active reporting level, including vacant and inactive assignments, and omits archived positions', () => {
    const positions = chain(12);
    positions[0].staffId = inactive.id;
    const html = orgPrintDocument(chart([...positions, position(20, { title: 'Archived position', isActive: false })], [inactive]), 'Care Academy', 'en', labels);
    const document = new DOMParser().parseFromString(html, 'text/html');
    expect(document.querySelectorAll('.node').length).toBe(12);
    expect(document.body.textContent).toContain('Position 12');
    expect(document.body.textContent).toContain('Inactive staff');
    expect(document.body.textContent).toContain('Vacant');
    expect(document.body.textContent).not.toContain('Archived position');
  });
});
