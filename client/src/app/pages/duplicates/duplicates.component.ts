import { ChangeDetectionStrategy, Component, DestroyRef, HostListener, LOCALE_ID, computed, effect, inject, signal } from '@angular/core';
import { CommonModule, formatNumber } from '@angular/common';
import { RouterLink } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { type Observable } from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { DamebooruService } from '@services/api/damebooru/damebooru.service';
import {
  type DuplicateGroup,
  type ExactDuplicateCluster,
  type ExactDuplicateFile,
  type DuplicatePostFile,
  type DuplicatePost,
  type ExcludedFile,
  type SuggestedPair,
} from '@models';
import { IconComponent } from '@shared/components/icon/icon.component';
import { FileNamePipe } from '@shared/pipes/file-name.pipe';
import { FileSizePipe } from '@shared/pipes/file-size.pipe';
import { DimensionsPipe } from '@shared/pipes/dimensions.pipe';
import { DateTimePipe } from '@shared/pipes/date-time.pipe';
import { formatPathForDisplay, getFileFormat, getFileNameFromPath, showMissingImage } from '@shared/utils/utils';
import { ConfirmService } from '@services/confirm.service';
import { ToastService } from '@services/toast.service';
import { TabsComponent } from '@shared/components/tabs/tabs.component';
import { TabComponent } from '@shared/components/tabs/tab.component';
import { ButtonDirective, TooltipDirective, MenuDirective, MenuItemDirective } from '@shared/directives';
import { CdkMenuTrigger } from '@angular/cdk/menu';
import { DisplayPathPipe } from '@shared/pipes/display-path.pipe';
import { PaginatorComponent } from '@shared/components/paginator/paginator.component';
import { PostPreviewOverlayComponent } from '@shared/components/post-preview-overlay/post-preview-overlay.component';
import { PostHoverPreview } from '@shared/components/post-preview-overlay/post-hover-preview';
import { DuplicateCompareOverlayComponent, type DuplicateComparePost, type MergeRequest, type PreviousDecision } from '@shared/components/duplicate-compare/duplicate-compare-overlay.component';
import { areVariants, getBestQualityPost, getPostFilePlacementLabel } from '@shared/components/duplicate-compare/duplicate-posts';
import { type DuplicateDecision, DuplicateDecisionService } from '@services/duplicate-decision.service';
import { PendingMergeService } from '@services/pending-merge.service';
import { PageComponent } from '@shared/components/page/page.component';

type DuplicateViewFilter = 'same-folder' | 'different-folder';

interface VisibleDuplicatePost {
  id: number;
  libraryId: number;
  libraryName: string;
  relativePath: string;
  width: number | null;
  height: number | null;
  sizeBytes: number;
  fileModifiedDate: string;
  contentHash: string;
  /** Already marked as a variant of another post in the group. */
  isKnownVariant: boolean;
  variantGroupId: number | null;
  files: DuplicatePostFile[];
  contentType?: string;
}

interface SavedDecision {
  message: string;
  undo: () => void;
}

interface ExactClusterFileView {
  file: ExactDuplicateFile;
  /** Whatever tells the copies apart: the file name, or the folder if the name is the cluster's title. */
  label: string;
  /** The folder, unless it's already the label or shared by the whole cluster. */
  folder: string | null;
}

interface ExactClusterView {
  contentHash: string;
  /** The file name most copies share, if a majority does. */
  title: string | null;
  /** The folder holding every copy, if there's only one. */
  commonFolder: string | null;
  postId: number;
  width: number | null;
  height: number | null;
  sizeBytes: number;
  folderCount: number;
  hasSameFolderDuplicates: boolean;
  files: ExactClusterFileView[];
}

interface VisibleDuplicateGroup {
  key: string;
  similarityPercent: number | null;
  posts: VisibleDuplicatePost[];
  suggestedPairs: SuggestedPair[];
  /** Folder segments every file in the group shares; shown once in the header and left out of the tiles. */
  commonFolder: string[];
  spansLibraries: boolean;
}

@Component({
  selector: 'app-duplicates-page',
  standalone: true,
  imports: [IconComponent, PageComponent, CommonModule, FormsModule, RouterLink, DisplayPathPipe, FileNamePipe, FileSizePipe, DateTimePipe, DimensionsPipe, TabsComponent, TabComponent, ButtonDirective, TooltipDirective, CdkMenuTrigger, MenuDirective, MenuItemDirective, PaginatorComponent, PostPreviewOverlayComponent, DuplicateCompareOverlayComponent],
  providers: [PostHoverPreview],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './duplicates.component.html',
})
export class DuplicatesPageComponent {
  private readonly damebooru = inject(DamebooruService);
  private readonly confirmService = inject(ConfirmService);
  private readonly decisions = inject(DuplicateDecisionService);
  private readonly pendingMerge = inject(PendingMergeService);
  private readonly toast = inject(ToastService);
  private readonly locale = inject(LOCALE_ID);
  readonly hoverPreview = inject(PostHoverPreview);
  groups = signal<DuplicateGroup[]>([]);
  exactClusters = signal<ExactDuplicateCluster[]>([]);

  variantGroups = signal<DuplicateGroup[]>([]);

  /** Posts picked in the review groups. A group's actions apply to its picked posts, or to all of them if none are picked. */
  private readonly selectedPostIds = signal<ReadonlySet<number>>(new Set());
  /** The group where "Keep one" was clicked, until the user picks which post to keep. */
  readonly choosingKeeperKey = signal<string | null>(null);

  excludedFiles = signal<ExcludedFile[]>([]);

  private readonly exactFilterChoice = signal<DuplicateViewFilter | null>(null);
  /** Same-folder copies are the actionable kind, so they're shown first unless there are none. */
  readonly exactViewFilter = computed<DuplicateViewFilter>(() => this.exactFilterChoice()
    ?? (this.exactClusters().some(cluster => cluster.hasSameFolderDuplicates) ? 'same-folder' : 'different-folder'));
  /** Set while a decision is being saved and the groups are reloading. */
  readonly isDeciding = signal(false);
  /** The last decision, if it was saved right away and can be taken back. */
  private readonly savedDecision = signal<SavedDecision | null>(null);
  readonly previousDecision = computed<PreviousDecision | null>(() => {
    const pending = this.pendingMerge.pending();
    const saved = this.savedDecision();
    return pending ?? (saved && { message: saved.message, endsAt: null });
  });
  private readonly comparePostIds = signal<ReadonlySet<number>>(new Set());
  readonly visiblePageSize = 25;
  exactPage = signal(1);
  visiblePage = signal(1);
  readonly variantPageSize = 60;
  variantPage = signal(1);
  private exactTabInitialized = false;
  private reviewTabInitialized = false;
  private variantsTabInitialized = false;
  private excludedTabInitialized = false;

  constructor() {
    effect(() => this.pendingMerge.shownOnPage.set(this.compareGroup() !== null));
    inject(DestroyRef).onDestroy(() => this.pendingMerge.shownOnPage.set(false));

    // The review groups already hide the merged posts, and reloading them would reset the zoom of an open comparison.
    this.pendingMerge.saved.pipe(takeUntilDestroyed()).subscribe(() => this.reloadOtherTabs());
    this.pendingMerge.undone.pipe(takeUntilDestroyed()).subscribe(({ keeper, removed }) => {
      if (this.compareIndex() >= 0) {
        this.comparePostIds.set(new Set([keeper, ...removed].map(post => post.id)));
      }
    });
  }

  onExactTabInit() {
    if (this.exactTabInitialized) {
      return;
    }

    this.exactTabInitialized = true;
    this.loadExactClusters();
  }

  onReviewTabInit() {
    if (this.reviewTabInitialized) {
      return;
    }

    this.reviewTabInitialized = true;
    this.loadGroups();
  }

  onVariantsTabInit() {
    if (this.variantsTabInitialized) {
      return;
    }

    this.variantsTabInitialized = true;
    this.loadVariantGroups();
  }

  onExcludedTabInit() {
    if (this.excludedTabInitialized) {
      return;
    }

    this.excludedTabInitialized = true;
    this.loadExcludedFiles();
  }

  onExactViewFilterChange(filter: DuplicateViewFilter) {
    this.exactFilterChoice.set(filter);
    this.exactPage.set(1);
  }

  readonly visibleGroups = computed<VisibleDuplicateGroup[]>(() => {
    const removedIds = this.pendingMerge.removedPostIds();
    return this.groups().flatMap(group => withoutPosts(group, removedIds) ?? []).map(group => {
      const files = group.posts.flatMap(post => this.getDuplicatePostFiles(post));
      const spansLibraries = new Set(files.map(file => file.libraryId)).size > 1;

      return {
        commonFolder: spansLibraries ? [] : getCommonPrefix(files.map(file => splitPath(file.relativePath).slice(0, -1))),
        spansLibraries,
        key: group.posts.map(post => post.id).join('-'),
        similarityPercent: group.similarityPercent,
        suggestedPairs: group.suggestedPairs,
        posts: group.posts.map(post => ({
          id: post.id,
          libraryId: post.libraryId,
          libraryName: post.libraryName,
          relativePath: post.relativePath,
          width: post.width,
          height: post.height,
          sizeBytes: post.sizeBytes,
          fileModifiedDate: post.fileModifiedDate,
          contentHash: post.contentHash,
          isKnownVariant: group.posts.some(other => other.id !== post.id && areVariants(other, post)),
          variantGroupId: post.variantGroupId,
          files: this.getDuplicatePostFiles(post),
          contentType: post.contentType,
        })),
      };
    });
  });

  readonly filteredExactClusters = computed(() => this.exactClusters().filter(cluster => {
    const filter = this.exactViewFilter();
    return filter === 'same-folder' ? cluster.hasSameFolderDuplicates : cluster.hasCrossFolderDuplicates;
  }));

  readonly exactFilterOptions = computed(() => {
    const clusters = this.exactClusters();
    const option = (value: DuplicateViewFilter, label: string, description: string, matching: ExactDuplicateCluster[]) => ({
      value,
      label,
      setCount: matching.length,
      tooltip: `${description} (${formatNumber(matching.reduce((sum, cluster) => sum + cluster.fileCount, 0), this.locale)} files)`,
    });
    return [
      option('same-folder', 'Same folder', 'Sets with copies in the same folder', clusters.filter(cluster => cluster.hasSameFolderDuplicates)),
      option('different-folder', 'Across folders', 'Sets with copies across folders', clusters.filter(cluster => cluster.hasCrossFolderDuplicates)),
    ];
  });

  readonly exactTotalPages = computed(() =>
    Math.max(1, Math.ceil(this.filteredExactClusters().length / this.visiblePageSize)));

  readonly exactCurrentPage = computed(() =>
    Math.min(this.exactPage(), this.exactTotalPages()));

  readonly pagedExactClusters = computed<ExactClusterView[]>(() => {
    const start = (this.exactCurrentPage() - 1) * this.visiblePageSize;
    return this.filteredExactClusters().slice(start, start + this.visiblePageSize).map(toExactClusterView);
  });

  readonly visibleStats = computed(() => {
    const groups = this.visibleGroups();
    return {
      groupCount: groups.length,
      postCount: groups.reduce((sum, group) => sum + group.posts.length, 0),
    };
  });

  readonly visibleTotalPages = computed(() =>
    Math.max(1, Math.ceil(this.visibleStats().groupCount / this.visiblePageSize)));

  readonly visibleCurrentPage = computed(() =>
    Math.min(this.visiblePage(), this.visibleTotalPages()));

  readonly pagedVisibleGroups = computed(() => {
    const start = (this.visibleCurrentPage() - 1) * this.visiblePageSize;
    return this.visibleGroups().slice(start, start + this.visiblePageSize);
  });

  private readonly compareIndex = computed(() => {
    const postIds = this.comparePostIds();
    return this.visibleGroups().findIndex(group => group.posts.some(post => postIds.has(post.id)));
  });

  readonly compareGroup = computed(() => this.visibleGroups()[this.compareIndex()] ?? null);
  readonly compareProgress = computed(() => `${this.compareIndex() + 1} of ${this.visibleGroups().length}`);

  readonly variantTotalPages = computed(() =>
    Math.max(1, Math.ceil(this.variantGroups().length / this.variantPageSize)));

  readonly variantCurrentPage = computed(() =>
    Math.min(this.variantPage(), this.variantTotalPages()));

  readonly pagedVariantGroups = computed(() => {
    const start = (this.variantCurrentPage() - 1) * this.variantPageSize;
    return this.variantGroups().slice(start, start + this.variantPageSize);
  });

  getVisibleGroupCount(): number {
    return this.visibleStats().groupCount;
  }

  getVisiblePostCount(): number {
    return this.visibleStats().postCount;
  }

  getExactClusterCount(): number {
    return this.filteredExactClusters().length;
  }

  openCompareGroup(group: VisibleDuplicateGroup): void {
    this.choosingKeeperKey.set(null);
    this.hoverPreview.close();
    this.comparePostIds.set(new Set(group.posts.map(post => post.id)));
  }

  skipCompareGroup(): void {
    this.compareGroupAt(this.compareIndex() + 1);
  }

  private compareGroupAt(index: number): void {
    const group = this.visibleGroups().at(index);
    if (group) {
      this.openCompareGroup(group);
    } else {
      this.closeCompareGroup();
      this.toast.success('Reached the end of the review queue.');
      const saved = this.savedDecision();
      if (saved) {
        this.toastWithUndo(saved);
      }
    }
  }

  /** Moves on to the group that took the compared one's place, if that one is gone from the queue. */
  private leaveFinishedGroup(comparedIndex: number): void {
    if (comparedIndex >= 0 && this.compareIndex() < 0) {
      this.compareGroupAt(comparedIndex);
    }
  }

  closeCompareGroup(): void {
    this.comparePostIds.set(new Set());
  }

  isPostSelected(post: VisibleDuplicatePost): boolean {
    return this.selectedPostIds().has(post.id);
  }

  togglePostSelection(post: VisibleDuplicatePost) {
    this.selectedPostIds.update(ids => {
      const next = new Set(ids);
      if (!next.delete(post.id)) {
        next.add(post.id);
      }
      return next;
    });
  }

  getSelectedCount(group: VisibleDuplicateGroup): number {
    return group.posts.filter(post => this.isPostSelected(post)).length;
  }

  getTargetPosts(group: VisibleDuplicateGroup): VisibleDuplicatePost[] {
    const selected = group.posts.filter(post => this.isPostSelected(post));
    return selected.length > 0 ? selected : group.posts;
  }

  isBestTarget(group: VisibleDuplicateGroup, post: VisibleDuplicatePost): boolean {
    return getBestQualityPost(this.getTargetPosts(group))?.id === post.id;
  }

  /** Why the group's posts can't be merged into one, or null if they can. */
  getMergeBlocker(group: VisibleDuplicateGroup): string | null {
    const targets = this.getTargetPosts(group);
    if (targets.length < 2) {
      return 'Select at least two posts';
    }

    return targets.some(post => targets.some(other => other.id !== post.id && areVariants(other, post)))
      ? 'Some of these are marked as variants of each other. Select only the copies'
      : null;
  }

  onKeepPost(group: VisibleDuplicateGroup, keeper: VisibleDuplicatePost) {
    const removed = this.getTargetPosts(group).filter(post => post.id !== keeper.id);
    this.decisions.merge(keeper, removed).subscribe(decision => this.decide(decision));
  }

  onMergeCompared(request: MergeRequest) {
    const comparedIndex = this.compareIndex();
    this.savedDecision.set(null);
    this.pendingMerge.schedule(request);
    this.visiblePage.set(this.visibleCurrentPage());
    this.leaveFinishedGroup(comparedIndex);
  }

  onMarkVariants(posts: DuplicateComparePost[]) {
    this.decide(this.decisions.markVariants(posts));
  }

  onMarkNotRelated(posts: DuplicateComparePost[], otherPosts: DuplicateComparePost[]) {
    this.decide(this.decisions.markNotRelated(posts, otherPosts));
  }

  /** Saves a decision and reloads the groups. If the compared group is finished, the next one takes its place. */
  private decide({ save, successMessage, failureMessage, postIds, undo }: DuplicateDecision) {
    this.isDeciding.set(true);
    this.savedDecision.set(null);
    save.subscribe({
      next: () => {
        this.reloadDuplicatesAndExcluded();
        if (!undo) {
          this.toast.success(successMessage);
          return;
        }

        const saved = { message: successMessage, undo: () => this.undoDecision(undo, postIds) };
        this.savedDecision.set(saved);
        if (!this.compareGroup()) {
          this.toastWithUndo(saved);
        }
      },
      error: () => {
        this.reloadDuplicatesAndExcluded();
        this.toast.error(failureMessage);
      }
    });
  }

  undoPreviousDecision() {
    if (this.pendingMerge.pending()) {
      this.pendingMerge.undo();
    } else {
      this.savedDecision()?.undo();
    }
  }

  private toastWithUndo({ message, undo }: SavedDecision) {
    this.toast.success(message, undefined, { label: 'Undo', run: undo });
  }

  private undoDecision(undo: Observable<void>, postIds: number[]) {
    this.isDeciding.set(true);
    this.savedDecision.set(null);
    undo.subscribe({
      next: () => {
        this.reloadDuplicatesAndExcluded(postIds);
        this.toast.success('Back in review.');
      },
      error: () => {
        this.isDeciding.set(false);
        this.toast.error('Failed to undo.');
      }
    });
  }

  resetNotRelated() {
    this.confirmService.confirm({
      title: 'Reset Not Related',
      message: 'Forget every "not related" decision? Those posts can be suggested again the next time Find Duplicates runs.',
      confirmText: 'Reset',
      variant: 'warning',
    }).subscribe(confirmed => {
      if (!confirmed) return;

      this.damebooru.resetNotRelated().subscribe({
        next: result => this.toast.success(`Reset ${result.removed} pair(s).`),
        error: () => this.toast.error('Failed to reset the decisions.')
      });
    });
  }

  onExcludePost(post: DuplicateComparePost) {
    this.decisions.exclude(post).subscribe(decision => this.decide(decision));
  }

  onDeletePost(post: DuplicateComparePost) {
    this.decisions.delete(post).subscribe(decision => this.decide(decision));
  }

  onExcludeExactFile(file: ExactDuplicateFile) {
    this.confirmService.confirm({
      title: 'Exclude File',
      message: `Exclude "${getFileNameFromPath(file.relativePath)}" from the board? The file will remain on disk and will not be imported again.`,
      confirmText: 'Exclude',
      variant: 'warning',
    }).subscribe(confirmed => {
      if (!confirmed) return;

      this.damebooru.excludeExactDuplicateFile(file.postFileId).subscribe({
        next: () => {
          this.reloadDuplicatesAndExcluded();
          this.toast.success('Exact duplicate file excluded.');
        },
        error: () => this.toast.error('Failed to exclude exact duplicate file.')
      });
    });
  }

  onDeleteExactFile(file: ExactDuplicateFile) {
    this.confirmService.confirm({
      title: 'Delete File',
      message: `Delete "${getFileNameFromPath(file.relativePath)}" from disk and remove it from the board?`,
      confirmText: 'Delete',
      variant: 'danger',
    }).subscribe(confirmed => {
      if (!confirmed) return;

      this.damebooru.deleteExactDuplicateFile(file.postFileId).subscribe({
        next: () => {
          this.reloadDuplicatesAndExcluded();
          this.toast.success('Exact duplicate file deleted.');
        },
        error: () => this.toast.error('Failed to delete exact duplicate file.')
      });
    });
  }

  getVariantGroupCount(): number {
    return this.variantGroups().length;
  }

  getVariantPostCount(): number {
    return this.variantGroups().reduce((sum, group) => sum + group.posts.length, 0);
  }

  loadVariantGroups() {
    this.damebooru.getVariantGroups().subscribe({
      next: (groups) => {
        this.variantGroups.set(groups);
        this.variantPage.set(Math.min(this.variantPage(), this.variantTotalPages()));
      },
      error: () => void 0
    });
  }

  returnVariantsToReview(posts: DuplicatePost[]) {
    this.isDeciding.set(true);
    this.damebooru.returnVariantsToReview(posts.map(post => post.id)).subscribe({
      next: () => {
        this.reloadDuplicatesAndExcluded();
        this.isDeciding.set(false);
        this.toast.success('Back in review.');
      },
      error: () => {
        this.isDeciding.set(false);
        this.toast.error('Failed to move the posts back to review.');
      }
    });
  }

  trackVisibleGroup(_: number, group: VisibleDuplicateGroup) {
    return group.key;
  }

  trackVisiblePost(_: number, post: VisibleDuplicatePost) {
    return post.id;
  }

  onVisiblePageChange(page: number) {
    this.visiblePage.set(page);
  }

  onExactPageChange(page: number) {
    this.exactPage.set(page);
  }

  onVariantPageChange(page: number) {
    this.variantPage.set(page);
  }

  /** Reloads the review groups. If a comparison is open, it switches to the group with `comparePostIds`. */
  loadGroups(comparePostIds?: number[]) {
    this.damebooru.getDuplicateGroups().subscribe({
      next: (groups) => {
        const comparedIndex = this.compareIndex();
        this.groups.set(groups);
        if (comparedIndex >= 0 && comparePostIds) {
          this.comparePostIds.set(new Set(comparePostIds));
        }
        this.selectedPostIds.set(new Set());
        this.choosingKeeperKey.set(null);
        this.visiblePage.set(Math.min(this.visiblePage(), this.visibleTotalPages()));
        this.leaveFinishedGroup(comparedIndex);
        this.isDeciding.set(false);
      },
      error: () => this.isDeciding.set(false)
    });
  }

  loadExactClusters() {
    this.damebooru.getExactDuplicateClusters().subscribe({
      next: (clusters) => {
        this.exactClusters.set(clusters);
        this.exactPage.set(Math.min(this.exactPage(), this.exactTotalPages()));
      },
      error: () => void 0
    });
  }

  loadExcludedFiles() {
    this.damebooru.getExcludedFiles().subscribe({
      next: (files) => {
        this.excludedFiles.set(files);
      },
      error: () => void 0
    });
  }

  onExcludedRowClick(file: ExcludedFile) {
    this.confirmService.confirm({
      title: 'Restore Excluded File',
      message: `Remove "${getFileNameFromPath(file.relativePath)}" from the exclusion list? It will be re-imported on the next scan.`,
      confirmText: 'Restore',
      variant: 'warning',
    }).subscribe(confirmed => {
      if (!confirmed) return;

      this.damebooru.unexcludeFile(file.id).subscribe({
        next: () => {
          this.excludedFiles.update(files => files.filter(current => current.id !== file.id));
          this.toast.success('File removed from exclusion list.');
        },
        error: () => this.toast.error('Failed to restore file.')
      });
    });
  }

  clearAllExcludedFiles() {
    const count = this.excludedFiles().length;
    if (count === 0) {
      return;
    }

    this.confirmService.confirm({
      title: 'Remove All Exclusions',
      message: `Remove all ${count} exclusions? Files will be re-imported on the next scan.`,
      confirmText: 'Remove All',
      variant: 'danger',
    }).subscribe(confirmed => {
      if (!confirmed) return;

      this.damebooru.clearExcludedFiles().subscribe({
        next: (result) => {
          this.excludedFiles.set([]);
          this.toast.success(`Removed ${result.removed} exclusion(s).`);
        },
        error: () => this.toast.error('Failed to remove exclusions.')
      });
    });
  }

  getExcludedFileContentUrl(file: ExcludedFile): string {
    return this.damebooru.getExcludedFileContentUrl(file.id);
  }

  getThumbnailUrl(post: Pick<VisibleDuplicatePost, 'contentHash'>): string {
    return this.damebooru.getThumbnailUrl(post.contentHash);
  }

  trackPostFile(_: number, file: DuplicatePostFile): string {
    return file.postFileId > 0 ? `${file.postFileId}` : `${file.libraryId}:${file.relativePath}`;
  }

  getDisplayedPostFiles(post: VisibleDuplicatePost): DuplicatePostFile[] {
    return post.files.slice(0, 3);
  }

  getHiddenPostFileCount(post: VisibleDuplicatePost): number {
    return Math.max(0, post.files.length - 3);
  }

  /** Splits a tile's file into its folder below the group's common folder (null when there is none) and its name. */
  getGroupFileParts(group: VisibleDuplicateGroup, file: DuplicatePostFile): { folder: string | null; name: string } {
    const segments = splitPath(file.relativePath);
    const folder = segments.slice(group.commonFolder.length, -1);
    if (group.spansLibraries) {
      folder.unshift(file.libraryName || `Library #${file.libraryId}`);
    }
    return { folder: folder.length > 0 ? folder.join(' / ') : null, name: segments[segments.length - 1] ?? file.relativePath };
  }

  getFormat(post: VisibleDuplicatePost): string {
    return getFileFormat(post.relativePath, post.contentType);
  }

  readonly getPostFilePlacementLabel = getPostFilePlacementLabel;

  readonly onImageError = showMissingImage;

  @HostListener('document:keydown.escape')
  onEscapeKey() {
    this.hoverPreview.close();
  }

  private getDuplicatePostFiles(post: DuplicatePost): DuplicatePostFile[] {
    if (post.files?.length > 0) {
      return post.files;
    }

    return [{
      postFileId: 0,
      libraryId: post.libraryId,
      libraryName: post.libraryName,
      relativePath: post.relativePath,
    }];
  }

  private reloadDuplicatesAndExcluded(comparePostIds?: number[]) {
    if (this.reviewTabInitialized) {
      this.loadGroups(comparePostIds);
    }

    this.reloadOtherTabs();
  }

  private reloadOtherTabs() {
    if (this.exactTabInitialized) {
      this.loadExactClusters();
    }

    if (this.variantsTabInitialized) {
      this.loadVariantGroups();
    }

    if (this.excludedTabInitialized) {
      this.loadExcludedFiles();
    }
  }
}

/** The group without the given posts and any posts that were only similar to them, or null if nothing is left to review. */
function withoutPosts(group: DuplicateGroup, removedIds: ReadonlySet<number>): DuplicateGroup | null {
  if (!group.posts.some(post => removedIds.has(post.id))) {
    return group;
  }

  const suggestedPairs = group.suggestedPairs.filter(pair => !removedIds.has(pair.postAId) && !removedIds.has(pair.postBId));
  if (suggestedPairs.length === 0) {
    return null;
  }

  const pairedIds = new Set(suggestedPairs.flatMap(pair => [pair.postAId, pair.postBId]));
  return {
    posts: group.posts.filter(post => pairedIds.has(post.id)),
    suggestedPairs,
    similarityPercent: suggestedPairs[suggestedPairs.length - 1].similarityPercent,
  };
}

function splitPath(path: string): string[] {
  return path.split(/[/\\]/).filter(segment => segment.length > 0);
}

function getCommonPrefix(paths: string[][]): string[] {
  if (paths.length === 0) {
    return [];
  }

  const [first, ...rest] = paths;
  let length = 0;
  while (length < first.length && rest.every(path => path[length] === first[length])) {
    length++;
  }
  return first.slice(0, length);
}

function toExactClusterView(cluster: ExactDuplicateCluster): ExactClusterView {
  const entries = cluster.folders.flatMap(folder => folder.files.map(file => ({
    file,
    folder,
    name: getFileNameFromPath(file.relativePath),
  })));

  const nameCounts = new Map<string, number>();
  for (const entry of entries) {
    nameCounts.set(entry.name, (nameCounts.get(entry.name) ?? 0) + 1);
  }
  const [topName, topCount] = [...nameCounts].reduce((best, current) => current[1] > best[1] ? current : best);
  const title = topCount * 2 > entries.length ? topName : null;
  const spansLibraries = new Set(cluster.folders.map(folder => folder.libraryId)).size > 1;

  const getFolderLabel = (folder: ExactDuplicateCluster['folders'][number]) => {
    const label = formatPathForDisplay(folder.folderPath) || '(library root)';
    return spansLibraries ? `${folder.libraryName} / ${label}` : label;
  };

  const first = entries[0].file;
  const commonFolder = cluster.folders.length === 1 ? getFolderLabel(cluster.folders[0]) : null;
  return {
    contentHash: cluster.contentHash,
    title,
    commonFolder,
    postId: first.postId,
    width: first.width,
    height: first.height,
    sizeBytes: first.sizeBytes,
    folderCount: cluster.folderCount,
    hasSameFolderDuplicates: cluster.hasSameFolderDuplicates,
    files: entries.map(({ file, folder, name }) => {
      const folderLabel = getFolderLabel(folder);
      return name === title
        ? { file, label: folderLabel, folder: null }
        : { file, label: name, folder: commonFolder ? null : folderLabel };
    }),
  };
}
