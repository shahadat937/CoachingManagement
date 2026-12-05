import { HttpErrorResponse } from '@angular/common/http';
import { OrgChart, OrgPosition, OrgStaffReference } from './data/organogram.models';

const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const emptyGuid = '00000000-0000-0000-0000-000000000000';
export function isGuid(value: string): boolean { return guid.test(value) && value !== emptyGuid; }
export function cleanText(value: string): string { return value.trim().replace(/\s+/g, ' '); }
export function orderPositions(a: OrgPosition, b: OrgPosition): number { return a.sortOrder - b.sortOrder || a.title.localeCompare(b.title) || a.id.localeCompare(b.id); }
export function canonicalPositions(positions: OrgPosition[]): string {
  return JSON.stringify(positions.map((item) => ({
    id: item.id, title: cleanText(item.title), department: cleanText(item.department ?? '') || null,
    parentId: item.parentId, staffId: item.staffId, sortOrder: item.sortOrder, isActive: item.isActive,
    notes: cleanText(item.notes ?? '') || null,
  })).sort((a, b) => a.id.localeCompare(b.id)));
}

export function descendants(positions: OrgPosition[], id: string): Set<string> {
  const result = new Set<string>(); const pending = [id];
  while (pending.length) {
    const parent = pending.pop()!;
    for (const position of positions) if (position.parentId === parent && !result.has(position.id)) { result.add(position.id); pending.push(position.id); }
  }
  return result;
}

/** Validate the whole draft, including archived branches, before rendering/saving. */
export function validatePositions(positions: OrgPosition[], staff: OrgStaffReference[], saved: OrgPosition[]): string | null {
  if (positions.length > 500) return 'organogram.error.limit';
  const ids = new Set<string>(); const people = new Map(staff.map((item) => [item.id, item]));
  const previous = new Map(saved.map((item) => [item.id, item]));
  for (const item of positions) {
    if (!isGuid(item.id) || ids.has(item.id) || typeof item.title !== 'string' || cleanText(item.title).length < 2 || cleanText(item.title).length > 120
      || (item.department?.length ?? 0) > 100 || (item.notes?.length ?? 0) > 500 || !Number.isInteger(item.sortOrder) || item.sortOrder < 0 || item.sortOrder > 10000 || typeof item.isActive !== 'boolean') return 'organogram.error.position';
    ids.add(item.id);
    if (item.staffId) {
      const person = people.get(item.staffId);
      if (!person || (!person.isActive && previous.get(item.id)?.staffId !== item.staffId)) return 'organogram.error.staff';
    }
  }
  const nodes = new Map(positions.map((item) => [item.id, item]));
  for (const item of positions) {
    if (item.parentId && (!nodes.has(item.parentId) || (item.isActive && !nodes.get(item.parentId)!.isActive))) return 'organogram.error.parent';
    const visited = new Set<string>(); let current: OrgPosition | undefined = item; let depth = 0;
    while (current) {
      if (visited.has(current.id)) return 'organogram.error.cycle';
      visited.add(current.id); if (++depth > 12) return 'organogram.error.depth';
      current = current.parentId ? nodes.get(current.parentId) : undefined;
    }
  }
  if (saved.some((item) => !nodes.has(item.id))) return 'organogram.error.removal';
  return null;
}

export function ambiguousSave(error: unknown): boolean {
  return !(error instanceof HttpErrorResponse) || ![400, 401, 403, 404, 409, 422].includes(error.status);
}
export function orgProblemMessage(error: unknown): string | null {
  if (!(error instanceof HttpErrorResponse) || !error.error || typeof error.error !== 'object') return null;
  if (error.error.errors && typeof error.error.errors === 'object') {
    const items = Object.values(error.error.errors).flat().filter((value): value is string => typeof value === 'string');
    if (items.length) return items.join(' ');
  }
  return typeof error.error.detail === 'string' ? error.error.detail : null;
}
export function escapeOrgHtml(value: unknown): string { return String(value ?? '').replace(/[&<>"']/g, (char) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[char]!); }

export function orgPrintDocument(chart: OrgChart, name: string, language: string, labels: { title: string; vacant: string; inactive: string; print: string; updated: string }): string {
  const e = escapeOrgHtml;
  const positions = chart.positions.filter((item) => item.isActive);
  const people = new Map(chart.staff.map((item) => [item.id, item]));
  function branch(parentId: string | null, ancestors = new Set<string>()): string {
    return '<ul>' + positions.filter((item) => item.parentId === parentId).sort(orderPositions).map((item) => {
      if (ancestors.has(item.id)) return '';
      const next = new Set(ancestors); next.add(item.id);
      const person = item.staffId ? people.get(item.staffId) : undefined;
      return '<li><div class="node"><strong>' + e(item.title) + '</strong>' + (item.department ? '<span>' + e(item.department) + '</span>' : '')
        + '<span>' + e(person ? person.fullName + ' · ' + person.staffNo : labels.vacant) + (person && !person.isActive ? ' · ' + e(labels.inactive) : '') + '</span></div>'
        + (positions.some((child) => child.parentId === item.id) ? branch(item.id, next) : '') + '</li>';
    }).join('') + '</ul>';
  }
  return '<!doctype html><html lang="' + e(language) + '"><head><meta charset="utf-8"><title>' + e(labels.title) + '</title><style>@page{size:A4 landscape;margin:12mm}body{font:12px Arial,sans-serif;color:#203148;line-height:1.45}h1{font-size:22px}h2{font-size:17px}.tree ul{list-style:none;padding-left:1.5em;margin:.4em 0}.tree>ul{padding-left:0}.tree ul ul{border-left:1px solid #bac9dd}li{margin:.5em 0}.node{border:1px solid #cbd6e6;border-radius:7px;padding:8px 12px;break-inside:avoid;overflow-wrap:anywhere}.node strong,.node span{display:block}.node span{color:#536681}button{padding:9px 16px}@media print{button{display:none}}</style></head><body><button onclick="window.print()">' + e(labels.print) + '</button><h1>' + e(name) + '</h1><h2>' + e(labels.title) + '</h2>'
    + (chart.lastUpdatedAt ? '<p>' + e(labels.updated) + ': ' + e(chart.lastUpdatedByName) + ' · ' + e(new Intl.DateTimeFormat(language === 'bn' ? 'bn-BD' : 'en-BD', { timeZone: 'Asia/Dhaka', dateStyle: 'medium', timeStyle: 'short' }).format(new Date(chart.lastUpdatedAt))) + '</p>' : '')
    + '<div class="tree">' + branch(null) + '</div></body></html>';
}
