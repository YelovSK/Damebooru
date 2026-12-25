import { ChangeDetectionStrategy, Component, ElementRef, HostListener, computed, inject, input, output, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { IconComponent } from '@shared/components/icon/icon.component';
import { ButtonDirective, type ButtonVariant } from '@shared/directives/button.directive';
import { TooltipDirective } from '@shared/directives/tooltip.directive';
import { FormDropdownComponent, type FormDropdownOption } from '@shared/components/dropdown/form-dropdown.component';
import { FormInputComponent } from '@shared/components/form-input/form-input.component';
import {
  RANDOM_SORT_FIELD,
  SEARCH_DIRECTIVES,
  SORT_DIRECTIONS,
  SORT_DIRECTIVE,
  applySearchDirective,
  clearSearchDirective,
  flipSearchDirective,
  getActiveSearchValues,
  isValidRangeValue,
  newRandomSeed,
  removeSearchDirective,
  type ActiveSearchValue,
  type SearchDirective,
} from '@shared/utils/post-search-syntax';

@Component({
  selector: 'app-post-search-filters',
  imports: [
    IconComponent,
    NgTemplateOutlet,
    FormsModule,
    ButtonDirective,
    TooltipDirective,
    FormDropdownComponent,
    FormInputComponent,
  ],
  templateUrl: './post-search-filters.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'relative block' },
})
export class PostSearchFiltersComponent {
  private readonly elementRef = inject<ElementRef<HTMLElement>>(ElementRef);

  query = input.required<string>();
  /** `popover` floats next to the trigger; `inline` expands in place, for the mobile sheet. */
  layout = input<'popover' | 'inline'>('popover');

  queryChange = output<string>();
  searchTrigger = output<void>();

  readonly optionDirectives = SEARCH_DIRECTIVES.filter(d => d.value.kind === 'options');
  readonly flagDirectives = SEARCH_DIRECTIVES.filter(d => d.value.kind === 'flag');
  readonly rangeDirectives = SEARCH_DIRECTIVES.filter(d => d.value.kind === 'range');
  readonly otherDirectives = SEARCH_DIRECTIVES.filter(d => d.value.kind === 'text' || d.value.kind === 'sort');
  readonly sortDirectionOptions: FormDropdownOption<string>[] = SORT_DIRECTIONS.map(d => ({ label: d.label, value: d.value }));

  readonly open = signal(false);
  /** Values being typed per directive: text values are added on Add, ranges replace the query's on Enter or leaving the field. */
  readonly drafts = signal<Readonly<Partial<Record<string, string>>>>({});

  readonly activeValues = computed(() => getActiveSearchValues(this.query()));

  readonly sortFieldOptions: FormDropdownOption<string>[] = SORT_DIRECTIVE.value.fields.map(f => ({ label: f.label, value: f.value }));
  private readonly sort = computed(() => {
    const active = this.activeValues().find(a => a.directive === SORT_DIRECTIVE)?.value;
    const [field, direction] = (active ?? SORT_DIRECTIVE.value.defaultSort).split(':');
    return { field, direction };
  });
  readonly sortField = computed(() => this.sort().field);
  readonly sortDirection = computed(() => this.sort().direction);
  readonly isRandomSort = computed(() => this.sortField() === RANDOM_SORT_FIELD);

  toggle(): void {
    this.open.update(open => !open);
  }


  activeValuesOf(directive: SearchDirective): ActiveSearchValue[] {
    return this.activeValues().filter(a => a.directive === directive);
  }

  chipVariant(directive: SearchDirective, value: string): ButtonVariant {
    const active = this.findActive(directive, value);
    return !active ? 'secondary' : active.negated ? 'danger' : 'primary';
  }

  chipHint(directive: SearchDirective, value: string): string {
    const active = this.findActive(directive, value);
    if (!active) {
      return 'Click to include';
    }
    return directive.negatable && !active.negated ? 'Click to exclude' : 'Click to clear';
  }

  /** Cycles off → included → excluded (negatable directives only) → off. */
  toggleValue(directive: SearchDirective, value: string): void {
    const active = this.findActive(directive, value);
    if (!active) {
      this.add(directive, value, false);
    } else if (directive.negatable && !active.negated) {
      this.flip(active);
    } else {
      this.remove(active);
    }
  }

  setSortField(field: string | null): void {
    const next = field ?? this.sortField();
    if (next === RANDOM_SORT_FIELD) {
      this.shuffle();
    } else {
      this.setSort(next, this.isRandomSort() ? 'desc' : this.sortDirection());
    }
  }

  shuffle(): void {
    this.add(SORT_DIRECTIVE, `${RANDOM_SORT_FIELD}:${newRandomSeed()}`);
  }

  setSortDirection(direction: string | null): void {
    this.setSort(this.sortField(), direction ?? this.sortDirection());
  }

  draft(directive: SearchDirective): string {
    return this.drafts()[directive.key] ?? '';
  }

  setDraft(directive: SearchDirective, value: string): void {
    this.drafts.update(drafts => ({ ...drafts, [directive.key]: value }));
  }

  canAddDraft(directive: SearchDirective): boolean {
    const draft = this.draft(directive).trim();
    // The query is split on whitespace, so values can't contain it.
    return draft.length > 0 && !/\s/.test(draft);
  }

  addDraft(directive: SearchDirective): void {
    if (!this.canAddDraft(directive)) {
      return;
    }

    this.add(directive, this.draft(directive).trim());
    this.setDraft(directive, '');
  }

  rangeText(directive: SearchDirective): string {
    return this.drafts()[directive.key] ?? this.activeValuesOf(directive)[0]?.value ?? '';
  }

  rangeInvalid(directive: SearchDirective): boolean {
    const draft = this.drafts()[directive.key];
    return draft !== undefined && !this.isValidRange(directive, draft);
  }

  /** Ranges are single-valued, so a valid value replaces the query's and an empty one removes it. */
  commitRange(directive: SearchDirective): void {
    const draft = this.drafts()[directive.key];
    if (draft === undefined || !this.isValidRange(directive, draft)) {
      return;
    }

    const value = normalizeRange(draft);
    this.queryChange.emit(value === ''
      ? clearSearchDirective(this.query(), directive)
      : applySearchDirective(this.query(), directive, value));
    this.drafts.update(({ [directive.key]: _, ...rest }) => rest);
  }

  flip(active: ActiveSearchValue): void {
    this.queryChange.emit(flipSearchDirective(this.query(), active.directive, active.value, active.negated));
  }

  remove(active: ActiveSearchValue): void {
    this.queryChange.emit(removeSearchDirective(this.query(), active.directive, active.value, active.negated));
  }

  onSearch(): void {
    this.searchTrigger.emit();
    this.open.set(false);
  }

  @HostListener('document:pointerdown', ['$event'])
  onDocumentPointerDown(event: PointerEvent): void {
    if (this.open() && this.layout() === 'popover' && !this.elementRef.nativeElement.contains(event.target as Node)) {
      // Closing removes the focused field before it can commit, and the click may be on the search button.
      this.rangeDirectives.forEach(directive => this.commitRange(directive));
      this.open.set(false);
    }
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    if (this.layout() === 'popover') {
      this.open.set(false);
    }
  }

  private add(directive: SearchDirective, value: string, negated = false): void {
    this.queryChange.emit(applySearchDirective(this.query(), directive, value, negated));
  }

  private isValidRange(directive: SearchDirective, draft: string): boolean {
    const value = normalizeRange(draft);
    return value === '' || (directive.value.kind === 'range' && isValidRangeValue(directive.value.unit, value));
  }

  /** The default order is expressed by having no sort token at all. */
  private setSort(field: string, direction: string): void {
    const value = `${field}:${direction}`;
    this.queryChange.emit(value === SORT_DIRECTIVE.value.defaultSort
      ? clearSearchDirective(this.query(), SORT_DIRECTIVE)
      : applySearchDirective(this.query(), SORT_DIRECTIVE, value));
  }

  private findActive(directive: SearchDirective, value: string): ActiveSearchValue | undefined {
    return this.activeValues().find(a => a.directive === directive && a.value === value);
  }
}

// The query is split on whitespace, so a range can't keep any.
function normalizeRange(draft: string): string {
  return draft.replace(/\s+/g, '').toLowerCase();
}
