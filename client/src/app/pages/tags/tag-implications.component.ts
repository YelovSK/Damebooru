import { ChangeDetectionStrategy, Component, computed, inject, output, signal } from '@angular/core';
import { DecimalPipe } from '@angular/common';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject, catchError, of, startWith, switchMap, tap } from 'rxjs';
import { DamebooruService } from '@services/api/damebooru/damebooru.service';
import { type ManagedTag, type TagImplication, type TagImplicationList } from '@services/api/damebooru/models';
import { ConfirmService } from '@services/confirm.service';
import { ToastService } from '@services/toast.service';
import { ButtonDirective } from '@shared/directives';
import { SearchInputComponent } from '@shared/components/search-input/search-input.component';
import { errorMessage } from '@shared/utils/http-error';
import { ImplicationRowComponent } from './implication-row.component';
import { ImplicationSelection, implicationKey, toImplicationPair } from './implication-selection';

@Component({
  selector: 'app-tag-implications',
  standalone: true,
  imports: [DecimalPipe, ButtonDirective, SearchInputComponent, ImplicationRowComponent],
  templateUrl: './tag-implications.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TagImplicationsComponent {
  private readonly api = inject(DamebooruService);
  private readonly toast = inject(ToastService);
  private readonly confirmService = inject(ConfirmService);

  readonly editTag = output<ManagedTag>();

  query = signal('');
  result = signal<TagImplicationList | null>(null);
  loading = signal(true);
  busy = signal(false);
  readonly selection = new ImplicationSelection(computed(() => this.result()?.items ?? []));
  readonly key = implicationKey;

  private readonly reload$ = new Subject<void>();

  constructor() {
    this.reload$.pipe(
      startWith(undefined),
      tap(() => this.loading.set(true)),
      switchMap(() => this.api.getAllTagImplications(this.query()).pipe(catchError(err => {
        this.toast.error(errorMessage('Failed to load implications', err));
        return of(null);
      }))),
      takeUntilDestroyed(),
    ).subscribe(result => {
      this.loading.set(false);
      if (result) {
        this.result.set(result);
        this.selection.clear();
      }
    });
  }

  onSearch(query: string): void {
    this.query.set(query);
    this.reload$.next();
  }

  confirmRemove(rows: TagImplication[]): void {
    if (rows.length === 1) {
      this.remove(rows);
      return;
    }

    this.confirmService.confirm({
      title: 'Remove Implications',
      message: `Remove ${rows.length} implications? Posts lose the tags these implied.`,
      confirmText: 'Remove',
      variant: 'danger',
    }).subscribe(confirmed => {
      if (confirmed) this.remove(rows);
    });
  }

  private remove(rows: TagImplication[]): void {
    if (rows.length === 0 || this.busy()) return;

    const keys = new Set(rows.map(implicationKey));
    this.busy.set(true);
    this.api.removeTagImplications(rows.map(toImplicationPair)).subscribe({
      next: () => {
        this.busy.set(false);
        this.result.update(current => current && {
          items: current.items.filter(item => !keys.has(implicationKey(item))),
          totalCount: current.totalCount - keys.size,
        });
        this.selection.forget(rows);
      },
      error: err => {
        this.busy.set(false);
        this.toast.error(errorMessage('Failed to remove implications', err));
      },
    });
  }
}
