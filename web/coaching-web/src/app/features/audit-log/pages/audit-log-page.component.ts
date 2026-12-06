import { ChangeDetectionStrategy, Component, ElementRef, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AUDIT_ACTIONS, AUDIT_MODULES, AuditFilters, AuditRow } from '../data/audit-log.models';
import { AuditLogStore } from '../data/audit-log.store';

@Component({
  selector: 'app-audit-log-page', standalone: true, imports: [FormsModule], providers: [AuditLogStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './audit-log-page.component.html', styleUrl: './audit-log-page.component.scss',
})
export class AuditLogPageComponent {
  readonly i18n = inject(I18nService);
  readonly audit = inject(AuditLogStore);
  private readonly element: ElementRef<HTMLElement> = inject(ElementRef);
  readonly actions = AUDIT_ACTIONS;
  readonly modules = AUDIT_MODULES;
  setFilter<K extends keyof AuditFilters>(key: K, value: AuditFilters[K]): void { this.audit.filters.update((filters) => ({ ...filters, [key]: value })); }
  moduleLabel(value: string): string {
    const key = 'accessControl.feature.' + value, label = this.i18n.t(key); return label === key ? value : label;
  }
  date(value: string): string { return this.i18n.formatDate(value, { dateStyle: 'medium', timeStyle: 'medium', timeZone: 'Asia/Dhaka' }); }
  open(row: AuditRow): void {
    this.audit.open(row);
    setTimeout(() => this.element.nativeElement.querySelector<HTMLElement>('#audit-detail')?.focus());
  }
  fieldLabel(value: string): string { return value.replace(/([a-z0-9])([A-Z])/g, '$1 $2').replace(/[_\.]/g, ' '); }
}
