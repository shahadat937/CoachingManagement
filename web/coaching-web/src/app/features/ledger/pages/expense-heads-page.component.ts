import { AccessFacade } from '../../../core/access/access.facade';
import { AccessDirective } from '../../../core/access/access.directive';
import { ChangeDetectionStrategy, Component, DestroyRef, HostListener, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { I18nService } from '../../../core/i18n/i18n.service';
import { LedgerApi } from '../data/ledger.api';
import { CreateHeadRequest, LedgerHead } from '../data/ledger.models';
import { isAmbiguous, problemMessage } from '../ledger.helpers';

@Component({ selector: 'app-expense-heads-page', standalone: true, imports: [AccessDirective, FormsModule, RouterLink], changeDetection: ChangeDetectionStrategy.OnPush, templateUrl: './expense-heads-page.component.html', styleUrl: '../ledger-shared.scss' })
export class ExpenseHeadsPageComponent {
  readonly access = inject(AccessFacade);
  readonly i18n = inject(I18nService);
  private readonly api = inject(LedgerApi);
  private readonly destroyRef = inject(DestroyRef);
  readonly heads = signal<LedgerHead[]>([]);
  readonly loading = signal(false);
  readonly failed = signal(false);
  readonly saving = signal(false);
  readonly uncertain = signal(false);
  readonly error = signal<string | null>(null);
  readonly success = signal<string | null>(null);
  readonly editing = signal<LedgerHead | null>(null);
  readonly draftName = signal('');
  readonly draftActive = signal(true);
  readonly dirty = computed(() => this.editing() ? this.draftName() !== this.editing()!.name || this.draftActive() !== this.editing()!.isActive : !!this.draftName().trim());
  private createAttempt: CreateHeadRequest | null = null;
  private listVersion = 0;

  constructor() { this.loadHeads(); }

  headName(head: LedgerHead): string { return head.isSystem ? this.i18n.t('ledger.head.' + head.code) : head.name; }
  setName(value: string): void { if (!this.access.can(this.editing() ? 'expense-heads.edit' : 'expense-heads.create')) return; if (!this.saving() && !this.uncertain()) this.draftName.set(value); }
  setActive(value: boolean): void {
    if (!(this.access.can('expense-heads.status'))) return; if (!this.saving() && !this.uncertain()) this.draftActive.set(value); }

  loadHeads(): void {
    if (this.saving() || this.uncertain()) return;
    const version = ++this.listVersion;
    this.loading.set(true); this.failed.set(false);
    this.api.heads().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (heads) => { if (version === this.listVersion) { this.heads.set(heads); this.loading.set(false); } },
      error: (error: unknown) => { if (version === this.listVersion) { this.loading.set(false); this.failed.set(true); this.fail(error); } },
    });
  }

  edit(head: LedgerHead): void {
    if (!((['expense-heads.edit','expense-heads.status']).some((permission) => this.access.can(permission)))) return;
    if (head.isSystem || this.saving() || this.uncertain() || !this.allowDiscard()) return;
    this.editing.set(head); this.draftName.set(head.name); this.draftActive.set(head.isActive); this.error.set(null); this.createAttempt = null;
  }

  discard(): void { if (!this.saving() && !this.uncertain()) this.reset(); }

  save(): void {
    if (!(this.access.can(this.editing() ? ['expense-heads.edit','expense-heads.status'] : 'expense-heads.create'))) return;
    if (this.saving()) return;
    const name = this.draftName().trim().replace(/\s+/g, ' ');
    if (!this.uncertain() && (name.length < 2 || name.length > 100)) { this.error.set(this.i18n.t('ledger.error.headName')); return; }
    const edited = this.editing();
    if (edited && ((name !== edited.name && !this.access.can('expense-heads.edit')) || (this.draftActive() !== edited.isActive && !this.access.can('expense-heads.status')))) return;
    if (!this.uncertain() && edited && !this.dirty()) return;
    this.saving.set(true); this.error.set(null); this.success.set(null); ++this.listVersion; this.loading.set(false);
    if (!edited && (!this.createAttempt || !this.uncertain())) this.createAttempt = { requestId: crypto.randomUUID(), name };
    const operation = edited
      ? this.api.updateHead(edited.id, { revision: edited.revision, name, isActive: this.draftActive() })
      : this.api.addHead(this.createAttempt!);
    operation.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => { this.saving.set(false); this.uncertain.set(false); this.reset(); this.success.set(this.i18n.t('ledger.success.head')); this.loadHeads(); },
      error: (error: unknown) => { this.saving.set(false); this.uncertain.set(!edited && isAmbiguous(error)); this.fail(error); },
    });
  }

  canLeavePage(): boolean { return !this.saving() && !this.uncertain() && this.allowDiscard(); }
  @HostListener('window:beforeunload', ['$event']) beforeUnload(event: BeforeUnloadEvent): void { if (this.saving() || this.uncertain() || this.dirty()) { event.preventDefault(); event.returnValue = ''; } }
  private allowDiscard(): boolean { return !this.dirty() || window.confirm(this.i18n.t('ledger.discardConfirm')); }
  private reset(): void { this.editing.set(null); this.draftName.set(''); this.draftActive.set(true); this.createAttempt = null; }
  private fail(error: unknown): void { this.error.set(this.i18n.errorMessage(problemMessage(error), 'ledger.error.request')); }
}
