import { booleanAttribute, computed, Directive, input } from '@angular/core';

const baseClasses = 'w-full min-w-0 border rounded-lg text-fg outline-none transition-colors placeholder:text-fg-subtle disabled:opacity-50 disabled:cursor-not-allowed';
const fieldClasses = 'h-10 px-3 bg-sunken text-sm';
const quietClasses = 'h-8 px-2 text-compact not-focus:border-transparent not-focus:bg-transparent hover:not-focus:bg-raised focus:border-accent focus:bg-sunken';
const validClasses = 'border-line hover:border-line-strong focus:border-accent';
const invalidClasses = 'border-danger';

@Directive({
  selector: 'input[appInput], textarea[appInput], button[appInput]',
  standalone: true,
  host: { '[class]': 'classes()' },
})
export class InputDirective {
  readonly invalid = input(false, { transform: booleanAttribute });

  /** Compact, and plain text until it's focused. */
  readonly quiet = input(false, { transform: booleanAttribute });

  protected readonly classes = computed(() => this.quiet()
    ? `${baseClasses} ${quietClasses}`
    : `${baseClasses} ${fieldClasses} ${this.invalid() ? invalidClasses : validClasses}`);
}

@Directive({
  selector: '[appFieldLabel]',
  standalone: true,
  host: { class: 'block mb-1.5 text-sm font-medium text-fg-muted' },
})
export class FieldLabelDirective {}
