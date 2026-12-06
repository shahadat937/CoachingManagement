export type SearchType = 'student' | 'employee' | 'invoice' | 'class' | 'batch' | 'subject' | 'exam' | 'user' | 'own-student';
export interface GlobalSearchItem { id: string; type: SearchType; title: string; subtitle: string | null; classLevel?: number | null; }
export interface GlobalSearchGroup { key: string; items: GlobalSearchItem[]; }
export interface GlobalSearchResponse { query: string; groups: GlobalSearchGroup[]; unavailableSources: string[]; }
export interface SearchTarget { commands: string[]; queryParams?: Record<string, string | number>; }

const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const validId = (id: string) => uuid.test(id) && id !== '00000000-0000-0000-0000-000000000000';
const validLevel = (level: unknown): level is number => typeof level === 'number' && Number.isSafeInteger(level) && level > 0 && level <= 2147483647;

/** Routes are owned by the client; a search response never supplies a navigation URL. */
export function searchTarget(item: GlobalSearchItem): SearchTarget | null {
  if (item.type === 'class') {
    const level = item.classLevel ?? Number(item.id);
    return validLevel(level) ? { commands: ['/academic'], queryParams: { classLevel: level } } : null;
  }
  if (!validId(item.id)) return null;
  switch (item.type) {
    case 'student': return { commands: ['/students'], queryParams: { studentId: item.id } };
    case 'employee': return { commands: ['/staff'], queryParams: { staffId: item.id } };
    case 'invoice': return { commands: ['/finance'], queryParams: { invoiceId: item.id } };
    case 'exam': return { commands: ['/exams'], queryParams: { examId: item.id } };
    case 'user': return { commands: ['/users'], queryParams: { userId: item.id } };
    case 'own-student': return { commands: ['/portal'] };
    case 'batch': return validLevel(item.classLevel) ? { commands: ['/academic'], queryParams: { classLevel: item.classLevel, batchId: item.id } } : null;
    case 'subject': return validLevel(item.classLevel) ? { commands: ['/academic'], queryParams: { classLevel: item.classLevel, subjectId: item.id } } : null;
    default: return null;
  }
}
