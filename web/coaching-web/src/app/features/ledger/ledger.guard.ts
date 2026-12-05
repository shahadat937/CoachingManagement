import { CanDeactivateFn } from '@angular/router';
export const ledgerUnsavedGuard: CanDeactivateFn<{ canLeavePage(): boolean }> = (component) => component.canLeavePage();
