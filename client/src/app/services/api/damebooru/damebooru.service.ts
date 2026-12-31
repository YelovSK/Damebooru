import { Injectable, signal, computed, inject } from "@angular/core";
import { HttpClient, HttpErrorResponse, HttpParams } from "@angular/common/http";
import { type Observable, of, throwError } from "rxjs";
import { catchError, finalize, map, shareReplay } from "rxjs/operators";
import { environment } from "@env/environment";
import {
  type AutoTagProvider,
  type AddLibraryAutoTagExcludedPathResult,
  type AddLibraryIgnoredPathResult,
  type AuthSessionResponse,
  type Library,
  type LibraryKind,
  type DestinationFolder,
  type InboxPostResult,
  type PostFolderSuggestions,
  type SortInboxPost,
  type SortInboxPostResult,
  type LibraryBrowseResponse,
  type PagedSearchResult,
  type DamebooruPagedResponse,
  type DamebooruPostDto,
  type DamebooruPostListDto,
  type DamebooruTagDto,
  type PostRating,
  type PostRatingSource,
  type PostTagSource,
  type ManagedTag,
  type TagImplications,
  type TagImplicationBulkResult,
  type TagImplicationList,
  type TagImplicationPair,
  type TagImplicationSuggestionFilter,
  type TagImplicationSuggestionList,
  type TagCategoryKind,
  type DamebooruPostsAroundDto,
  type FolderPostOrder,
  type JobViewModel,
  type JobHistoryResponse,
  type ScheduledJob,
  type CronPreview,
  type JobMode,
  type DuplicateGroup,
  type ExactDuplicateCluster,
  type ExcludedFile,
  type ClearExcludedFilesResponse,
  type DuplicateLookupResponse,
  type DuplicateHashLookupRequest,
  type AppLogList,
  type AutoTagPostResult,
  type AiTagPreview,
  type AiTagPostResult,
  type AutoTagDiscoverySettings,
  type AiTaggingSettings,
  type DuplicateDetectionSettings,
  type StatsGrowthDateKind,
  type StatsGrowthDto,
  type StatsMaintenanceDto,
  type StatsOverviewDto,
  type StatsStorageDto,
  type StatsTagsDto,
} from "./models";

@Injectable({
  providedIn: "root",
})
export class DamebooruService {
  private baseUrl = environment.apiBaseUrl;
  private mediaBaseUrl = environment.mediaBaseUrl;
  private authCheckInFlight$: Observable<boolean> | null = null;

  // Client auth state.
  currentUser = signal<string | null>(null);
  authEnabled = signal(true);
  isLoggedIn = computed(() => !!this.currentUser());
  private authChecked = signal(false);

  private http = inject(HttpClient);

  private joinMediaUrl(path: string): string {
    const base = this.mediaBaseUrl.endsWith("/")
      ? this.mediaBaseUrl.slice(0, -1)
      : this.mediaBaseUrl;
    const suffix = path.startsWith("/") ? path : `/${path}`;
    return `${base}${suffix}`;
  }

  // --- Auth ---
  login(username: string, password: string): Observable<void> {
    return this.http
      .post<AuthSessionResponse>(`${this.baseUrl}/auth/login`, {
        username,
        password,
      })
      .pipe(
        map((response) => {
          this.currentUser.set(response.username);
          this.authEnabled.set(response.authEnabled);
          this.authChecked.set(true);
          return;
        }),
      );
  }

  logout(): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/auth/logout`, {}).pipe(
      map(() => {
        if (this.authEnabled()) {
          this.currentUser.set(null);
        }
        this.authChecked.set(true);
      }),
    );
  }

  /** Whether the user is signed in. Errors when the server gave no answer, so the next call asks again. */
  ensureAuthState(): Observable<boolean> {
    if (this.authChecked()) {
      return of(this.isLoggedIn());
    }

    if (this.authCheckInFlight$) {
      return this.authCheckInFlight$;
    }

    this.authCheckInFlight$ = this.http
      .get<AuthSessionResponse>(`${this.baseUrl}/auth/me`)
      .pipe(
        map((response) => {
          this.currentUser.set(response.username);
          this.authEnabled.set(response.authEnabled);
          this.authChecked.set(true);
          return true;
        }),
        catchError((error: unknown) => {
          if (!(error instanceof HttpErrorResponse) || error.status !== 401) {
            return throwError(() => error);
          }

          this.currentUser.set(null);
          this.authEnabled.set(true);
          this.authChecked.set(true);
          return of(false);
        }),
        finalize(() => {
          this.authCheckInFlight$ = null;
        }),
        shareReplay(1),
      );

    return this.authCheckInFlight$;
  }

  // --- Libraries (New) ---
  getLibraries(): Observable<Library[]> {
    return this.http.get<Library[]>(`${this.baseUrl}/libraries`);
  }

  getDirectorySuggestions(path: string): Observable<string[]> {
    const params = new HttpParams().set("path", path);
    return this.http.get<string[]>(`${this.baseUrl}/libraries/directory-suggestions`, { params });
  }

  createLibrary(name: string, path: string, kind: LibraryKind): Observable<Library> {
    return this.http.post<Library>(`${this.baseUrl}/libraries`, { name, path, kind });
  }

  deleteLibrary(id: number): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/libraries/${id}`);
  }

  renameLibrary(id: number, name: string): Observable<void> {
    return this.http.patch<void>(`${this.baseUrl}/libraries/${id}/name`, {
      name,
    });
  }

  setLibraryKind(id: number, kind: LibraryKind): Observable<void> {
    return this.http.patch<void>(`${this.baseUrl}/libraries/${id}/kind`, {
      kind,
    });
  }

  addLibraryIgnoredPath(
    libraryId: number,
    path: string,
  ): Observable<AddLibraryIgnoredPathResult> {
    return this.http.post<AddLibraryIgnoredPathResult>(
      `${this.baseUrl}/libraries/${libraryId}/ignored-paths`,
      { path },
    );
  }

  removeLibraryIgnoredPath(
    libraryId: number,
    ignoredPathId: number,
  ): Observable<void> {
    return this.http.delete<void>(
      `${this.baseUrl}/libraries/${libraryId}/ignored-paths/${ignoredPathId}`,
    );
  }

  addLibraryAutoTagExcludedPath(
    libraryId: number,
    path: string,
  ): Observable<AddLibraryAutoTagExcludedPathResult> {
    return this.http.post<AddLibraryAutoTagExcludedPathResult>(
      `${this.baseUrl}/libraries/${libraryId}/auto-tag-excluded-paths`,
      { path },
    );
  }

  removeLibraryAutoTagExcludedPath(
    libraryId: number,
    excludedPathId: number,
  ): Observable<void> {
    return this.http.delete<void>(
      `${this.baseUrl}/libraries/${libraryId}/auto-tag-excluded-paths/${excludedPathId}`,
    );
  }

  getLibraryBrowse(
    libraryId: number,
    options?: {
      path?: string;
      recursive?: boolean;
      page?: number;
      pageSize?: number;
    },
  ): Observable<LibraryBrowseResponse> {
    let params = new HttpParams();

    if (options?.path) {
      params = params.set("path", options.path);
    }

    if (options?.recursive) {
      params = params.set("recursive", "true");
    }

    if (options?.page) {
      params = params.set("page", String(options.page));
    }

    if (options?.pageSize) {
      params = params.set("pageSize", String(options.pageSize));
    }

    return this.http.get<LibraryBrowseResponse>(
      `${this.baseUrl}/libraries/${libraryId}/browse`,
      { params },
    );
  }

  // --- Inbox ---
  getInboxDestinations(): Observable<DestinationFolder[]> {
    return this.http.get<DestinationFolder[]>(`${this.baseUrl}/inbox/destinations`);
  }

  getFolderSuggestions(postIds: number[]): Observable<PostFolderSuggestions[]> {
    return this.http.post<PostFolderSuggestions[]>(`${this.baseUrl}/inbox/suggestions`, postIds);
  }

  predictInboxPost(postId: number): Observable<PostFolderSuggestions> {
    return this.http.post<PostFolderSuggestions>(`${this.baseUrl}/inbox/posts/${postId}/predict`, {});
  }

  sortInboxPosts(posts: SortInboxPost[]): Observable<SortInboxPostResult[]> {
    return this.http.post<SortInboxPostResult[]>(`${this.baseUrl}/inbox/sort`, { posts });
  }

  discardInboxPosts(postIds: number[]): Observable<InboxPostResult[]> {
    return this.http.post<InboxPostResult[]>(`${this.baseUrl}/inbox/discard`, { postIds });
  }

  // --- Posts ---
  getPosts(
    query = "",
    offset = 0,
    limit = 100,
  ): Observable<DamebooruPostListDto> {
    let params = new HttpParams()
      .set("offset", offset.toString())
      .set("limit", limit.toString());

    if (query) {
      params = params.set("tags", query);
    }

    return this.http.get<DamebooruPostListDto>(`${this.baseUrl}/posts`, {
      params,
    });
  }

  // --- Jobs ---
  getJobs(): Observable<JobViewModel[]> {
    return this.http.get<JobViewModel[]>(`${this.baseUrl}/jobs`);
  }

  getJobHistory(pageSize = 20, page = 1): Observable<JobHistoryResponse> {
    return this.http.get<JobHistoryResponse>(
      `${this.baseUrl}/jobs/history?pageSize=${pageSize}&page=${page}`,
    );
  }

  getJobSchedules(): Observable<ScheduledJob[]> {
    return this.http.get<ScheduledJob[]>(`${this.baseUrl}/jobs/schedules`);
  }

  updateJobSchedule(
    id: number,
    schedule: Pick<ScheduledJob, "cronExpression" | "isEnabled">,
  ): Observable<ScheduledJob> {
    return this.http.put<ScheduledJob>(
      `${this.baseUrl}/jobs/schedules/${id}`,
      schedule,
    );
  }

  previewCronExpression(
    expression: string,
    count = 5,
  ): Observable<CronPreview> {
    const params = new HttpParams()
      .set("expression", expression)
      .set("count", String(count));

    return this.http.get<CronPreview>(`${this.baseUrl}/jobs/cron-preview`, {
      params,
    });
  }

  startJob(key: string, mode: JobMode = "missing"): Observable<{ jobId: number }> {
    return this.http.post<{ jobId: number }>(
      `${this.baseUrl}/jobs/${key}/start?mode=${mode}`,
      {},
    );
  }

  cancelJob(jobId: number): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/jobs/${jobId}/cancel`, {});
  }

  scanLibrary(libraryId: number): Observable<void> {
    return this.http.post<void>(
      `${this.baseUrl}/libraries/${libraryId}/scan`,
      {},
    );
  }

  getPost(id: number): Observable<DamebooruPostDto> {
    return this.http.get<DamebooruPostDto>(`${this.baseUrl}/posts/${id}`);
  }

  getThumbnailUrl(contentHash: string): string {
    return this.joinMediaUrl(`/thumbnails/200/${contentHash}.webp`);
  }

  getPreviewUrl(contentHash: string): string {
    return this.joinMediaUrl(`/previews/${contentHash}.webp`);
  }

  /** Keyed by content hash too, since a post's content can be replaced. */
  getPostContentUrl(post: { id: number; contentHash: string }): string {
    return this.joinMediaUrl(`${this.baseUrl}/posts/${post.id}/content?v=${post.contentHash}`);
  }

  getBetterCopyContentUrl(postId: number, provider: AutoTagProvider): string {
    return this.joinMediaUrl(`${this.baseUrl}/posts/${postId}/better-copies/${provider}/content`);
  }

  replaceWithBetterCopy(postId: number, provider: AutoTagProvider): Observable<DamebooruPostDto> {
    return this.http.post<DamebooruPostDto>(`${this.baseUrl}/posts/${postId}/better-copies/${provider}/replace`, null);
  }

  getStatsOverview(): Observable<StatsOverviewDto> {
    return this.http.get<StatsOverviewDto>(`${this.baseUrl}/stats/overview`);
  }

  getStatsGrowth(dateKind: StatsGrowthDateKind = 'Imported'): Observable<StatsGrowthDto> {
    const params = new HttpParams().set('dateKind', dateKind);
    return this.http.get<StatsGrowthDto>(`${this.baseUrl}/stats/growth`, { params });
  }

  getStatsStorage(): Observable<StatsStorageDto> {
    return this.http.get<StatsStorageDto>(`${this.baseUrl}/stats/storage`);
  }

  getStatsTags(): Observable<StatsTagsDto> {
    return this.http.get<StatsTagsDto>(`${this.baseUrl}/stats/tags`);
  }

  getStatsMaintenance(): Observable<StatsMaintenanceDto> {
    return this.http.get<StatsMaintenanceDto>(`${this.baseUrl}/stats/maintenance`);
  }

  getAutoTagDiscoverySettings(): Observable<AutoTagDiscoverySettings> {
    return this.http.get<AutoTagDiscoverySettings>(`${this.baseUrl}/settings/auto-tagging`);
  }

  updateAutoTagDiscoverySettings(settings: AutoTagDiscoverySettings): Observable<AutoTagDiscoverySettings> {
    return this.http.put<AutoTagDiscoverySettings>(`${this.baseUrl}/settings/auto-tagging`, settings);
  }

  previewSauceNaoPrivacyImage(file: File): Observable<Blob> {
    const formData = new FormData();
    formData.append('file', file);

    return this.http.post(
      `${this.baseUrl}/settings/auto-tagging/saucenao-privacy-preview`,
      formData,
      { responseType: 'blob' },
    );
  }

  getAiTaggingSettings(): Observable<AiTaggingSettings> {
    return this.http.get<AiTaggingSettings>(`${this.baseUrl}/settings/ai-tagging`);
  }

  updateAiTaggingSettings(settings: AiTaggingSettings): Observable<AiTaggingSettings> {
    return this.http.put<AiTaggingSettings>(`${this.baseUrl}/settings/ai-tagging`, settings);
  }

  getDuplicateDetectionSettings(): Observable<DuplicateDetectionSettings> {
    return this.http.get<DuplicateDetectionSettings>(`${this.baseUrl}/settings/duplicates`);
  }

  updateDuplicateDetectionSettings(settings: DuplicateDetectionSettings): Observable<DuplicateDetectionSettings> {
    return this.http.put<DuplicateDetectionSettings>(`${this.baseUrl}/settings/duplicates`, settings);
  }

  getTags(
    query = "",
    offset = 0,
    limit = 100,
  ): Observable<PagedSearchResult<DamebooruTagDto>> {
    const page = Math.floor(offset / limit) + 1;
    const params = new HttpParams()
      .set("query", query)
      .set("page", page.toString())
      .set("pageSize", limit.toString());

    return this.http
      .get<
        DamebooruPagedResponse<DamebooruTagDto>
      >(`${this.baseUrl}/tags`, { params })
      .pipe(
        map((response) => {
          const results = response.items || response.Items || [];

          return {
            query,
            offset,
            limit,
            total: response.totalCount || response.TotalCount || 0,
            results,
          };
        }),
      );
  }

  getPostsAround(
    id: number,
    query = "",
    window = 1,
    before?: number,
    after?: number,
  ): Observable<DamebooruPostsAroundDto> {
    let params = new HttpParams();
    if (query) {
      params = params.set("tags", query);
    }
    params = params.set("window", String(window));
    if (before !== undefined) {
      params = params.set("before", String(before));
    }
    if (after !== undefined) {
      params = params.set("after", String(after));
    }

    return this.http.get<DamebooruPostsAroundDto>(
      `${this.baseUrl}/posts/${id}/around`,
      { params },
    );
  }

  getLibraryPostsAround(
    libraryId: number,
    postId: number,
    path = "",
    order: FolderPostOrder = "Date",
    window = 1,
    before?: number,
    after?: number,
  ): Observable<DamebooruPostsAroundDto> {
    let params = new HttpParams();
    if (path.trim().length > 0) {
      params = params.set("path", path.trim());
    }
    params = params.set("order", order);
    params = params.set("window", String(window));
    if (before !== undefined) {
      params = params.set("before", String(before));
    }
    if (after !== undefined) {
      params = params.set("after", String(after));
    }

    return this.http.get<DamebooruPostsAroundDto>(
      `${this.baseUrl}/libraries/${libraryId}/posts/${postId}/around`,
      { params },
    );
  }

  /** The sources default to manual. */
  addPostTag(id: number, name: string, sources?: PostTagSource[]): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/posts/${id}/tags`, { name, sources });
  }

  removePostTag(id: number, name: string): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/posts/${id}/tags`, { params: { name } });
  }

  setPostSources(id: number, sources: string[]): Observable<void> {
    return this.http.put<void>(`${this.baseUrl}/posts/${id}/sources`, sources);
  }

  autoTagPost(id: number): Observable<AutoTagPostResult> {
    return this.http.post<AutoTagPostResult>(`${this.baseUrl}/posts/${id}/auto-tag`, {});
  }

  /** Marks the booru's match as the wrong picture and removes the tags it brought. */
  rejectBooruMatch(postId: number, booru: AutoTagProvider): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/posts/${postId}/booru-matches/${booru}`);
  }

  applyAiTags(id: number): Observable<AiTagPostResult> {
    return this.http.post<AiTagPostResult>(`${this.baseUrl}/posts/${id}/ai-tags`, {});
  }

  favoritePost(id: number): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/posts/${id}/favorite`, {});
  }

  unfavoritePost(id: number): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/posts/${id}/favorite`);
  }

  /** The source defaults to manual. */
  setPostRating(id: number, rating: PostRating | null, source?: PostRatingSource): Observable<void> {
    return this.http.put<void>(`${this.baseUrl}/posts/${id}/rating`, { rating, source });
  }

  getManagedTags(
    query = "",
    offset = 0,
    limit = 200,
    sortBy?: string,
    sortDirection?: "asc" | "desc",
  ): Observable<PagedSearchResult<ManagedTag>> {
    const page = Math.floor(offset / limit) + 1;
    let params = new HttpParams()
      .set("query", query)
      .set("page", page.toString())
      .set("pageSize", limit.toString());

    if (sortBy) {
      params = params.set("sortBy", sortBy);
    }

    if (sortDirection) {
      params = params.set("sortDirection", sortDirection);
    }

    return this.http
      .get<
        DamebooruPagedResponse<ManagedTag>
      >(`${this.baseUrl}/tags`, { params })
      .pipe(
        map((response) => ({
          query,
          offset,
          limit,
          total: response.totalCount || response.TotalCount || 0,
          results: (response.items || response.Items || []) as ManagedTag[],
        })),
      );
  }

  createManagedTag(
    name: string,
    category: TagCategoryKind,
  ): Observable<ManagedTag> {
    return this.http.post<ManagedTag>(`${this.baseUrl}/tags`, {
      name,
      category,
    });
  }

  updateManagedTag(
    id: number,
    name: string,
    category: TagCategoryKind,
  ): Observable<void> {
    return this.http.put<void>(`${this.baseUrl}/tags/${id}`, {
      name,
      category,
    });
  }

  mergeTag(sourceTagId: number, targetTagId: number): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/tags/${sourceTagId}/merge`, {
      targetTagId,
    });
  }

  deleteManagedTag(id: number): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/tags/${id}`);
  }

  getTagAliases(id: number): Observable<string[]> {
    return this.http.get<string[]>(`${this.baseUrl}/tags/${id}/aliases`);
  }

  addTagAlias(id: number, name: string): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/tags/${id}/aliases`, { name });
  }

  removeTagAlias(id: number, name: string): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/tags/${id}/aliases/${encodeURIComponent(name)}`);
  }

  getTagImplications(id: number): Observable<TagImplications> {
    return this.http.get<TagImplications>(`${this.baseUrl}/tags/${id}/implications`);
  }

  addTagImplication(id: number, impliedTagId: number): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/tags/${id}/implications`, { impliedTagId });
  }

  removeTagImplication(id: number, impliedTagId: number): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/tags/${id}/implications/${impliedTagId}`);
  }

  getAllTagImplications(query: string): Observable<TagImplicationList> {
    return this.http.get<TagImplicationList>(`${this.baseUrl}/tags/implications`, { params: new HttpParams().set("query", query) });
  }

  removeTagImplications(pairs: TagImplicationPair[]): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/tags/implications/removals`, { pairs });
  }

  addTagImplications(pairs: TagImplicationPair[]): Observable<TagImplicationBulkResult> {
    return this.http.post<TagImplicationBulkResult>(`${this.baseUrl}/tags/implications`, { pairs });
  }

  getTagImplicationSuggestions(filter: TagImplicationSuggestionFilter): Observable<TagImplicationSuggestionList> {
    let params = new HttpParams()
      .set("minSharePercent", filter.minSharePercent)
      .set("minPosts", filter.minPosts);
    for (const category of filter.tagCategories) {
      params = params.append("tagCategories", category);
    }
    for (const category of filter.impliedCategories) {
      params = params.append("impliedCategories", category);
    }

    return this.http.get<TagImplicationSuggestionList>(`${this.baseUrl}/tags/implication-suggestions`, { params });
  }

  dismissTagImplicationSuggestions(pairs: TagImplicationPair[]): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/tags/implication-suggestions/dismissals`, { pairs });
  }

  // --- Duplicates ---
  getDuplicateGroups(): Observable<DuplicateGroup[]> {
    return this.http.get<DuplicateGroup[]>(`${this.baseUrl}/duplicates`);
  }

  getExactDuplicateClusters(): Observable<ExactDuplicateCluster[]> {
    return this.http.get<ExactDuplicateCluster[]>(`${this.baseUrl}/duplicates/exact`);
  }

  /** Any two posts as a group to compare, whether or not the scan suggested them. */
  getDuplicateComparison(postAId: number, postBId: number): Observable<DuplicateGroup> {
    return this.http.get<DuplicateGroup>(`${this.baseUrl}/duplicates/compare/${postAId}/${postBId}`);
  }

  mergeDuplicates(keepPostId: number, removePostIds: number[], deleteFiles: boolean): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/duplicates/merge`, { keepPostId, removePostIds, deleteFiles });
  }

  getVariantGroups(): Observable<DuplicateGroup[]> {
    return this.http.get<DuplicateGroup[]>(`${this.baseUrl}/duplicates/variants`);
  }

  markVariants(postIds: number[]): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/duplicates/variants`, { postIds });
  }

  /** Takes the posts out of their variant group, back into the review queue. */
  returnVariantsToReview(postIds: number[]): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/duplicates/variants/return-to-review`, { postIds });
  }

  /** Marks the posts as not related to each other and to the other posts. */
  markNotRelated(postIds: number[], otherPostIds: number[]): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/duplicates/not-related`, { postIds, otherPostIds });
  }

  returnNotRelatedToReview(postIds: number[], otherPostIds: number[]): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/duplicates/not-related/return-to-review`, { postIds, otherPostIds });
  }

  resetNotRelated(): Observable<{ removed: number }> {
    return this.http.delete<{ removed: number }>(`${this.baseUrl}/duplicates/not-related`);
  }

  excludeDuplicatePost(postId: number): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/duplicates/posts/${postId}/exclude`, {});
  }

  deleteDuplicatePost(postId: number): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/duplicates/posts/${postId}/delete`, {});
  }

  excludeExactDuplicateFile(postFileId: number): Observable<void> {
    return this.http.post<void>(
      `${this.baseUrl}/duplicates/exact/exclude/${postFileId}`,
      {},
    );
  }

  deleteExactDuplicateFile(postFileId: number): Observable<void> {
    return this.http.post<void>(
      `${this.baseUrl}/duplicates/exact/delete/${postFileId}`,
      {},
    );
  }

  getExcludedFiles(): Observable<ExcludedFile[]> {
    return this.http.get<ExcludedFile[]>(`${this.baseUrl}/duplicates/excluded`);
  }

  unexcludeFile(id: number): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/duplicates/excluded/${id}`);
  }

  clearExcludedFiles(): Observable<ClearExcludedFilesResponse> {
    return this.http.delete<ClearExcludedFilesResponse>(
      `${this.baseUrl}/duplicates/excluded`,
    );
  }

  getExcludedFileContentUrl(id: number): string {
    return this.joinMediaUrl(
      `${this.baseUrl}/duplicates/excluded/${id}/content`,
    );
  }

  lookupDuplicates(file: File): Observable<DuplicateLookupResponse> {
    const formData = new FormData();
    formData.append("file", file);

    return this.http.post<DuplicateLookupResponse>(
      `${this.baseUrl}/duplicates/lookup`,
      formData,
    );
  }

  lookupDuplicatesByHash(request: DuplicateHashLookupRequest): Observable<DuplicateLookupResponse> {
    return this.http.post<DuplicateLookupResponse>(
      `${this.baseUrl}/duplicates/lookup/exact`,
      request,
    );
  }

  getLogs(options?: {
    level?: string;
    category?: string;
    contains?: string;
    beforeId?: number;
    take?: number;
  }): Observable<AppLogList> {
    let params = new HttpParams();

    if (options?.level) {
      params = params.set("level", options.level);
    }

    if (options?.category) {
      params = params.set("category", options.category);
    }

    if (options?.contains) {
      params = params.set("contains", options.contains);
    }

    if (typeof options?.beforeId === "number") {
      params = params.set("beforeId", String(options.beforeId));
    }

    if (typeof options?.take === "number") {
      params = params.set("take", String(options.take));
    }

    return this.http.get<AppLogList>(`${this.baseUrl}/logs`, { params });
  }
}
