export type LedgerMethod = 'Cash' | 'Bank' | 'bKash' | 'Nagad';
export type LedgerHeadCode = 'StudentPayments' | 'TeacherSalary' | 'OfficeStaffSalary' | 'Custom';
export interface LedgerHead { id: string; name: string; kind: 'Income' | 'Expense'; code: LedgerHeadCode; isSystem: boolean; isActive: boolean; revision: number; }
export interface CreateHeadRequest { requestId: string; name: string; }
export interface UpdateHeadRequest { revision: number; name: string; isActive: boolean; }
export interface Expense { id: string; requestId: string; voucherNo: string; headId: string; headName: string; amount: number; paidOn: string; method: LedgerMethod; payee: string; description: string; reference: string | null; notes: string | null; createdAt: string; createdByName: string; isVoided: boolean; voidReason: string | null; voidedAt: string | null; voidedByName: string | null; revision: number; }
export interface ExpenseFilter { from: string; to: string; headId?: string; includeVoided?: boolean; }
export interface ExpensePage { items: Expense[]; totalCount: number; page: number; pageSize: number; totalPages: number; totalAmount: number; }
export interface CreateExpenseRequest { requestId: string; headId: string; amount: number; paidOn: string; method: LedgerMethod; payee: string; description: string; reference: string | null; notes: string | null; }
export interface LedgerOpening { id: string; requestId: string; revision: number; asOf: string; cash: number; bank: number; bKash: number; nagad: number; reason: string; createdAt: string; createdByName: string; }
export interface OpeningState { current: LedgerOpening | null; history: LedgerOpening[]; }
export interface SaveOpeningRequest { requestId: string; revision: number; asOf: string; cash: number; bank: number; bKash: number; nagad: number; reason: string; }
export interface LedgerFilter { from: string; to: string; headId?: string; method?: LedgerMethod; expectedVersion?: string; }
export interface LedgerRow { id: string; source: 'StudentPayment' | 'SalaryPayment' | 'Expense'; sourceId: string; date: string; createdAt: string; voucherNo: string; headId: string; headName: string; headCode: LedgerHeadCode; description: string; party: string; method: LedgerMethod; income: number; expense: number; balance: number | null; }
export interface HeadTotal { headId: string; headName: string; headCode: LedgerHeadCode; income: number; expense: number; }
export interface MethodTotal { method: LedgerMethod; income: number; expense: number; }
export interface LedgerReport { from: string; to: string; headId: string | null; method: LedgerMethod | null; openingConfigured: boolean; openingAsOf: string | null; openingBalance: number | null; totalIncome: number; totalExpense: number; netMovement: number; closingBalance: number | null; items: LedgerRow[]; totalCount: number; page: number; pageSize: number; totalPages: number; headTotals: HeadTotal[]; methodTotals: MethodTotal[]; legacyStudentCollections: number; legacySalaryPayouts: number; version: string; }
