import {
  Component,
  inject,
  input,
  ChangeDetectionStrategy,
  signal,
  effect,
  DestroyRef,
  computed,
  viewChild,
  untracked,
  type ElementRef,
} from "@angular/core";
import { CommonModule, DOCUMENT } from "@angular/common";
import { RouterLink, Router } from "@angular/router";
import { CdkMenuTrigger } from "@angular/cdk/menu";
import {
  type Observable,
  Subject,
  filter,
  fromEvent,
  switchMap,
  catchError,
  of,
  map,
  finalize,
  tap,
} from "rxjs";
import {
  toSignal,
  takeUntilDestroyed,
} from "@angular/core/rxjs-interop";

import { DamebooruService } from "@services/api/damebooru/damebooru.service";
import { ImagePreloadService } from "@services/image-preload.service";
import { SettingsService } from "@services/settings.service";
import { StorageService, STORAGE_KEYS } from "@services/storage.service";
import { ToastService } from "@services/toast.service";
import { IconComponent } from "@shared/components/icon/icon.component";
import { TagPipe } from "@shared/pipes/escape-tag.pipe";
import { escapeTagName, getFileFormat, getMediaType } from "@shared/utils/utils";
import { describeSourceUrl } from "@shared/utils/source-url";
import {
  type DamebooruPostDto,
  type DamebooruPostsAroundDto,
  type PostAroundDto,
  type FolderPostOrder,
  type DamebooruTagDto,
  type RelatedPost,
  type RelatedPosts,
  TagCategoryKind,
  BooruMatchStatus,
  BooruSearchOutcome,
  type PostAutoTagStatus,
  type PostBooruMatch,
  type PostBooruSearch,
  type AiTagPreview,
  type BetterCopy,
  PostRating,
  PostRatingSource,
  PostTagSource,
} from "@models";
import { AutocompleteComponent } from "@shared/components/autocomplete/autocomplete.component";
import { ProgressiveImageComponent } from "@shared/components/progressive-image/progressive-image.component";
import { MiddleEllipsisComponent } from '@shared/components/middle-ellipsis/middle-ellipsis.component';
import { PostTagSourcesComponent } from '@shared/components/post-tag-sources/post-tag-sources.component';
import { ZoomPanContainerComponent } from "@shared/components/zoom-pan-container/zoom-pan-container.component";
import { TabComponent } from "@shared/components/tabs/tab.component";
import { TabsComponent } from "@shared/components/tabs/tabs.component";
import { ModalComponent } from "@shared/components/modal/modal.component";
import { ButtonDirective, InputDirective, TooltipDirective, MenuDirective, MenuItemDirective } from "@shared/directives";
import { HotkeysService } from "@services/hotkeys.service";
import { AppLinks } from "@app/app.paths";
import { PostEditService } from "./post-edit.service";
import { FileSizePipe } from "@shared/pipes/file-size.pipe";
import { DimensionsPipe } from "@shared/pipes/dimensions.pipe";
import { FileNamePipe } from "@shared/pipes/file-name.pipe";
import { DateTimePipe } from "@shared/pipes/date-time.pipe";
import { errorMessage } from "@shared/utils/http-error";
import { ConfirmService } from "@services/confirm.service";
import { getAutoTagProviderLabel } from "@shared/utils/auto-tag-provider";
import { type DuplicateDecision, DuplicateDecisionService } from "@services/duplicate-decision.service";
import { PendingMergeService } from "@services/pending-merge.service";
import { DuplicateCompareOverlayComponent, type DuplicateCompareGroup, type DuplicateComparePost, type MergeRequest } from "@shared/components/duplicate-compare/duplicate-compare-overlay.component";
import { BetterCopyModalComponent } from "./better-copy-modal.component";

type NavigationFetchDirection = "initial" | "previous" | "next";

type NavigationPost = DamebooruPostDto & Omit<PostAroundDto, "post">;

const RATING_OPTIONS: { label: string; value: PostRating | null }[] = [
  { label: "Unrated", value: null },
  { label: "General", value: PostRating.General },
  { label: "Sensitive", value: PostRating.Sensitive },
  { label: "Questionable", value: PostRating.Questionable },
  { label: "Explicit", value: PostRating.Explicit },
];

const RATING_SOURCE_TAG_SOURCES: Record<PostRatingSource, PostTagSource> = {
  [PostRatingSource.Ai]: PostTagSource.Ai,
  [PostRatingSource.Gelbooru]: PostTagSource.Gelbooru,
  [PostRatingSource.Danbooru]: PostTagSource.Danbooru,
  [PostRatingSource.Manual]: PostTagSource.Manual,
};

@Component({
  selector: "app-post-detail",
  imports: [
    IconComponent,
    DuplicateCompareOverlayComponent,
    DimensionsPipe,
    CdkMenuTrigger,
    MenuDirective,
    MenuItemDirective,
    CommonModule,
    DateTimePipe,
    RouterLink,
    TagPipe,
    AutocompleteComponent,
    ProgressiveImageComponent,
    MiddleEllipsisComponent,
    PostTagSourcesComponent,
    ZoomPanContainerComponent,
    TabsComponent,
    TabComponent,
    ModalComponent,
    ButtonDirective,
    InputDirective,
    TooltipDirective,
    FileSizePipe,
    FileNamePipe,
    BetterCopyModalComponent,
  ],
  providers: [PostEditService],
  templateUrl: "./post-detail.component.html",
  styleUrl: "./post-detail.component.css",
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PostDetailComponent {
  private readonly damebooru = inject(DamebooruService);
  private readonly router = inject(Router);
  private readonly hotkeys = inject(HotkeysService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly document = inject(DOCUMENT);
  private readonly imagePreloadService = inject(ImagePreloadService);
  private readonly settingsService = inject(SettingsService);
  private readonly toastService = inject(ToastService);
  private readonly storage = inject(StorageService);
  private readonly editService = inject(PostEditService);

  readonly appLinks = AppLinks;

  // Video settings from user preferences
  readonly autoPlayVideos = this.settingsService.autoPlayVideos;
  readonly startVideosMuted = this.settingsService.startVideosMuted;

  id = input.required<string>();
  query = input<string | null>("");
  explorerLibraryId = input<string | null>(null);
  explorerPath = input<string | null>(null);
  explorerOrder = input<string | null>(null);

  readonly activeExplorerLibraryId = computed(() =>
    this.parsePositiveInt(this.explorerLibraryId()),
  );
  readonly activeExplorerPath = computed(() =>
    this.normalizeExplorerPath(this.explorerPath()),
  );
  readonly activeExplorerOrder = computed<FolderPostOrder>(() =>
    this.explorerOrder() === "Name" ? "Name" : "Date",
  );
  readonly isBrowsingFolderByName = computed(() =>
    this.activeExplorerLibraryId() !== null && this.activeExplorerOrder() === "Name",
  );
  readonly detailQueryParams = computed(() => ({
    query: this.query() || null,
    explorerLibraryId: this.activeExplorerLibraryId() ?? null,
    explorerPath: this.activeExplorerPath() || null,
    explorerOrder: this.activeExplorerOrder() === "Name" ? "Name" : null,
  }));

  sidebarCollapsed = signal(false);
  readonly detailsCollapsed = signal(this.storage.getJson<boolean>(STORAGE_KEYS.POST_DETAILS_COLLAPSED) ?? false);
  /** Matches Tailwind's 2xl breakpoint, which the column widths in the template use. */
  private readonly twoColumnMedia = window.matchMedia("(min-width: 96rem)");
  /** Tags on the left and details on the right, instead of one tabbed sidebar. */
  readonly twoColumns = toSignal(
    fromEvent(this.twoColumnMedia, "change").pipe(map(() => this.twoColumnMedia.matches)),
    { initialValue: this.twoColumnMedia.matches },
  );
  readonly sourcesExpanded = signal(true);
  readonly showSources = computed(() => !this.twoColumns() || this.sourcesExpanded());
  readonly autoTagDetailsExpanded = signal(true);
  readonly showAutoTagDetails = computed(() => !this.twoColumns() || this.autoTagDetailsExpanded());
  mobileImageViewerOpen = signal(false);
  postFilesExpanded = signal(false);
  readonly openBetterCopy = signal<BetterCopy | null>(null);

  private readonly zoomPan = viewChild<ZoomPanContainerComponent>("zoomPan");
  private readonly mediaContainer = viewChild<ElementRef<HTMLElement>>("mediaContainer");
  readonly isFullscreen = toSignal(
    fromEvent(this.document, "fullscreenchange").pipe(map(() => this.document.fullscreenElement !== null)),
    { initialValue: false },
  );

  private swipePointerId: number | null = null;
  private swipeStartX: number | null = null;
  private swipeStartY: number | null = null;
  private swipeStartTime = 0;
  private readonly tapMaxDistancePx = 14;
  private readonly tapMaxDurationMs = 500;

  private readonly navigationPosts = signal<NavigationPost[]>([]);
  private readonly navigationHasPrevious = signal(false);
  private readonly navigationHasNext = signal(false);
  private readonly navigationPositions = signal<ReadonlyMap<number, number>>(new Map());
  private readonly navigationTotalCount = signal<number | null>(null);
  private readonly initialBeforeCount = 25;
  private readonly initialAfterCount = 25;
  private readonly refillOverlapCount = 10;
  private readonly refillAheadCount = 50;
  private readonly refillThreshold = 10;
  private readonly keepBehindCount = 40;
  private readonly keepAheadCount = 70;
  private readonly previewPreloadBehindCount = 8;
  private readonly previewPreloadAheadCount = 20;
  private navigationScopeKey = "";
  private readonly navigationRequestsInFlight = new Set<string>();
  private pendingEdgeNavigation: NavigationFetchDirection | null = null;
  private savedEditCount = 0;

  isAutoTagging = signal(false);
  isAiTagPreviewLoading = signal(false);
  aiTagPreview = signal<AiTagPreview | null>(null);

  private tagQuery$ = new Subject<string>();
  tagSuggestions = toSignal(
    this.tagQuery$.pipe(
      switchMap((word) => {
        if (word.length < 1) return of([]);
        return this.damebooru.getTags(`*${word}* sort:usages`, 0, 10).pipe(
          map((res) => res.results),
          catchError(() => of([])),
        );
      }),
      takeUntilDestroyed(this.destroyRef),
    ),
    { initialValue: [] as DamebooruTagDto[] },
  );
  tagSearchValue = signal("");

  private readonly tagInput = viewChild<AutocompleteComponent<DamebooruTagDto>>("tagInput");
  private readonly tabs = viewChild(TabsComponent);

  /** Can hold several links, one per line. */
  readonly sourceDraft = signal("");

  readonly currentPostId = computed(() => {
    const id = Number(this.id());
    return Number.isInteger(id) && id > 0 ? id : null;
  });

  post = computed(() => {
    const id = this.currentPostId();
    if (id === null) {
      return null;
    }

    return this.navigationPosts().find((post) => post.id === id) ?? null;
  });

  private readonly currentWindowIndex = computed(() => {
    const id = this.currentPostId();
    if (id === null) {
      return -1;
    }

    return this.navigationPosts().findIndex((post) => post.id === id);
  });

  /** Sources merged per post, so different URL forms of the same post show up once. */
  readonly sourceLinks = computed(() => {
    const links = new Map<string, { key: string; label: string; urls: string[] }>();
    for (const url of this.post()?.sources ?? []) {
      const { key, label } = describeSourceUrl(url);
      const link = links.get(key) ?? { key, label, urls: [] };
      link.urls.push(url);
      links.set(key, link);
    }
    return [...links.values()];
  });

  readonly viewTagGroups = computed(() => groupTagsByCategory(this.post()?.tags ?? []));
  /** Every source among the shown tags; each gets its own column. */
  readonly tagSourceColumns = computed(() => [...new Set(this.post()?.tags.flatMap(tag => tag.sources) ?? [])]);

  readonly around = computed(() => {
    const index = this.currentWindowIndex();
    if (index < 0) {
      return { prev: null, next: null };
    }

    const posts = this.navigationPosts();
    return {
      prev: posts[index - 1]?.id ?? (this.navigationHasPrevious() ? -1 : null),
      next: posts[index + 1]?.id ?? (this.navigationHasNext() ? -1 : null),
    };
  });

  readonly scopePosition = computed(() => {
    const id = this.currentPostId();
    const position = id === null ? undefined : this.navigationPositions().get(id);
    const total = this.navigationTotalCount();
    return position === undefined || total === null ? null : { current: position + 1, total };
  });

  readonly autoTagStatus = computed(() => this.post()?.autoTagStatus ?? null);
  readonly autoTagLastRun = computed(() => {
    const status = this.autoTagStatus();
    const dates = [
      ...(status?.searches ?? []).map(search => search.searchedAtUtc),
      ...(status?.matches ?? []).map(match => match.checkedAtUtc),
    ].filter(date => date !== null);
    return dates.sort((a, b) => Date.parse(b) - Date.parse(a))[0] ?? null;
  });
  private readonly confirmService = inject(ConfirmService);
  readonly isRejectingMatch = signal(false);

  readonly relatedPosts = computed<RelatedPosts | null>(() => {
    const related = this.post()?.related ?? null;
    const removedIds = this.pendingMerge.removedPostIds();
    return related && {
      ...related,
      variants: related.variants.filter(post => !removedIds.has(post.id)),
      similar: related.similar.filter(post => !removedIds.has(post.id)),
    };
  });
  readonly hasRelatedPosts = computed(() => {
    const related = this.relatedPosts();
    return related !== null && related.variants.length + related.similar.length > 0;
  });
  isRelationSaving = signal(false);
  readonly comparison = signal<DuplicateCompareGroup | null>(null);
  readonly decisions = inject(DuplicateDecisionService);
  private readonly pendingMerge = inject(PendingMergeService);
  readonly relatedTabLabel = computed(() => {
    const count = this.relatedPosts()?.variants.length ?? 0;
    return count > 0 ? `Related (${count})` : 'Related';
  });

  suppressFullImage = signal(false);
  private lastResetPostId: number | null = null;
  private readonly heldNavigationKeys = new Set<string>();

  constructor() {
    this.pendingMerge.saved.pipe(takeUntilDestroyed()).subscribe(({ keeper, removed }) => {
      this.refreshAfterRemoval(removed.map(post => post.id), keeper.id);
    });

    effect(() => {
      const postId = this.currentPostId();
      if (postId === this.lastResetPostId) {
        return;
      }

      this.lastResetPostId = postId;
      this.mobileImageViewerOpen.set(false);
      this.postFilesExpanded.set(false);
      untracked(() => {
        this.tagSearchValue.set("");
        this.sourceDraft.set("");
        this.comparison.set(null);
        this.aiTagPreview.set(null);
        this.isAiTagPreviewLoading.set(false);
      });
    });

    this.editService.saved.pipe(takeUntilDestroyed()).subscribe(post => {
      this.savedEditCount++;
      this.replacePostInWindow(post);
    });

    this.setupHotkeys();

    effect(() => {
      const id = this.currentPostId();
      if (id === null) {
        return;
      }

      const scopeKey = this.getNavigationScopeKey();
      this.navigationPosts();
      this.navigationHasPrevious();
      this.navigationHasNext();

      untracked(() => {
        this.ensureNavigationWindowForPost(id, scopeKey);
      });
    });

    effect(() => {
      const posts = this.navigationPosts();
      const currentIndex = this.currentWindowIndex();
      if (currentIndex < 0) {
        return;
      }

      untracked(() => this.preloadNearbyPreviews(posts, currentIndex));
    });
  }

  private resetNavigationScope(nextScopeKey: string) {
    this.navigationScopeKey = nextScopeKey;
    this.navigationPosts.set([]);
    this.navigationHasPrevious.set(false);
    this.navigationHasNext.set(false);
    this.navigationPositions.set(new Map());
    this.navigationTotalCount.set(null);
    this.navigationRequestsInFlight.clear();
    this.pendingEdgeNavigation = null;
  }

  private ensureNavigationWindowForPost(id: number, scopeKey: string) {
    if (scopeKey !== this.navigationScopeKey) {
      this.resetNavigationScope(scopeKey);
    }

    const currentIndex = this.navigationPosts().findIndex((post) => post.id === id);
    if (currentIndex < 0) {
      this.requestNavigationWindow(
        id,
        this.initialBeforeCount,
        this.initialAfterCount,
        "initial",
      );
      return;
    }

    this.prefetchNavigationEdges(id, currentIndex);
  }

  private prefetchNavigationEdges(id: number, currentIndex: number) {
    const posts = this.navigationPosts();
    const postsBefore = currentIndex;
    const postsAfter = posts.length - currentIndex - 1;

    if (this.navigationHasPrevious() && postsBefore <= this.refillThreshold) {
      this.requestNavigationWindow(
        id,
        this.refillAheadCount,
        this.refillOverlapCount,
        "previous",
      );
    }

    if (this.navigationHasNext() && postsAfter <= this.refillThreshold) {
      this.requestNavigationWindow(
        id,
        this.refillOverlapCount,
        this.refillAheadCount,
        "next",
      );
    }
  }

  private requestNavigationWindow(
    anchorId: number,
    before: number,
    after: number,
    direction: NavigationFetchDirection,
    navigateAfterLoad = false,
  ) {
    const scopeKey = this.navigationScopeKey || this.getNavigationScopeKey();
    const directionKey = direction === "initial"
      ? `${scopeKey}|${direction}|${anchorId}`
      : `${scopeKey}|${direction}`;
    if (this.navigationRequestsInFlight.has(directionKey)) {
      if (navigateAfterLoad) {
        this.pendingEdgeNavigation = direction;
      }
      return;
    }

    this.navigationRequestsInFlight.add(directionKey);
    const editCountAtRequest = this.savedEditCount;
    if (navigateAfterLoad) {
      this.pendingEdgeNavigation = direction;
    }

    const parsedExplorerLibraryId = this.activeExplorerLibraryId();
    const normalizedExplorerPath = this.activeExplorerPath();
    const request = parsedExplorerLibraryId !== null
      ? this.damebooru.getLibraryPostsAround(
          parsedExplorerLibraryId,
          anchorId,
          normalizedExplorerPath,
          this.activeExplorerOrder(),
          Math.max(before, after),
          before,
          after,
        )
      : this.damebooru.getPostsAround(
          anchorId,
          this.query() ?? "",
          Math.max(before, after),
          before,
          after,
        );

    request
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (around) => {
          this.navigationRequestsInFlight.delete(directionKey);
          if (scopeKey !== this.navigationScopeKey) {
            return;
          }

          // The response may be from before the edit.
          if (this.savedEditCount !== editCountAtRequest) {
            this.requestNavigationWindow(anchorId, before, after, direction);
            return;
          }

          const posts = (around.items ?? []).map(({ post, ...details }) => ({ ...post, ...details }));
          this.mergeNavigationWindow(posts, around.hasPrevious ?? false, around.hasNext ?? false, direction);
          this.recordNavigationPositions(around);
          this.completePendingEdgeNavigation(direction);
        },
        error: (err) => {
          console.error("Around API failed (keyboard nav may pause at the current edge):", err);
          this.navigationRequestsInFlight.delete(directionKey);
          if (this.pendingEdgeNavigation === direction) {
            this.pendingEdgeNavigation = null;
          }
        },
      });
  }

  private mergeNavigationWindow(
    incoming: NavigationPost[],
    hasPrevious: boolean,
    hasNext: boolean,
    direction: NavigationFetchDirection,
  ) {
    if (incoming.length === 0) {
      return;
    }

    const existing = this.navigationPosts();
    const merged = this.mergeOrderedPosts(existing, incoming, direction);
    const currentId = this.currentPostId();
    const currentIndex = currentId === null
      ? -1
      : merged.findIndex((post) => post.id === currentId);

    const trimmed = currentIndex >= 0
      ? this.trimNavigationPosts(merged, currentIndex)
      : { posts: merged, start: 0, end: merged.length };

    let nextHasPrevious = direction === "next"
      ? this.navigationHasPrevious()
      : hasPrevious;
    let nextHasNext = direction === "previous"
      ? this.navigationHasNext()
      : hasNext;

    if (trimmed.start > 0) {
      nextHasPrevious = true;
    }
    if (trimmed.end < merged.length) {
      nextHasNext = true;
    }

    this.navigationPosts.set(trimmed.posts);
    this.navigationHasPrevious.set(nextHasPrevious);
    this.navigationHasNext.set(nextHasNext);
  }

  private recordNavigationPositions(around: DamebooruPostsAroundDto) {
    const offset = around.offset;
    if (offset == null || around.totalCount == null) {
      return;
    }

    const positions = new Map(this.navigationPositions());
    (around.items ?? []).forEach(({ post }, index) => positions.set(post.id, offset + index));
    this.navigationPositions.set(positions);
    this.navigationTotalCount.set(around.totalCount);
  }

  toggleFolderNameOrder(post: DamebooruPostDto) {
    const lastSlash = post.relativePath.lastIndexOf("/");
    const folderScope = this.isBrowsingFolderByName()
      ? { explorerLibraryId: null, explorerPath: null, explorerOrder: null }
      : {
          explorerLibraryId: post.libraryId,
          explorerPath: lastSlash < 0 ? null : post.relativePath.slice(0, lastSlash),
          explorerOrder: "Name",
        };

    this.router.navigate(AppLinks.post(post.id), {
      queryParams: { query: this.query() || null, ...folderScope },
    });
  }

  private mergeOrderedPosts(
    existing: NavigationPost[],
    incoming: NavigationPost[],
    direction: NavigationFetchDirection,
  ): NavigationPost[] {
    if (existing.length === 0 || direction === "initial") {
      return this.dedupePosts(incoming);
    }

    const existingIndexById = new Map(existing.map((post, index) => [post.id, index]));
    let firstIncomingOverlap = -1;
    let firstExistingOverlap = -1;
    let lastExistingOverlap = -1;

    for (let index = 0; index < incoming.length; index++) {
      const existingIndex = existingIndexById.get(incoming[index].id);
      if (existingIndex === undefined) {
        continue;
      }

      if (firstIncomingOverlap < 0) {
        firstIncomingOverlap = index;
        firstExistingOverlap = existingIndex;
      }

      lastExistingOverlap = existingIndex;
    }

    if (firstIncomingOverlap >= 0) {
      return this.dedupePosts([
        ...existing.slice(0, firstExistingOverlap),
        ...incoming,
        ...existing.slice(lastExistingOverlap + 1),
      ]);
    }

    return this.dedupePosts(direction === "previous"
      ? [...incoming, ...existing]
      : [...existing, ...incoming]);
  }

  private dedupePosts(posts: NavigationPost[]): NavigationPost[] {
    const seen = new Set<number>();
    const deduped: NavigationPost[] = [];

    for (const post of posts) {
      if (seen.has(post.id)) {
        continue;
      }

      seen.add(post.id);
      deduped.push(post);
    }

    return deduped;
  }

  private trimNavigationPosts(posts: NavigationPost[], currentIndex: number) {
    const start = Math.max(0, currentIndex - this.keepBehindCount);
    const end = Math.min(posts.length, currentIndex + this.keepAheadCount + 1);

    return {
      posts: posts.slice(start, end),
      start,
      end,
    };
  }

  private completePendingEdgeNavigation(direction: NavigationFetchDirection) {
    if (this.pendingEdgeNavigation !== direction) {
      return;
    }

    this.pendingEdgeNavigation = null;
    const adjacentPost = this.getAdjacentPost(direction);
    if (adjacentPost) {
      this.navigateToPostId(adjacentPost.id);
    }
  }

  private getAdjacentPost(direction: NavigationFetchDirection): DamebooruPostDto | null {
    const index = this.currentWindowIndex();
    if (index < 0) {
      return null;
    }

    const offset = direction === "previous" ? -1 : 1;
    return this.navigationPosts()[index + offset] ?? null;
  }

  private replacePostInWindow(updatedPost: DamebooruPostDto) {
    this.navigationPosts.update((posts) => {
      const index = posts.findIndex((post) => post.id === updatedPost.id);
      if (index < 0) {
        return posts;
      }

      const next = [...posts];
      next[index] = { ...posts[index], ...updatedPost };
      return next;
    });
  }

  private preloadNearbyPreviews(posts: DamebooruPostDto[], currentIndex: number) {
    const start = Math.max(0, currentIndex - this.previewPreloadBehindCount);
    const end = Math.min(posts.length, currentIndex + this.previewPreloadAheadCount + 1);
    const nearbyPosts = posts.slice(start, end);
    const currentPost = posts[currentIndex];
    const aheadPosts = nearbyPosts.filter((_, index) => start + index > currentIndex);
    const behindPosts = nearbyPosts.filter((_, index) => start + index < currentIndex).reverse();

    const urls = [
      currentPost,
      ...aheadPosts,
      ...behindPosts,
    ]
      .filter((post): post is DamebooruPostDto => post !== undefined)
      .filter((post) => this.getMediaType(post.contentType) !== 'video')
      .map((post) => this.getPreviewUrl(post));

    this.imagePreloadService.preload(urls, {
      concurrency: 4,
      replaceQueue: true,
    });
  }

  private setupHotkeys() {
    // Navigate Left
    this.hotkeys
      .on("ArrowLeft")
      .pipe(filter(() => this.comparison() === null), takeUntilDestroyed(this.destroyRef))
      .subscribe((event) => {
        if (this.goToPrevPost()) {
          this.setNavigationKeyHeld(event.key, true);
        }
      });

    // Navigate Right
    this.hotkeys
      .on("ArrowRight")
      .pipe(filter(() => this.comparison() === null), takeUntilDestroyed(this.destroyRef))
      .subscribe((event) => {
        if (this.goToNextPost()) {
          this.setNavigationKeyHeld(event.key, true);
        }
      });

    fromEvent<KeyboardEvent>(this.document, "keyup")
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((event) => {
        if (event.key === "ArrowLeft" || event.key === "ArrowRight") {
          this.setNavigationKeyHeld(event.key, false);
        }
      });

    this.hotkeys
      .on("e", { preventDefault: true })
      .pipe(filter(() => this.comparison() === null && !this.isFullscreen()), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        this.sidebarCollapsed.set(false);
        this.tabs()?.selectTab("info");
        this.tagInput()?.focusInput();
      });

    this.hotkeys
      .on("f", { preventDefault: true })
      .pipe(filter(() => this.comparison() === null), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        this.toggleFullscreen();
      });
  }

  private setNavigationKeyHeld(key: string, held: boolean) {
    if (held) {
      this.heldNavigationKeys.add(key);
    } else {
      this.heldNavigationKeys.delete(key);
    }

    this.suppressFullImage.set(this.heldNavigationKeys.size > 0);
  }

  toggleFullscreen(): void {
    if (this.document.fullscreenElement) {
      void this.document.exitFullscreen();
      return;
    }

    const element = this.mediaContainer()?.nativeElement;
    if (element) {
      void element.requestFullscreen();
    }
  }

  getFormat(post: { relativePath: string; contentType?: string | null }): string {
    return getFileFormat(post.relativePath, post.contentType);
  }

  getTagCategoryLabel(tag: { category?: TagCategoryKind | null }): string {
    switch (tag.category) {
      case TagCategoryKind.General:
        return 'General';
      case TagCategoryKind.Artist:
        return 'Artist';
      case TagCategoryKind.Character:
        return 'Character';
      case TagCategoryKind.Copyright:
        return 'Copyright';
      case TagCategoryKind.Meta:
        return 'Meta';
      default:
        return 'General';
    }
  }

  /** Null for general tags: they are the bulk of a list, so only the other categories stand out. */
  getTagNameColor(tag: { category?: TagCategoryKind | null }): string | null {
    return (tag.category ?? TagCategoryKind.General) === TagCategoryKind.General ? null : this.getTagCategoryColor(tag);
  }

  getTagCategoryColor(tag: { category?: TagCategoryKind | null }): string {
    switch (tag.category) {
      case TagCategoryKind.General:
        return 'var(--color-tag-general)';
      case TagCategoryKind.Artist:
        return 'var(--color-tag-artist)';
      case TagCategoryKind.Character:
        return 'var(--color-tag-character)';
      case TagCategoryKind.Copyright:
        return 'var(--color-tag-copyright)';
      case TagCategoryKind.Meta:
        return 'var(--color-tag-meta)';
      default:
        return 'var(--color-fg-subtle)';
    }
  }

  toggleSidebar() {
    this.sidebarCollapsed.update((v) => !v);
  }

  toggleDetails(): void {
    this.detailsCollapsed.update((v) => !v);
    this.storage.setJson(STORAGE_KEYS.POST_DETAILS_COLLAPSED, this.detailsCollapsed());
  }

  togglePostFiles(): void {
    this.postFilesExpanded.update((v) => !v);
  }

  goToPrevPost(): boolean {
    const previousPost = this.getAdjacentPost("previous");
    if (previousPost) {
      this.navigateToPostId(previousPost.id);
      return true;
    }

    const id = this.currentPostId();
    if (id !== null && this.navigationHasPrevious()) {
      this.requestNavigationWindow(
        id,
        this.refillAheadCount,
        this.refillOverlapCount,
        "previous",
        true,
      );
      return true;
    }

    return false;
  }

  goToNextPost(): boolean {
    const nextPost = this.getAdjacentPost("next");
    if (nextPost) {
      this.navigateToPostId(nextPost.id);
      return true;
    }

    const id = this.currentPostId();
    if (id !== null && this.navigationHasNext()) {
      this.requestNavigationWindow(
        id,
        this.refillOverlapCount,
        this.refillAheadCount,
        "next",
        true,
      );
      return true;
    }

    return false;
  }

  onMediaPointerDown(event: PointerEvent) {
    if (event.pointerType === "mouse") return;
    if (!event.isPrimary) return;
    const post = this.post();
    if (!post || this.getMediaType(post.contentType) === "video") return;

    this.swipePointerId = event.pointerId;
    this.swipeStartX = event.clientX;
    this.swipeStartY = event.clientY;
    this.swipeStartTime = performance.now();

    if (event.currentTarget instanceof HTMLElement) {
      event.currentTarget.setPointerCapture(event.pointerId);
    }
  }

  onMediaPointerUp(event: PointerEvent) {
    if (this.swipePointerId !== event.pointerId) return;
    if (this.swipeStartX === null || this.swipeStartY === null) {
      this.releaseMediaPointer(event);
      return;
    }

    const deltaX = event.clientX - this.swipeStartX;
    const deltaY = event.clientY - this.swipeStartY;
    const elapsedMs = performance.now() - this.swipeStartTime;
    this.releaseMediaPointer(event);
    this.resetSwipeState();

    if (this.isMobileImageViewerTap(deltaX, deltaY, elapsedMs)) {
      this.handleMobileMediaTap(event);
    }
  }

  openMobileImageViewer() {
    const post = this.post();
    if (!post) {
      return;
    }

    const mediaType = this.getMediaType(post.contentType);
    if ((mediaType === 'image' || mediaType === 'animation') && this.isMobileViewport()) {
      this.mobileImageViewerOpen.set(true);
    }
  }

  closeMobileImageViewer() {
    this.mobileImageViewerOpen.set(false);
  }

  onMobileImageViewerClick(event: MouseEvent, imageFrame: HTMLElement): void {
    event.preventDefault();
    event.stopPropagation();

    if (event.target instanceof Node && imageFrame.contains(event.target)) {
      return;
    }

    this.closeMobileImageViewer();
  }

  private handleMobileMediaTap(event: PointerEvent): void {
    const post = this.post();
    if (!post || !this.isMobileViewport()) {
      return;
    }

    const mediaType = this.getMediaType(post.contentType);
    if (mediaType !== 'image' && mediaType !== 'animation') {
      return;
    }

    const rect = (event.currentTarget as HTMLElement).getBoundingClientRect();
    const tapX = event.clientX - rect.left;
    const leftEdge = rect.width / 3;
    const rightEdge = rect.width * 2 / 3;

    if (tapX < leftEdge) {
      this.goToPrevPost();
      return;
    }

    if (tapX > rightEdge) {
      this.goToNextPost();
      return;
    }

    this.openMobileImageViewer();
  }

  onMediaPointerCancel(event?: PointerEvent) {
    if (event) {
      this.releaseMediaPointer(event);
    }
    this.resetSwipeState();
  }

  private releaseMediaPointer(event: PointerEvent) {
    if (
      event.currentTarget instanceof HTMLElement &&
      event.currentTarget.hasPointerCapture(event.pointerId)
    ) {
      event.currentTarget.releasePointerCapture(event.pointerId);
    }
  }

  private resetSwipeState() {
    this.swipePointerId = null;
    this.swipeStartX = null;
    this.swipeStartY = null;
    this.swipeStartTime = 0;
  }

  private isMobileImageViewerTap(deltaX: number, deltaY: number, elapsedMs: number): boolean {
    return elapsedMs <= this.tapMaxDurationMs
      && Math.hypot(deltaX, deltaY) <= this.tapMaxDistancePx;
  }

  isMobileViewport(): boolean {
    return window.matchMedia('(max-width: 1100px)').matches;
  }

  async addSources(event: Event): Promise<void> {
    event.preventDefault();
    const post = this.post();
    const urls = this.sourceDraft().split("\n").map(url => url.trim()).filter(url => url.length > 0);
    if (!post || urls.length === 0) return;

    if (await this.editService.addSources(post.id, urls) && this.currentPostId() === post.id) {
      this.sourceDraft.set("");
    }
  }

  removeSource(link: { label: string; urls: string[] }): void {
    const post = this.post();
    if (post) {
      void this.editService.removeSources(post.id, link.urls, link.label);
    }
  }

  onTagQueryChange(word: string) {
    this.tagQuery$.next(escapeTagName(word));
  }

  addTag(name: string): void {
    const post = this.post();
    const trimmed = name.trim();
    if (!post || !trimmed) return;

    this.tagSearchValue.set("");
    void this.editService.addTag(post.id, trimmed);
  }

  /** Implied tags follow the tags that imply them, so only the other sources can be removed. */
  canRemoveTag(tag: DamebooruTagDto): boolean {
    return tag.sources.some(source => source !== PostTagSource.Implication);
  }

  removeTag(tag: DamebooruTagDto): void {
    const post = this.post();
    if (post) {
      void this.editService.removeTag(post.id, tag);
    }
  }

  setRating(rating: PostRating | null): void {
    const post = this.post();
    if (post && rating !== (post.rating ?? null)) {
      void this.editService.setRating(post, rating, this.ratingLabel(rating));
    }
  }

  autoTagPost() {
    const post = this.post();
    if (!post || this.isAutoTagging()) return;

    this.isAutoTagging.set(true);
    this.damebooru.autoTagPost(post.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: result => {
          this.replacePostInWindow(result.post);
          this.refreshNavigationWindow();

          const parts: string[] = [];
          if (result.addedTags > 0) parts.push(`added ${result.addedTags} tag${result.addedTags === 1 ? '' : 's'}`);
          if (result.removedTags > 0) parts.push(`removed ${result.removedTags} tag${result.removedTags === 1 ? '' : 's'}`);
          if (result.updatedTagCategories > 0) parts.push(`updated ${result.updatedTagCategories} categor${result.updatedTagCategories === 1 ? 'y' : 'ies'}`);
          if (result.addedSources > 0) parts.push(`added ${result.addedSources} source${result.addedSources === 1 ? '' : 's'}`);

          const changes = parts.length > 0 ? `: ${parts.join(', ')}` : '';
          if (result.failure) {
            this.toastService.error(`Auto-tagging didn't finish${changes}. ${result.failure}`);
          } else if (!result.hasMatch) {
            this.toastService.success(`No match found${changes}`);
          } else {
            this.toastService.success(`Auto-tagging complete${changes || ' with no changes'}`);
          }
          this.isAutoTagging.set(false);
        },
        error: (error) => {
          this.toastService.error(errorMessage('Auto-tagging failed', error));
          this.isAutoTagging.set(false);
        },
      });
  }

  rejectMatch(match: PostBooruMatch): void {
    const post = this.post();
    if (!post || this.isRejectingMatch()) return;

    const label = `${this.getProviderLabel(match.booru)} #${match.externalPostId}`;
    this.confirmService
      .confirm({
        title: 'Wrong match?',
        message: `The ${this.getProviderLabel(match.booru)} tags are removed from this post, and ${label} won't be matched with it again.`,
        confirmText: 'Remove match',
        variant: 'danger',
      })
      .pipe(
        filter(Boolean),
        tap(() => this.isRejectingMatch.set(true)),
        switchMap(() => this.damebooru.rejectBooruMatch(post.id, match.booru)),
        finalize(() => this.isRejectingMatch.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: () => {
          this.toastService.success(`Removed ${label}`);
          this.refreshNavigationWindow();
        },
        error: (error) => this.toastService.error(errorMessage('Failed to remove the match', error)),
      });
  }

  applyAiTags() {
    const post = this.post();
    if (!post || this.isAiTagPreviewLoading()) return;

    this.isAiTagPreviewLoading.set(true);
    this.aiTagPreview.set(null);
    this.damebooru.applyAiTags(post.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: result => {
          this.replacePostInWindow(result.post);
          this.aiTagPreview.set(result.preview);

          const parts: string[] = [];
          if (result.addedTags > 0) parts.push(`added ${result.addedTags} tag${result.addedTags === 1 ? '' : 's'}`);
          if (result.removedTags > 0) parts.push(`removed ${result.removedTags} tag${result.removedTags === 1 ? '' : 's'}`);
          if (result.updatedTagCategories > 0) parts.push(`updated ${result.updatedTagCategories} categor${result.updatedTagCategories === 1 ? 'y' : 'ies'}`);

          this.toastService.success(parts.length > 0 ? `AI tagging complete: ${parts.join(', ')}` : 'AI tagging complete with no changes');
          this.isAiTagPreviewLoading.set(false);
        },
        error: error => {
          this.toastService.error(errorMessage('AI tag preview failed', error));
          this.isAiTagPreviewLoading.set(false);
        },
      });
  }

  closeAiTagPreview(): void {
    this.aiTagPreview.set(null);
  }

  getAppliedAiTagCount(preview: AiTagPreview): number {
    return preview.tags.filter(tag => tag.meetsApplyThreshold).length;
  }

  readonly ratingOptions = RATING_OPTIONS;

  ratingLabel(rating: PostRating | null | undefined): string {
    return RATING_OPTIONS.find(option => option.value === (rating ?? null))?.label ?? "Unrated";
  }

  ratingSourceIcons(source: PostRatingSource | null | undefined): PostTagSource[] {
    return source == null ? [] : [RATING_SOURCE_TAG_SOURCES[source]];
  }

  toggleFavorite() {
    const post = this.post();
    if (!post) return;

    const operation = post.isFavorite
      ? this.damebooru.unfavoritePost(post.id)
      : this.damebooru.favoritePost(post.id);

    operation
      .pipe(switchMap(() => this.damebooru.getPost(post.id)))
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (updatedPost) => {
          this.replacePostInWindow(updatedPost);
        },
        error: () => {
          this.toastService.error("Failed to update favorite");
        },
      });
  }

  getMediaType(contentType: string) {
    return getMediaType(contentType);
  }

  imageAspectRatio(post: Pick<DamebooruPostDto, 'width' | 'height'>): string {
    return post.width && post.height ? `${post.width}/${post.height}` : '1/1';
  }

  imageContainerWidth(post: Pick<DamebooruPostDto, 'width' | 'height'>): string {
    if (!(post.width && post.height)) {
      return '100vw';
    }

    return `min(100vw, 100dvh * ${post.width} / ${post.height})`;
  }

  getPreviewUrl(post: DamebooruPostDto): string {
    return this.damebooru.getPreviewUrl(post.contentHash);
  }

  getPostContentUrl(post: DamebooruPostDto): string {
    return this.damebooru.getPostContentUrl(post);
  }

  onBetterCopyReplaced(updatedPost: DamebooruPostDto): void {
    this.openBetterCopy.set(null);
    this.replacePostInWindow(updatedPost);
    this.refreshNavigationWindow();
  }

  getRelatedPostThumbnailUrl(post: RelatedPost): string {
    return this.damebooru.getThumbnailUrl(post.contentHash);
  }

  async copyPdqHash(hash: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(hash);
      this.toastService.success('PDQ hash copied.');
    } catch {
      this.toastService.error('Failed to copy the hash.');
    }
  }

  compareWith(related: RelatedPost): void {
    const postId = this.currentPostId();
    if (postId === null) {
      return;
    }

    this.damebooru.getDuplicateComparison(postId, related.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: group => {
        if (this.currentPostId() === postId) {
          this.comparison.set({ key: `${postId}-${related.id}`, ...group });
        }
      },
      error: error => this.toastService.error(errorMessage('Failed to load the comparison', error)),
    });
  }

  onMergeCompared(request: MergeRequest): void {
    this.comparison.set(null);
    this.pendingMerge.schedule(request);
    if (request.removed.some(post => post.id === this.currentPostId())) {
      void this.navigateToPostId(request.keeper.id);
    }
  }

  onExcludeCompared(post: DuplicateComparePost): void {
    this.decisions.exclude(post).subscribe(decision => this.decide(decision));
  }

  onDeleteCompared(post: DuplicateComparePost): void {
    this.decisions.delete(post).subscribe(decision => this.decide(decision));
  }

  decide({ save, successMessage, failureMessage, postIds, removedPostIds, undo }: DuplicateDecision): void {
    const comparedIds = this.comparison()?.posts.map(post => post.id) ?? postIds;
    this.isRelationSaving.set(true);
    save.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.isRelationSaving.set(false);
        this.comparison.set(null);
        this.toastService.success(successMessage, undefined, undo && {
          label: 'Undo',
          run: () => this.returnToReview(undo),
        });

        this.refreshAfterRemoval(removedPostIds, comparedIds.find(id => !removedPostIds.includes(id)));
      },
      error: (error) => {
        this.isRelationSaving.set(false);
        this.toastService.error(errorMessage(failureMessage.replace(/\.$/, ''), error));
      },
    });
  }

  private refreshAfterRemoval(removedPostIds: number[], remainingPostId: number | undefined): void {
    const currentId = this.currentPostId();
    if (currentId !== null && removedPostIds.includes(currentId)) {
      // The current post has to stay in the window until the page has left it.
      void this.navigateToPostId(remainingPostId)?.then(() => {
        this.dropFromNavigation(removedPostIds);
        this.refreshNavigationWindow();
      });
    } else {
      this.dropFromNavigation(removedPostIds);
      this.refreshNavigationWindow();
    }
  }

  private dropFromNavigation(postIds: number[]): void {
    this.navigationPosts.update(posts => posts.filter(post => !postIds.includes(post.id)));
  }

  returnVariantToReview(variant: RelatedPost): void {
    this.returnToReview(this.damebooru.returnVariantsToReview([variant.id]));
  }

  private returnToReview(request: Observable<void>): void {
    this.isRelationSaving.set(true);
    request.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.isRelationSaving.set(false);
        this.toastService.success('Back in review.');
        this.refreshNavigationWindow();
      },
      error: (error) => {
        this.isRelationSaving.set(false);
        this.toastService.error(errorMessage('Failed to move the post back to review', error));
      },
    });
  }

  /** A merge or relation change can affect the tags, sources and related posts of any post in the window. */
  private refreshNavigationWindow(): void {
    const postId = this.currentPostId();
    if (postId !== null) {
      this.requestNavigationWindow(postId, this.initialBeforeCount, this.initialAfterCount, "initial");
    }
  }

  private navigateToPostId(postId: number | null | undefined) {
    if (!postId) return;

    this.zoomPan()?.resetZoom();
    this.closeMobileImageViewer();

    return this.router.navigate(AppLinks.post(postId), {
      queryParams: this.detailQueryParams(),
      replaceUrl: true,
    });
  }

  getAutoTagStatusLabel(status: PostAutoTagStatus | null): string {
    if (!status) {
      return '';
    }
    if (this.hasAutoTagFailure(status)) {
      return 'Retry later';
    }
    if (status.matches.length > 0) {
      return status.matches.some(match => match.status === BooruMatchStatus.Pending) ? 'Tags pending' : 'Matched';
    }
    if (status.searches.every(search => search.outcome === null)) {
      return 'Not run';
    }
    return status.searches.some(search => search.isEnabled && search.outcome === null) ? 'Not finished' : 'No match';
  }

  getAutoTagStatusClass(status: PostAutoTagStatus | null): string {
    return status && this.hasAutoTagFailure(status) ? 'text-danger' : 'text-fg-muted';
  }

  private hasAutoTagFailure(status: PostAutoTagStatus): boolean {
    return status.matches.length > 0
      ? status.matches.some(match => match.status === BooruMatchStatus.Failed)
      : status.searches.some(search => search.isEnabled && search.outcome === BooruSearchOutcome.Failed);
  }

  readonly getProviderLabel = getAutoTagProviderLabel;

  getSearchLabel(search: PostBooruSearch): string {
    switch (search.outcome) {
      case BooruSearchOutcome.Matched:
        return 'Found';
      case BooruSearchOutcome.NoMatch:
        return 'No match';
      case BooruSearchOutcome.ImageRejected:
        return 'Image rejected';
      case BooruSearchOutcome.Failed:
        return search.isEnabled ? 'Retry later' : 'Failed';
      case null:
        return search.isEnabled ? 'Not asked' : 'Disabled';
    }
  }

  getSearchClass(search: PostBooruSearch): string {
    switch (search.outcome) {
      case BooruSearchOutcome.Matched:
        return 'text-fg';
      case BooruSearchOutcome.ImageRejected:
      case BooruSearchOutcome.Failed:
        return 'text-danger';
      default:
        return 'text-fg-muted';
    }
  }

  /** What's unusual about the match; empty once its tags are on the post. */
  getMatchNote(match: PostBooruMatch): string {
    switch (match.status) {
      case BooruMatchStatus.Pending:
        return 'Tags pending';
      case BooruMatchStatus.Gone:
        return 'Deleted there';
      case BooruMatchStatus.Failed:
        return 'Retry later';
      case BooruMatchStatus.Fetched:
        return '';
    }
  }

  private getNavigationScopeKey(): string {
    return JSON.stringify({
      query: this.query() ?? "",
      explorerLibraryId: this.activeExplorerLibraryId(),
      explorerPath: this.activeExplorerPath(),
      explorerOrder: this.activeExplorerOrder(),
    });
  }

  private parsePositiveInt(value: string | null | undefined): number | null {
    if (!value) {
      return null;
    }

    const parsed = Number(value);
    if (!Number.isInteger(parsed) || parsed < 1) {
      return null;
    }

    return parsed;
  }

  private normalizeExplorerPath(value: string | null | undefined): string {
    if (!value) {
      return "";
    }

    const parts = value
      .replace(/\\/g, "/")
      .split("/")
      .map((part) => part.trim())
      .filter((part) => part.length > 0 && part !== "." && part !== "..");

    return parts.join("/");
  }

  protected trackByTag(tag: DamebooruTagDto): string {
    return tag.id.toString();
  }
}

/** Groups in the order categories first appear; the server already sorts a post's tags by category display order. */
function groupTagsByCategory<T extends { category?: TagCategoryKind | null }>(tags: readonly T[]): { category: TagCategoryKind; tags: T[] }[] {
  const groups = new Map<TagCategoryKind, T[]>();
  for (const tag of tags) {
    const category = tag.category ?? TagCategoryKind.General;
    groups.set(category, [...(groups.get(category) ?? []), tag]);
  }
  return [...groups].map(([category, groupTags]) => ({ category, tags: groupTags }));
}
