import { Directive, computed, inject, input } from '@angular/core';
import { AccessFacade } from './access.facade';

/** Presentation only; every operation is also authorized by its API. */
@Directive({ selector: '[appAccess]', standalone: true, host: {
  '[style.display]': 'allowed() ? null : "none"', '[attr.aria-hidden]': 'allowed() ? null : "true"',
} })
export class AccessDirective {
  private readonly access = inject(AccessFacade);
  readonly appAccess = input.required<string | readonly string[]>();
  readonly allowed = computed(() => {
    const required = this.appAccess();
    return typeof required === 'string' ? this.access.can(required) : required.some((permission) => this.access.can(permission));
  });
}
