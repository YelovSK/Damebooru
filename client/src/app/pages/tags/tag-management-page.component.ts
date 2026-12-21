import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { toSignal } from '@angular/core/rxjs-interop';
import { type Observable, Subject, catchError, map, of, switchMap } from 'rxjs';
import { DamebooruService } from '@services/api/damebooru/damebooru.service';
import { type ManagedTag, TagCategoryKind, type TagImplications } from '@services/api/damebooru/models';
import { ToastService } from '@services/toast.service';
import { ButtonDirective, FieldLabelDirective, InputDirective, TooltipDirective } from '@shared/directives';
import { PaginatorComponent } from '@shared/components/paginator/paginator.component';
import { SearchInputComponent } from '@shared/components/search-input/search-input.component';
import { FormDropdownComponent } from '@shared/components/dropdown/form-dropdown.component';
import { FormInputComponent } from '@shared/components/form-input/form-input.component';
import { type DataTableColumn, DataTableComponent, type DataTableSort } from '@shared/components/data-table/data-table.component';
import { ModalComponent } from '@shared/components/modal/modal.component';
import { ConfirmService } from '@services/confirm.service';
import { AutocompleteComponent } from '@shared/components/autocomplete/autocomplete.component';
import { PageComponent } from '@shared/components/page/page.component';
import { TabComponent } from '@shared/components/tabs/tab.component';
import { TabsComponent } from '@shared/components/tabs/tabs.component';
import { CATEGORY_OPTIONS, CATEGORY_TEXT_CLASSES } from './tag-categories';
import { TagImplicationSuggestionsComponent } from './tag-implication-suggestions.component';
import { TagImplicationsComponent } from './tag-implications.component';
import { errorMessage } from '@shared/utils/http-error';

interface EditTagModel {
  id: number;
  name: string;
  category: TagCategoryKind;
  mergeTargetName: string;
  mergeTargetId: number | null;
}

type TagSortKey = 'name' | 'category' | 'usages';

@Component({
  selector: 'app-tag-management-page',
  standalone: true,
  imports: [
    PageComponent,
    CommonModule,
    FormsModule,
    ButtonDirective,
    InputDirective,
    FieldLabelDirective,
    TooltipDirective,
    PaginatorComponent,
    SearchInputComponent,
    FormDropdownComponent,
    FormInputComponent,
    DataTableComponent,
    ModalComponent,
    AutocompleteComponent,
    TabsComponent,
    TabComponent,
    TagImplicationSuggestionsComponent,
    TagImplicationsComponent,
  ],
  templateUrl: './tag-management-page.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TagManagementPageComponent {
  private readonly api = inject(DamebooruService);
  private readonly toast = inject(ToastService);
  private readonly confirmService = inject(ConfirmService);

  readonly categoryOptions = CATEGORY_OPTIONS;

  tags = signal<ManagedTag[]>([]);
  tagsQuery = signal('');
  tagsPage = signal(1);
  readonly tagsPageSize = signal(50);
  tagsTotal = signal(0);
  readonly tagsSort = signal<DataTableSort<TagSortKey>>({ key: 'usages', direction: 'desc' });
  tagsTotalPages = computed(() => Math.max(1, Math.ceil(this.tagsTotal() / this.tagsPageSize())));

  tagColumns: DataTableColumn<ManagedTag, TagSortKey>[] = [
    { key: 'name', label: 'Name', sortable: true, value: row => row.name, cellClass: row => row.category === TagCategoryKind.General ? 'text-fg' : CATEGORY_TEXT_CLASSES[row.category] },
    { key: 'category', label: 'Category', sortable: true, value: row => this.getCategoryLabel(row.category), cellClass: () => 'text-fg-muted' },
    { key: 'usages', label: 'Usages', sortable: true, align: 'right', value: row => row.usages, cellClass: () => 'text-fg-muted tabular-nums' },
  ];

  createTagOpen = signal(false);
  createTagName = signal('');
  createTagCategory = signal(TagCategoryKind.General);

  editTag = signal<EditTagModel | null>(null);
  aliases = signal<string[]>([]);
  aliasDraft = signal('');
  aliasBusy = signal(false);
  private readonly mergeQuery$ = new Subject<string>();
  mergeTagSuggestions = this.searchTags(this.mergeQuery$, tag => tag.id !== this.editTag()?.id);

  implications = signal<TagImplications>({ implies: [], impliedBy: [] });
  implicationDraft = signal('');
  implicationBusy = signal(false);
  impliedByNames = computed(() => this.implications().impliedBy.map(tag => tag.name).join(', '));
  private readonly implicationQuery$ = new Subject<string>();
  implicationTagSuggestions = this.searchTags(
    this.implicationQuery$,
    tag => tag.id !== this.editTag()?.id && !this.implications().implies.some(implied => implied.id === tag.id),
  );


  constructor() {
    this.loadTags();
  }

  trackTagRow = (row: ManagedTag): number => row.id;

  onTagsSearch(query: string): void {
    this.tagsQuery.set(query);
    this.tagsPage.set(1);
    this.loadTags();
  }

  onTagsPageChange(page: number): void {
    this.tagsPage.set(page);
    this.loadTags();
  }

  onTagsSortChange(sort: DataTableSort<TagSortKey>): void {
    this.tagsSort.set(sort);
    this.tagsPage.set(1);
    this.loadTags();
  }

  openCreateTagModal(): void {
    this.createTagName.set('');
    this.createTagCategory.set(TagCategoryKind.General);
    this.createTagOpen.set(true);
  }

  closeCreateTagModal(): void {
    this.createTagOpen.set(false);
  }

  createTag(): void {
    const name = this.createTagName().trim().toLowerCase();
    if (!name) {
      this.toast.warning('Tag name is required');
      return;
    }

    this.api.createManagedTag(name, this.createTagCategory()).subscribe({
      next: () => {
        this.toast.success('Tag created');
        this.createTagOpen.set(false);
        this.loadTags();
      },
      error: err => this.toast.error(errorMessage('Failed to create tag', err)),
    });
  }

  openEditTagModal(tag: ManagedTag): void {
    this.editTag.set({
      id: tag.id,
      name: tag.name,
      category: tag.category,
      mergeTargetName: '',
      mergeTargetId: null,
    });
    this.mergeQuery$.next('');
    this.aliases.set([]);
    this.aliasDraft.set('');
    this.loadAliases(tag.id);
    this.implicationQuery$.next('');
    this.implications.set({ implies: [], impliedBy: [] });
    this.implicationDraft.set('');
    this.loadImplications(tag.id);
  }

  closeEditTagModal(): void {
    this.editTag.set(null);
  }

  updateEditTag(patch: Partial<EditTagModel>): void {
    this.editTag.update(model => (model ? { ...model, ...patch } : null));
  }

  saveTag(): void {
    const model = this.editTag();
    if (!model) return;

    const name = model.name.trim().toLowerCase();
    if (!name) {
      this.toast.warning('Tag name is required');
      return;
    }

    this.api.updateManagedTag(model.id, name, model.category).subscribe({
      next: () => {
        this.toast.success('Tag updated');
        this.editTag.set(null);
        this.loadTags();
      },
      error: err => this.toast.error(errorMessage('Failed to update tag', err)),
    });
  }

  onMergeQueryChange(query: string): void {
    this.mergeQuery$.next(query);
  }

  onMergeSelection(tag: ManagedTag): void {
    this.updateEditTag({ mergeTargetName: tag.name, mergeTargetId: tag.id });
  }

  mergeTag(): void {
    const model = this.editTag();
    if (!model) return;

    const targetId = model.mergeTargetId;
    if (!targetId) {
      this.toast.warning('Select a target tag from the suggestions');
      return;
    }

    if (targetId === model.id) {
      this.toast.warning('Source and target tags are the same');
      return;
    }

    this.api.mergeTag(model.id, targetId).subscribe({
      next: () => {
        this.toast.success('Tag merged');
        this.editTag.set(null);
        this.loadTags();
      },
      error: err => this.toast.error(errorMessage('Failed to merge tag', err)),
    });
  }

  addAlias(): void {
    const model = this.editTag();
    const name = this.aliasDraft().trim();
    if (!model || !name || this.aliasBusy()) return;

    this.aliasBusy.set(true);
    this.api.addTagAlias(model.id, name).subscribe({
      next: () => {
        this.aliasBusy.set(false);
        this.aliasDraft.set('');
        this.loadAliases(model.id);
      },
      error: err => {
        this.aliasBusy.set(false);
        this.toast.error(errorMessage('Failed to add alias', err));
      },
    });
  }

  removeAlias(name: string): void {
    const model = this.editTag();
    if (!model || this.aliasBusy()) return;

    this.aliasBusy.set(true);
    this.api.removeTagAlias(model.id, name).subscribe({
      next: () => {
        this.aliasBusy.set(false);
        this.aliases.update(aliases => aliases.filter(alias => alias !== name));
      },
      error: err => {
        this.aliasBusy.set(false);
        this.toast.error(errorMessage('Failed to remove alias', err));
      },
    });
  }

  onImplicationQueryChange(query: string): void {
    this.implicationQuery$.next(query);
  }

  addImplication(tag: ManagedTag): void {
    const model = this.editTag();
    if (!model || this.implicationBusy()) return;

    this.implicationBusy.set(true);
    this.api.addTagImplication(model.id, tag.id).subscribe({
      next: () => {
        this.implicationBusy.set(false);
        this.implicationDraft.set('');
        this.implicationQuery$.next('');
        this.loadImplications(model.id);
        this.loadTags();
      },
      error: err => {
        this.implicationBusy.set(false);
        this.toast.error(errorMessage('Failed to add implication', err));
      },
    });
  }

  removeImplication(tag: ManagedTag): void {
    const model = this.editTag();
    if (!model || this.implicationBusy()) return;

    this.implicationBusy.set(true);
    this.api.removeTagImplication(model.id, tag.id).subscribe({
      next: () => {
        this.implicationBusy.set(false);
        this.implications.update(current => ({ ...current, implies: current.implies.filter(implied => implied.id !== tag.id) }));
        this.loadTags();
      },
      error: err => {
        this.implicationBusy.set(false);
        this.toast.error(errorMessage('Failed to remove implication', err));
      },
    });
  }

  categoryClass(category: TagCategoryKind): string {
    return CATEGORY_TEXT_CLASSES[category];
  }

  deleteTagFromEdit(): void {
    const model = this.editTag();
    if (!model) return;

    this.confirmService.confirm({
      title: 'Delete Tag',
      message: `Delete tag "${model.name}"? This removes it from all posts.`,
      confirmText: 'Delete',
      variant: 'danger',
    }).subscribe(confirmed => {
      if (!confirmed) return;

      this.api.deleteManagedTag(model.id).subscribe({
        next: () => {
          this.toast.success('Tag deleted');
          this.editTag.set(null);
          this.loadTags();
        },
        error: err => this.toast.error(errorMessage('Failed to delete tag', err)),
      });
    });
  }

  getCategoryLabel(category: TagCategoryKind): string {
    return CATEGORY_OPTIONS.find(option => option.value === category)?.label ?? 'General';
  }

  private searchTags(query$: Observable<string>, include: (tag: ManagedTag) => boolean) {
    return toSignal(
      query$.pipe(
        switchMap(query => {
          if (!query) return of([] as ManagedTag[]);
          return this.api.getManagedTags(query, 0, 10).pipe(
            map(result => result.results.filter(include)),
            catchError(() => of([] as ManagedTag[])),
          );
        }),
      ),
      { initialValue: [] as ManagedTag[] },
    );
  }

  private loadImplications(tagId: number): void {
    this.api.getTagImplications(tagId).subscribe({
      next: implications => {
        if (this.editTag()?.id === tagId) {
          this.implications.set(implications);
        }
      },
      error: err => this.toast.error(errorMessage('Failed to load implications', err)),
    });
  }

  private loadAliases(tagId: number): void {
    this.api.getTagAliases(tagId).subscribe({
      next: aliases => {
        if (this.editTag()?.id === tagId) {
          this.aliases.set(aliases);
        }
      },
      error: err => this.toast.error(errorMessage('Failed to load aliases', err)),
    });
  }

  private loadTags(): void {
    const offset = (this.tagsPage() - 1) * this.tagsPageSize();
    const sort = this.tagsSort();
    this.api.getManagedTags(this.tagsQuery(), offset, this.tagsPageSize(), sort.key, sort.direction).subscribe({
      next: result => {
        this.tags.set(result.results);
        this.tagsTotal.set(result.total);
      },
      error: () => {
        this.toast.error('Failed to load tags');
      },
    });
  }
}
