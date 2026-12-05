import { HttpErrorResponse } from '@angular/common/http';

export type DateMode = 'day' | 'month' | 'year' | 'custom';
export function dhakaToday(now = new Date()): string {
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Dhaka', year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(now);
  const part = (type: Intl.DateTimeFormatPartTypes) => parts.find((item) => item.type === type)!.value;
  return `${part('year')}-${part('month')}-${part('day')}`;
}
export function validDate(value: string): boolean {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value) || value < '2000-01-01' || value > '2100-12-31') return false;
  const date = new Date(value + 'T00:00:00Z');
  return !Number.isNaN(date.getTime()) && date.toISOString().slice(0, 10) === value;
}
export function dateRange(mode: DateMode, value: string, customFrom = '', customTo = ''): { from: string; to: string } | null {
  let from = customFrom, to = customTo;
  if (mode === 'day') from = to = value;
  if (mode === 'month') {
    if (!/^\d{4}-\d{2}$/.test(value) || !validDate(value + '-01')) return null;
    from = value + '-01'; to = value + '-' + new Date(Date.UTC(Number(value.slice(0, 4)), Number(value.slice(5, 7)), 0)).getUTCDate();
  }
  if (mode === 'year') { if (!/^\d{4}$/.test(value)) return null; from = value + '-01-01'; to = value + '-12-31'; }
  return validDate(from) && validDate(to) && from <= to && (Date.parse(to + 'T00:00:00Z') - Date.parse(from + 'T00:00:00Z')) / 86_400_000 <= 3660 ? { from, to } : null;
}
export function parseMoney(text: string, signed = false, maximum = 10_000_000): number | null {
  if (!(signed ? /^-?\d+(\.\d{1,2})?$/ : /^\d+(\.\d{1,2})?$/).test(text.trim())) return null;
  const amount = Number(text.trim());
  return Number.isFinite(amount) && Math.abs(amount) <= maximum && (signed || amount > 0) ? amount : null;
}
export function isAmbiguous(error: unknown): boolean {
  return !(error instanceof HttpErrorResponse) || ![400, 401, 403, 404, 409, 422].includes(error.status);
}
export function problemMessage(error: unknown): string | null {
  if (!(error instanceof HttpErrorResponse) || typeof error.error !== 'object' || !error.error) return null;
  if (error.error.errors && typeof error.error.errors === 'object') {
    const messages = Object.values(error.error.errors).flat().filter((item): item is string => typeof item === 'string');
    if (messages.length) return messages.join(' ');
  }
  return typeof error.error.detail === 'string' ? error.error.detail : null;
}
export function escapeHtml(value: unknown): string { return String(value ?? '').replace(/[&<>"']/g, (char) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[char]!); }
export function csvCell(value: unknown): string {
  let text = String(value ?? '');
  if (typeof value !== 'number' && (/^[\s\u0000-\u001f]*[=+\-@]/.test(text) || /^[\t\r\n]/.test(text))) text = "'" + text;
  return '"' + text.replace(/"/g, '""') + '"';
}
export function downloadCsv(filename: string, rows: unknown[][]): void {
  const blob = new Blob(['\uFEFF' + rows.map((row) => row.map(csvCell).join(',')).join('\r\n')], { type: 'text/csv;charset=utf-8' });
  const url = URL.createObjectURL(blob); const link = document.createElement('a');
  link.href = url; link.download = filename; document.body.appendChild(link); link.click(); link.remove(); setTimeout(() => URL.revokeObjectURL(url), 1000);
}
export function printHtml(title: string, body: string): boolean {
  const popup = window.open('', '_blank', 'width=1050,height=780');
  if (!popup) return false;
  popup.document.write(printDocument(title, body)); popup.document.close(); popup.focus(); popup.print(); return true;
}
export function printDocument(title: string, body: string): string {
  return '<!doctype html><html><head><meta charset="utf-8"><title>' + escapeHtml(title) + '</title><style>@page{size:A4 landscape;margin:12mm}body{font:12px Arial,sans-serif;color:#172b44}h1{font-size:21px}h2{font-size:15px}table{border-collapse:collapse;width:100%;margin:16px 0}td,th{border:1px solid #ccd3dc;padding:7px;text-align:left;overflow-wrap:anywhere}th{background:#eef2f8}.number{text-align:right;white-space:nowrap}.hint{color:#536276}tr{break-inside:avoid}thead{display:table-header-group}</style></head><body>' + body + '</body></html>';
}
