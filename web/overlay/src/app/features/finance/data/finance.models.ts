export type InvoiceStatus = 'Unpaid' | 'Partial' | 'Paid' | 'Overdue' | 'Cancelled';
export type PaymentMethod = 'Cash' | 'bKash' | 'Nagad' | 'Bank';

export interface FinanceStudent {
  id: string;
  studentNo: string;
  fullName: string;
  classLevel: number;
  batchId: string | null;
  batchName: string | null;
}

export interface FeeInvoice {
  id: string;
  invoiceNo: string;
  studentId: string;
  studentNo: string;
  studentName: string;
  classLevel: number;
  batchId: string | null;
  batchName: string | null;
  title: string;
  amount: number;
  paidAmount: number;
  balance: number;
  dueDate: string;
  status: InvoiceStatus;
  createdAt: string;
  isCancelled: boolean;
  cancelReason: string | null;
}

export interface FinanceSummary {
  invoiceCount: number;
  totalAmount: number;
  paidAmount: number;
  outstandingAmount: number;
  overdueAmount: number;
}

export interface InvoicePage {
  items: FeeInvoice[];
  totalCount: number;
  page: number;
  pageSize: number;
  totalPages: number;
  summary: FinanceSummary;
}

export interface FeePayment {
  id: string;
  requestId: string;
  receiptNo: string;
  amount: number;
  paidOn: string;
  method: PaymentMethod;
  reference: string | null;
  notes: string | null;
  createdAt: string;
}

export interface InvoiceDetail { invoice: FeeInvoice; payments: FeePayment[]; }
export interface CreateInvoiceRequest { studentId: string; title: string; amount: number; dueDate: string; }
export interface RecordPaymentRequest {
  requestId: string;
  amount: number;
  paidOn: string;
  method: PaymentMethod;
  reference: string | null;
  notes: string | null;
}
