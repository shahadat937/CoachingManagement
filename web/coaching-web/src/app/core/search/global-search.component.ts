import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, HostListener, Injector, ViewChild, afterNextRender, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router } from '@angular/router';
import { EMPTY, Subject, catchError, filter, map, of, switchMap, timer } from 'rxjs';
import { AccessFacade } from '../access/access.facade';
import { AuthFacade } from '../auth/auth.facade';
import { I18nService } from '../i18n/i18n.service';
import { GlobalSearchApi } from './global-search.api';
import { GlobalSearchGroup, GlobalSearchItem, GlobalSearchResponse, SearchType, searchTarget } from './global-search.models';

const sources: { key: string; permissions: string[]; types: SearchType[] }[] = [
  { key: 'students', permissions: ['students.view'], types: ['student'] },
  { key: 'employees', permissions: ['employees.view', 'payroll.view'], types: ['employee'] },
  { key: 'invoices', permissions: ['fee-collections.view'], types: ['invoice'] },
  { key: 'academics', permissions: ['academics.view'], types: ['class', 'batch', 'subject'] },
  { key: 'exams', permissions: ['exams.view'], types: ['exam'] },
  { key: 'users', permissions: ['user-accounts.view'], types: ['user'] },
  { key: 'portal', permissions: ['student-portal.view'], types: ['own-student'] },
];
interface SearchRequest { query: string; version: number; scope: string; immediate: boolean; }
let nextId = 0;
let nextSelection = 0;

@Component({
  selector: 'app-global-search', standalone: true, changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './global-search.component.html', styleUrl: './global-search.component.scss',
})
export class GlobalSearchComponent {
  readonly i18n = inject(I18nService);
  private readonly api = inject(GlobalSearchApi);
  private readonly auth = inject(AuthFacade);
  private readonly access = inject(AccessFacade);
  private readonly router = inject(Router);
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly destroyRef = inject(DestroyRef);
  @ViewChild('searchInput') private input?: ElementRef<HTMLInputElement>;
  @ViewChild('mobileTrigger') private mobileTrigger?: ElementRef<HTMLButtonElement>;
  readonly id = 'workspace-search-' + (++nextId);
  readonly query = signal('');
  readonly opened = signal(false);
  readonly loading = signal(false);
  readonly failed = signal(false);
  readonly completed = signal(false);
  readonly active = signal(-1);
  private readonly response = signal<GlobalSearchResponse | null>(null);
  private readonly requests = new Subject<SearchRequest | null>();
  private version = 0;
  private scope = '';
  private restoringFocus = false;
  readonly canSearch = computed(() => !!this.auth.session() && sources.some((source) => this.allowed(source.key)));
  readonly groups = computed<GlobalSearchGroup[]>(() => {
    if (!this.canSearch()) return [];
    return (this.response()?.groups ?? []).filter((group) => this.allowed(group.key)).map((group) => ({
      key: group.key, items: group.items.filter((item) => this.allowedItem(group.key, item)),
    })).filter((group) => group.items.length > 0);
  });
  readonly items = computed(() => this.groups().flatMap((group) => group.items));
  readonly unavailable = computed(() => (this.response()?.unavailableSources ?? []).filter((key) => this.allowed(key)));
  readonly unavailableLabel = computed(() => this.unavailable().map((key) => this.i18n.t('globalSearch.group.' + key)).join(', '));
  readonly tooLong = computed(() => this.query().trim().length > 100);
  readonly activeId = computed(() => this.active() >= 0 && this.active() < this.items().length ? this.id + '-option-' + this.active() : null);

  constructor() {
    this.requests.pipe(
      switchMap((request) => request ? timer(request.immediate ? 0 : 300).pipe(
        switchMap(() => request.scope === this.scopeKey() && this.canSearch() ? this.api.search(request.query) : EMPTY),
        map((response) => ({ request, response: this.validate(response, request.query), failed: false })),
        catchError(() => of({ request, response: null, failed: true })),
      ) : EMPTY),
      takeUntilDestroyed(this.destroyRef),
    ).subscribe(({ request, response, failed }) => {
      if (request.version !== this.version || request.scope !== this.scopeKey() || request.query !== this.query().trim()) return;
      this.response.set(response); this.failed.set(failed); this.loading.set(false); this.completed.set(!failed); this.active.set(-1);
    });
    effect(() => {
      const scope = this.scopeKey();
      if (scope !== this.scope) { this.scope = scope; this.reset(); }
    }, { allowSignalWrites: true });
    this.router.events.pipe(filter((event) => event instanceof NavigationEnd), takeUntilDestroyed(this.destroyRef)).subscribe(() => this.reset());
  }

  changeQuery(value: string): void {
    this.query.set(value); this.opened.set(true); this.startSearch();
  }
  focus(): void {
    if (this.restoringFocus) return;
    this.opened.set(true);
    if (!this.completed() && !this.loading() && !this.failed() && this.query().trim().length >= 2) this.startSearch();
  }
  openSearch(): void {
    if (!this.canSearch()) return;
    this.focus();
    afterNextRender(() => this.input?.nativeElement.focus(), { injector: this.injector });
  }
  retry(): void { this.startSearch(true); }
  clear(): void { this.reset(false); this.input?.nativeElement.focus(); }
  close(restoreFocus = false): void {
    this.opened.set(false); this.requests.next(null); ++this.version; this.loading.set(false); this.active.set(-1);
    if (restoreFocus) afterNextRender(() => {
      const mobile = this.mobileTrigger?.nativeElement;
      this.restoringFocus = true;
      try { (mobile?.getClientRects().length ? mobile : this.input?.nativeElement)?.focus(); }
      finally { this.restoringFocus = false; }
    }, { injector: this.injector });
  }
  blur(event: FocusEvent): void { if (!(event.relatedTarget instanceof Node) || !this.element.nativeElement.contains(event.relatedTarget)) this.close(); }
  private reset(close = true): void {
    this.requests.next(null); ++this.version; this.query.set(''); this.response.set(null); this.loading.set(false);
    this.failed.set(false); this.completed.set(false); this.active.set(-1); if (close) this.opened.set(false);
  }
  private startSearch(immediate = false): void {
    this.requests.next(null); const version = ++this.version;
    this.response.set(null); this.failed.set(false); this.completed.set(false); this.active.set(-1); this.loading.set(false);
    const query = this.query().trim();
    if (query.length < 2 || query.length > 100 || !this.canSearch()) return;
    this.loading.set(true);
    this.requests.next({ query, version, scope: this.scopeKey(), immediate });
  }
  indexOf(item: GlobalSearchItem): number { return this.items().indexOf(item); }
  choose(item: GlobalSearchItem): void {
    const group = this.groups().find((entry) => entry.items.includes(item));
    const target = group && this.allowedItem(group.key, item) ? searchTarget(item) : null;
    if (!target) return;
    this.close();
    // A fresh selection also reopens a record whose detail view was closed on the same URL.
    void this.router.navigate(target.commands, { queryParams: { ...target.queryParams, searchSelection: ++nextSelection } });
  }
  keydown(event: KeyboardEvent): void {
    if (event.isComposing || event.keyCode === 229) return;
    if (event.key === 'Escape' && this.opened()) { event.preventDefault(); event.stopPropagation(); this.close(true); return; }
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault(); this.opened.set(true);
      const count = this.items().length;
      if (!count) return;
      const direction = event.key === 'ArrowDown' ? 1 : -1;
      this.active.set((this.active() < 0 ? (direction > 0 ? 0 : count - 1) : this.active() + direction + count) % count);
      this.element.nativeElement.querySelector<HTMLElement>('#' + this.activeId())?.scrollIntoView({ block: 'nearest' });
    } else if (event.key === 'Enter' && this.opened() && this.items().length) {
      event.preventDefault(); this.choose(this.items()[Math.max(0, this.active())]);
    }
  }
  @HostListener('document:keydown', ['$event']) shortcut(event: KeyboardEvent): void {
    if (event.isComposing || event.keyCode === 229) return;
    if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k' && this.canSearch()) { event.preventDefault(); this.openSearch(); }
  }
  @HostListener('document:pointerdown', ['$event']) outside(event: PointerEvent): void {
    if (event.target instanceof Node && !this.element.nativeElement.contains(event.target)) this.close();
  }
  private allowed(key: string): boolean {
    const source = sources.find((entry) => entry.key === key);
    if (!source || !this.access.can(source.permissions)) return false;
    return key !== 'portal' || this.baseRole() === 'Student';
  }
  private allowedItem(group: string, item: GlobalSearchItem): boolean {
    return this.allowed(group) && !!sources.find((source) => source.key === group)?.types.includes(item.type) && searchTarget(item) !== null;
  }
  private baseRole(): string { return this.access.currentSnapshot()?.baseRole ?? this.auth.session()?.user.baseRole ?? this.auth.session()?.user.role ?? ''; }
  private scopeKey(): string {
    const session = this.auth.session();
    return session ? [session.user.id, session.accessToken, session.user.role, this.baseRole(), this.access.permissions().join(','), sources.filter((source) => this.allowed(source.key)).map((source) => source.key).join(',')].join(':') : '';
  }
  private validate(value: GlobalSearchResponse, query: string): GlobalSearchResponse {
    if (!value || value.query !== query || !Array.isArray(value.groups) || !Array.isArray(value.unavailableSources)
      || value.groups.length > sources.length || value.groups.some((group) => !group || typeof group.key !== 'string' || !Array.isArray(group.items)
        || group.items.length > 5 || group.items.some((item) => !item || typeof item.id !== 'string' || typeof item.type !== 'string'
          || typeof item.title !== 'string' || item.title.length < 1 || item.title.length > 256
          || !(item.subtitle === null || typeof item.subtitle === 'string' && item.subtitle.length <= 512)))) {
      throw new Error('Invalid search response.');
    }
    return value;
  }
}
