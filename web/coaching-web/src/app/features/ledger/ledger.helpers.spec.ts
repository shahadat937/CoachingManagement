import { HttpErrorResponse } from '@angular/common/http';
import { csvCell, dateRange, dhakaToday, escapeHtml, isAmbiguous, parseMoney, validDate } from './ledger.helpers';

describe('Ledger dates, amounts and export safety', () => {
  it('uses the Dhaka business date across UTC month and year boundaries', () => {
    expect(dhakaToday(new Date('2026-12-31T20:00:00Z'))).toBe('2027-01-01');
    expect(dhakaToday(new Date('2026-12-01T17:59:59Z'))).toBe('2026-12-01');
  });
  it('creates leap-year monthly and yearly ranges without accepting invalid dates', () => {
    expect(dateRange('month', '2024-02')).toEqual({ from: '2024-02-01', to: '2024-02-29' });
    expect(dateRange('year', '2026')).toEqual({ from: '2026-01-01', to: '2026-12-31' });
    expect(dateRange('day', '2026-02-30')).toBeNull();
    expect(validDate('2026-99-01')).toBeFalse();
    expect(dateRange('custom', '', '2026-12-02', '2026-12-01')).toBeNull();
  });
  it('preserves cents, supports signed opening balances and rejects exponent or overprecision input', () => {
    expect(parseMoney('123.45')).toBe(123.45);
    expect(parseMoney('-250.50', true, 1_000_000_000)).toBe(-250.5);
    expect(parseMoney('0', true)).toBe(0);
    for (const input of ['1e3', '12.345', '-1', '0', '10000000.01']) expect(parseMoney(input)).toBeNull();
  });
  it('quotes CSV values and neutralizes spreadsheet formula prefixes including leading whitespace', () => {
    for (const value of ['=SUM(1,2)', '+cmd', '-cmd', '@cmd', '  =1+1', '\t=1+1', '\n=1+1']) expect(csvCell(value)).toContain('"\'');
    expect(csvCell('Rent, "December"')).toBe('"Rent, ""December"""');
    expect(escapeHtml('<script>"&')).toBe('&lt;script&gt;&quot;&amp;');
  });
  it('retains retry keys when the server may have committed', () => {
    for (const status of [0, 200, 408, 500, 503]) expect(isAmbiguous(new HttpErrorResponse({ status }))).toBeTrue();
    for (const status of [400, 401, 403, 404, 409, 422]) expect(isAmbiguous(new HttpErrorResponse({ status }))).toBeFalse();
  });
});
