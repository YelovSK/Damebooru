export type Safety = "safe" | "sketchy" | "unsafe";

export interface PagedSearchResult<T> {
  query: string;
  offset: number;
  limit: number;
  total: number;
  results: T[];
}

export interface AuthSessionResponse {
  username: string;
  isAuthenticated: boolean;
  authEnabled: boolean;
}

export interface LibraryPathPrefix {
  id: number;
  path: string;
  createdDate: string;
}

export enum LibraryKind {
  Library = 0,
  Inbox = 1,
}

export interface Library {
  id: number;
  name: string;
  path: string;
  kind: LibraryKind;
  scanIntervalHours: number;
  postCount: number;
  totalSizeBytes: number;
  lastImportDate: string | null;
  ignoredPaths: LibraryPathPrefix[];
  autoTagExcludedPaths: LibraryPathPrefix[];
}

export interface FolderLocation {
  libraryId: number;
  folder: string;
}

export interface DestinationFolder extends FolderLocation {
  libraryName: string;
  postCount: number;
}

export interface FolderSuggestion extends FolderLocation {
  score: number;
  reasons: string[];
}

export interface PostFolderSuggestions {
  postId: number;
  /** An image the AI tagger hasn't seen yet. */
  needsPrediction: boolean;
  /** Folders already holding a copy; the inbox file is then a duplicate and gets no suggestions. */
  existingLocations: FolderLocation[];
  suggestions: FolderSuggestion[];
}

export interface SortInboxPost {
  postId: number;
  /** The first destination gets the file; the rest get copies. */
  destinations: FolderLocation[];
}

export interface SortInboxPostResult {
  postId: number;
  error: string | null;
  warning: string | null;
  locations: { libraryId: number; relativePath: string }[];
}

export interface InboxPostResult {
  postId: number;
  error: string | null;
}

export interface AddLibraryIgnoredPathResult {
  ignoredPath: LibraryPathPrefix;
  removedPostCount: number;
}

export interface AddLibraryAutoTagExcludedPathResult {
  excludedPath: LibraryPathPrefix;
}

export interface LibraryBrowseBreadcrumb {
  name: string;
  path: string;
}

export interface LibraryFolderNode {
  name: string;
  path: string;
  recursivePostCount: number;
  hasChildren: boolean;
}

export interface LibraryBrowseResponse {
  libraryId: number;
  libraryName: string;
  currentPath: string;
  recursive: boolean;
  page: number;
  pageSize: number;
  totalCount: number;
  breadcrumbs: LibraryBrowseBreadcrumb[];
  childFolders: LibraryFolderNode[];
  posts: DamebooruPostDto[];
}

export enum TagCategoryKind {
  General = 0,
  Artist = 1,
  Character = 2,
  Copyright = 3,
  Meta = 4,
}

export interface ManagedTag {
  id: number;
  name: string;
  category: TagCategoryKind;
  usages: number;
  matchedAlias?: string | null;
}

export interface TagImplications {
  implies: ManagedTag[];
  impliedBy: ManagedTag[];
}

export interface TagImplication {
  tag: ManagedTag;
  impliedTag: ManagedTag;
}

export interface TagImplicationList {
  items: TagImplication[];
  totalCount: number;
}

export interface TagImplicationSuggestion extends TagImplication {
  postCount: number;
  sharedPostCount: number;
}

export interface TagImplicationSuggestionList {
  items: TagImplicationSuggestion[];
  totalCount: number;
}

export interface TagImplicationSuggestionFilter {
  minSharePercent: number;
  minPosts: number;
  tagCategories: TagCategoryKind[];
  impliedCategories: TagCategoryKind[];
}

export interface TagImplicationPair {
  tagId: number;
  impliedTagId: number;
}

export interface TagImplicationBulkResult {
  added: number;
  skipped: number;
}

export interface DamebooruPagedResponse<T> {
  items?: T[];
  Items?: T[];
  totalCount?: number;
  TotalCount?: number;
}

export interface DamebooruTagDto {
  id: number;
  name: string;
  category: TagCategoryKind;
  usages: number;
  sources: PostTagSource[];
  matchedAlias?: string | null;
}

export enum PostRating {
  General = 0,
  Sensitive = 1,
  Questionable = 2,
  Explicit = 3,
}

export enum PostRatingSource {
  Ai = 0,
  Gelbooru = 1,
  Danbooru = 2,
  Manual = 3,
}

export enum PostTagSource {
  Manual = 0,
  Folder = 1,
  Ai = 2,
  Danbooru = 3,
  Gelbooru = 4,
  Implication = 5,
}

export interface DamebooruPostDto {
  id: number;
  libraryId: number;
  libraryName: string | null;
  relativePath: string;
  contentHash: string;
  sizeBytes: number;
  width: number | null;
  height: number | null;
  contentType: string;
  importDate: string;
  fileModifiedDate: string;
  isFavorite: boolean;
  rating?: PostRating | null;
  ratingSource?: PostRatingSource | null;
  sources: string[];
  postFiles: DamebooruPostFileDto[];
  tags: DamebooruTagDto[];
  betterCopies: BetterCopy[];
  /** Only loaded with single posts, not in lists. */
  variantCount: number;
}

/** The same picture on a booru, with more pixels than the post's file. */
export interface BetterCopy {
  provider: AutoTagProvider;
  url: string;
  width: number;
  height: number;
  sizeBytes: number | null;
}

export interface DamebooruPostFileDto {
  libraryId: number;
  libraryName: string | null;
  relativePath: string;
  fileModifiedDate: string;
}

export interface DamebooruPostListDto {
  items: DamebooruPostDto[];
  totalCount: number;
  offset: number;
  limit: number;
}

export interface DamebooruPostsAroundDto {
  items?: DamebooruPostDto[];
  hasPrevious?: boolean;
  hasNext?: boolean;
  offset?: number | null;
  totalCount?: number | null;
}

export type FolderPostOrder = 'Date' | 'Name';

export interface StatsOverviewDto {
  postCount: number;
  unsortedPostCount: number;
  fileCount: number;
  totalSizeBytes: number;
  tagCount: number;
  favoritePostCount: number;
  untaggedPostCount: number;
  sourceCount: number;
  suggestedDuplicateGroupCount: number;
  missingMetadataFileCount: number;
  missingPerceptualHashFileCount: number;
  serverTime: string;
}

export interface StatsGrowthDto {
  cumulativePosts: StatsSeriesPointDto[];
  cumulativeSizeBytes: StatsSeriesPointDto[];
}

export type StatsGrowthDateKind = 'Imported' | 'FileModified';

export interface StatsStorageDto {
  fileCount: number;
  totalSizeBytes: number;
  averageFileSizeBytes: number;
  imageFileCount: number;
  videoFileCount: number;
  contentTypes: StatsStorageBreakdownDto[];
  sizeBuckets: StatsStorageBreakdownDto[];
}

export interface StatsStorageBreakdownDto {
  label: string;
  fileCount: number;
  sizeBytes: number;
}

export interface StatsTagsDto {
  totalTags: number;
  taggedPostCount: number;
  untaggedPostCount: number;
  averageTagsPerPost: number;
  categories: StatsTagCategoryDto[];
  densityBuckets: StatsTagDensityBucketDto[];
}

export interface StatsTagCategoryDto {
  category: TagCategoryKind;
  tagCount: number;
  postCount: number;
}

export interface StatsTagDensityBucketDto {
  label: string;
  postCount: number;
}

export interface StatsMaintenanceDto {
  missingMetadataFileCount: number;
  missingPerceptualHashFileCount: number;
  unknownContentTypeFileCount: number;
  untaggedPostCount: number;
  sourcelessPostCount: number;
  duplicates: StatsDuplicateHealthDto;
  failedJobsLast7Days: number;
  recentFailedJobs: StatsRecentFailedJobDto[];
}

export interface StatsDuplicateHealthDto {
  suggestedGroups: number;
  suggestedPostCount: number;
  variantGroups: number;
}

export interface StatsRecentFailedJobDto {
  id: number;
  jobKey: JobKey;
  jobName: string;
  status: JobStatus;
  startTime: string;
  endTime?: string;
  errorMessage?: string;
}

export interface StatsSeriesPointDto {
  periodStart: string;
  label: string;
  value: number;
}

export enum JobStatus {
  Idle = 0,
  Running = 1,
  Completed = 2,
  Failed = 3,
  Cancelled = 4,
}

export const KNOWN_JOB_KEYS = [
  "scan-all-libraries",
  "extract-metadata",
  "compute-similarity",
  "find-duplicates",
  "hardlink-exact-duplicate-files",
  "generate-thumbnails",
  "cleanup-orphaned-thumbnails",
  "cleanup-invalid-exclusions",
  "auto-tag-posts",
  "ai-tag-posts",
  "export-library-metadata",
] as const;

export type KnownJobKey = (typeof KNOWN_JOB_KEYS)[number];
export type JobKey = KnownJobKey | (string & {});

export function isKnownJobKey(key: string): key is KnownJobKey {
  return (KNOWN_JOB_KEYS as readonly string[]).includes(key);
}

export type JobMode = "missing" | "all";

export interface JobState {
  activityText?: string;
  finalText?: string;
  progressCurrent?: number;
  progressTotal?: number;
}

export interface JobInfo {
  id: string;
  executionId?: number;
  key: JobKey;
  name: string;
  status: JobStatus;
  state: JobState;
  startTime?: string;
  endTime?: string;
}

export interface JobViewModel {
  key: JobKey;
  name: string;
  description: string;
  supportsAllMode: boolean;
  schedulable: boolean;
  isRunning: boolean;
  activeJobInfo?: JobInfo;
}

export interface JobExecution {
  id: number;
  jobKey: JobKey;
  jobName: string;
  status: JobStatus;
  startTime: string;
  endTime?: string;
  errorMessage?: string;
  state?: JobState;
}

export interface JobHistoryResponse {
  items: JobExecution[];
  total: number;
}

export interface RelatedPosts {
  variants: RelatedPost[];
  similar: RelatedPost[];
  pdqHash: string | null;
}

export interface RelatedPost {
  id: number;
  libraryId: number;
  libraryName: string;
  relativePath: string;
  width: number | null;
  height: number | null;
  sizeBytes: number;
  contentType: string;
  contentHash: string;
  /** Set only for similar posts. */
  similarityPercent: number | null;
}

export interface DuplicateLookupMatch {
  id: number;
  libraryId: number;
  libraryName: string;
  relativePath: string;
  contentHash: string;
  width: number | null;
  height: number | null;
  contentType: string;
  sizeBytes: number;
  importDate: string;
  fileModifiedDate: string;
  similarityPercent: number | null;
}

export interface DuplicateLookupResponse {
  fileName: string;
  contentType: string;
  sizeBytes: number;
  contentHash: string;
  perceptualHashComputed: boolean;
  perceptualUnavailableReason: string | null;
  exactMatches: DuplicateLookupMatch[];
  perceptualMatches: DuplicateLookupMatch[];
}

export interface DuplicateHashLookupRequest {
  fileName: string;
  contentType: string;
  sizeBytes: number;
  contentHash: string;
}

export interface ScheduledJob {
  id: number;
  jobKey: JobKey;
  jobName: string;
  cronExpression: string;
  isEnabled: boolean;
  lastRun?: string;
  nextRun?: string;
  upcomingRuns: string[];
}

export interface CronPreview {
  isValid: boolean;
  error?: string;
  nextRuns: string[];
}

export interface UpdatePostMetadata {
  tagsWithSources?: UpdatePostTagInput[];
  sources?: string[];
  safety?: Safety;
  version?: string;
}

export interface AutoTagPostResult {
  scanStatus: number;
  addedTags: number;
  removedTags: number;
  updatedTagCategories: number;
  addedSources: number;
  post: DamebooruPostDto;
}

export enum AutoTagProvider {
  SauceNao = 0,
  Danbooru = 1,
  Gelbooru = 2,
  Iqdb = 3,
}

export enum AutoTagScanStatus {
  Pending = 0,
  InProgress = 1,
  Partial = 2,
  Completed = 3,
  Failed = 4,
}

export enum AutoTagScanStepKind {
  Discovery = 0,
  Metadata = 1,
}

export enum AutoTagScanStepStatus {
  Pending = 0,
  Running = 1,
  Succeeded = 2,
  RetryableFailure = 3,
  PermanentFailure = 4,
  Skipped = 5,
}

export interface PostAutoTagStatus {
  hasScan: boolean;
  scanStatus: AutoTagScanStatus | null;
  lastStartedAtUtc: string | null;
  lastCompletedAtUtc: string | null;
  discoveryProviders: PostAutoTagProviderStatus[];
  metadataProviders: PostAutoTagProviderStatus[];
  candidates: PostAutoTagCandidate[];
}

export interface PostAutoTagProviderStatus {
  provider: AutoTagProvider;
  kind: AutoTagScanStepKind;
  status: AutoTagScanStepStatus | null;
  isEnabled: boolean;
  attemptCount: number;
  lastAttemptAtUtc: string | null;
  nextRetryAtUtc: string | null;
  lastError: string | null;
  externalPostId: number | null;
  tagCount: number;
  sourceCount: number;
}

export interface PostAutoTagCandidate {
  discoveryProvider: AutoTagProvider;
  provider: AutoTagProvider;
  externalPostId: number;
  similarity: number;
  canonicalUrl: string;
}

export interface AiTagSuggestion {
  name: string;
  score: number;
  category: TagCategoryKind;
  rawCategory: string;
  meetsApplyThreshold: boolean;
}

export interface AiTagPreview {
  enabled: boolean;
  ready: boolean;
  model: string;
  provider: string;
  threshold: number;
  applyThreshold: number;
  minConfidence: number;
  elapsedMilliseconds: number;
  tags: AiTagSuggestion[];
}

export interface AiTagPostResult {
  addedTags: number;
  removedTags: number;
  updatedTagCategories: number;
  preview: AiTagPreview;
  post: DamebooruPostDto;
}

export interface AutoTagDiscoverySettings {
  sauceNaoEnabled: boolean;
  sauceNaoPrivacyMode: boolean;
  iqdbEnabled: boolean;
  danbooruEnabled: boolean;
  gelbooruEnabled: boolean;
}

export interface AiTaggingSettings {
  suggestionThreshold: number;
  applyThreshold: number;
}

export interface DuplicateDetectionSettings {
  perceptualSimilarityThresholdPercent: number;
}

export interface UpdatePostTagInput {
  name: string;
  source: PostTagSource;
}

export interface DuplicatePost {
  id: number;
  libraryId: number;
  libraryName: string;
  relativePath: string;
  contentHash: string;
  width: number | null;
  height: number | null;
  contentType: string;
  sizeBytes: number;
  importDate: string;
  fileModifiedDate: string;
  variantGroupId: number | null;
  files: DuplicatePostFile[];
}

export interface DuplicatePostFile {
  postFileId: number;
  libraryId: number;
  libraryName: string;
  relativePath: string;
}

export interface DuplicateGroup {
  similarityPercent: number | null;
  posts: DuplicatePost[];
  /** The pairs still waiting for a decision, most similar first. */
  suggestedPairs: SuggestedPair[];
}

export interface SuggestedPair {
  postAId: number;
  postBId: number;
  similarityPercent: number | null;
}

export interface ExactDuplicateFile {
  postId: number;
  postFileId: number;
  libraryId: number;
  libraryName: string;
  relativePath: string;
  contentHash: string;
  width: number | null;
  height: number | null;
  contentType: string;
  sizeBytes: number;
  fileModifiedDate: string;
}

export interface ExactDuplicateFolderBucket {
  libraryId: number;
  libraryName: string;
  folderPath: string;
  files: ExactDuplicateFile[];
}

export interface ExactDuplicateCluster {
  contentHash: string;
  fileCount: number;
  folderCount: number;
  hasSameFolderDuplicates: boolean;
  hasCrossFolderDuplicates: boolean;
  folders: ExactDuplicateFolderBucket[];
}

export interface ExcludedFile {
  id: number;
  libraryId: number;
  libraryName: string;
  relativePath: string;
  contentHash: string;
  excludedDate: string;
  reason: string;
}

export interface ClearExcludedFilesResponse {
  removed: number;
}

export interface AppLogEntry {
  id: number;
  timestampUtc: string;
  level: string;
  category: string;
  message: string;
  exception?: string;
  messageTemplate?: string;
  propertiesJson?: string;
}

export interface AppLogList {
  items: AppLogEntry[];
  hasMore: boolean;
}

export interface PostAuditEntry {
  id: number;
  occurredAtUtc: string;
  entity: string;
  operation: string;
  field: string;
  oldValue?: string;
  newValue?: string;
}

export interface PostAuditList {
  items: PostAuditEntry[];
  hasMore: boolean;
}
