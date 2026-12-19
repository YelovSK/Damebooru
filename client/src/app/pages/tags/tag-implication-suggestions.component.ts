import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { DecimalPipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { type Observable, Subject, catchError, debounceTime, of, startWith, switchMap, tap } from 'rxjs';
import { DamebooruService } from '@services/api/damebooru/damebooru.service';
import {
  TagCategoryKind,
  type TagImplicationPair,
  type TagImplicationSuggestion,
  type TagImplicationSuggestionList,
} from '@services/api/damebooru/models';
import { ToastService } from '@services/toast.service';
import { ButtonDirective } from '@shared/directives';
import { FormNumberInputComponent } from '@shared/components/form-number-input/form-number-input.component';
import { errorMessage } from '@shared/utils/http-error';
import { CATEGORY_OPTIONS } from './tag-categories';
import { ImplicationRowComponent } from './implication-row.component';
import { ImplicationSelection, implicationKey, toImplicationPair } from './implication-selection';

const MIN_SHARE_PERCENT = 50;

@Component({
  selector: 'app-tag-implication-suggestions',
  standalone: true,
  imports: [DecimalPipe, FormsModule, ButtonDirective, FormNumberInputComponent, ImplicationRowComponent],
  templateUrl: './tag-implication-suggestions.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TagImplicationSuggestionsComponent {
  private readonly api = inject(DamebooruService);
  private readonly toast = inject(ToastService);

  readonly categoryOptions = CATEGORY_OPTIONS;
  readonly minSharePercentLimit = MIN_SHARE_PERCENT;

  minSharePercent = signal(95);
  minPosts = signal(10);
  tagCategories = signal<ReadonlySet<TagCategoryKind>>(new Set([TagCategoryKind.Character]));
  impliedCategories = signal<ReadonlySet<TagCategoryKind>>(new Set([TagCategoryKind.Copyright]));
  readonly categoryFilters = [
    { end: 'from', label: 'From category', categories: this.tagCategories },
    { end: 'to', label: 'To category', categories: this.impliedCategories },
  ] as const;

  result = signal<TagImplicationSuggestionList | null>(null);
  loading = signal(true);
  busy = signal(false);
  readonly selection = new ImplicationSelection(computed(() => this.result()?.items ?? []));
  readonly key = implicationKey;

  private readonly reload$ = new Subject<void>();

  constructor() {
    this.reload$.pipe(
      debounceTime(300),
      startWith(undefined),
      tap(() => this.loading.set(true)),
      switchMap(() => this.fetch()),
      takeUntilDestroyed(),
    ).subscribe(result => {
      this.loading.set(false);
      if (result) {
        this.result.set(result);
        this.selection.clear();
      }
    });
  }

  setMinSharePercent(value: number | null): void {
    if (value === null || value === this.minSharePercent()) return;
    this.minSharePercent.set(value);
    this.reload$.next();
  }

  setMinPosts(value: number | null): void {
    if (value === null || value === this.minPosts()) return;
    this.minPosts.set(value);
    this.reload$.next();
  }

  toggleCategory(end: 'from' | 'to', category: TagCategoryKind): void {
    const categories = end === 'from' ? this.tagCategories : this.impliedCategories;
    categories.update(current => {
      const next = new Set(current);
      if (!next.delete(category)) next.add(category);
      return next;
    });
    this.reload$.next();
  }

  sharePercent(suggestion: TagImplicationSuggestion): number {
    return Math.floor((suggestion.sharedPostCount / suggestion.postCount) * 100);
  }

  add(suggestions: TagImplicationSuggestion[]): void {
    this.resolve(suggestions, pairs => this.api.addTagImplications(pairs), result => {
      const skipped = result.skipped > 0 ? `, skipped ${result.skipped} that already held or would loop` : '';
      this.toast.success(`Added ${result.added} implication${result.added === 1 ? '' : 's'}${skipped}`);
    }, 'Failed to add implications');
  }

  dismiss(suggestions: TagImplicationSuggestion[]): void {
    this.resolve(suggestions, pairs => this.api.dismissTagImplicationSuggestions(pairs), () => undefined, 'Failed to dismiss suggestions');
  }

  private fetch(): Observable<TagImplicationSuggestionList | null> {
    if (this.tagCategories().size === 0 || this.impliedCategories().size === 0) {
      return of({ items: [], totalCount: 0 });
    }

    return this.api.getTagImplicationSuggestions({
      minSharePercent: this.minSharePercent(),
      minPosts: this.minPosts(),
      tagCategories: [...this.tagCategories()],
      impliedCategories: [...this.impliedCategories()],
    }).pipe(catchError(err => {
      this.toast.error(errorMessage('Failed to load suggestions', err));
      return of(null);
    }));
  }

  private resolve<T>(
    suggestions: TagImplicationSuggestion[],
    request: (pairs: TagImplicationPair[]) => Observable<T>,
    done: (result: T) => void,
    failure: string,
  ): void {
    if (suggestions.length === 0 || this.busy()) return;

    const keys = new Set(suggestions.map(implicationKey));
    this.busy.set(true);
    request(suggestions.map(toImplicationPair)).subscribe({
      next: result => {
        this.busy.set(false);
        this.result.update(current => current && {
          items: current.items.filter(item => !keys.has(implicationKey(item))),
          totalCount: current.totalCount - keys.size,
        });
        this.selection.forget(suggestions);
        done(result);
      },
      error: err => {
        this.busy.set(false);
        this.toast.error(errorMessage(failure, err));
      },
    });
  }
}
