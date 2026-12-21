import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CdkMenuTrigger } from '@angular/cdk/menu';
import { DamebooruService } from '@services/api/damebooru/damebooru.service';
import { type DuplicatePostFile } from '@models';
import { ButtonDirective, TooltipDirective, MenuDirective, MenuItemDirective } from '@shared/directives';
import { type CompareItem, CompareModalComponent, type CompareSide } from '@shared/components/compare-modal/compare-modal.component';
import { FileNamePipe } from '@shared/pipes/file-name.pipe';
import { DimensionsPipe } from '@shared/pipes/dimensions.pipe';
import { formatPathForDisplay, getFileFormat, getFileNameFromPath } from '@shared/utils/utils';

export interface DuplicateComparePost {
  id: number;
  relativePath: string;
  width: number | null;
  height: number | null;
  sizeBytes: number;
  fileModifiedDate: string;
  contentHash: string;
  isRecommendedKeep: boolean;
  files: DuplicatePostFile[];
  contentType?: string;
}

export interface DuplicateCompareGroup {
  key: string;
  duplicateGroupId: number;
  similarityPercent: number | null;
  posts: DuplicateComparePost[];
}

@Component({
  selector: 'app-duplicate-compare-overlay',
  standalone: true,
  imports: [
    CompareModalComponent,
    DimensionsPipe,
    RouterLink,
    CdkMenuTrigger,
    MenuDirective,
    MenuItemDirective,
    ButtonDirective,
    TooltipDirective,
    FileNamePipe,
  ],
  templateUrl: './duplicate-compare-overlay.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DuplicateCompareOverlayComponent {
  private readonly damebooru = inject(DamebooruService);
  private readonly compareModal = viewChild(CompareModalComponent);

  readonly group = input.required<DuplicateCompareGroup>();

  readonly closed = output<void>();
  readonly excludePost = output<DuplicateComparePost>();
  readonly deletePost = output<DuplicateComparePost>();

  private readonly selectedLeftId = signal<number | null>(null);
  private readonly selectedRightId = signal<number | null>(null);

  /** With only two posts there is nothing to pick, so the panels show plain names instead of selectors. */
  readonly canChoosePosts = computed(() => this.group().posts.length > 2);

  private readonly leftPost = computed(() => {
    const posts = this.group().posts;
    return posts.find(post => post.id === this.selectedLeftId()) ?? posts[0];
  });

  private readonly rightPost = computed(() => {
    const posts = this.group().posts;
    const left = this.leftPost();
    const others = posts.filter(post => post.id !== left.id);
    return others.find(post => post.id === this.selectedRightId()) ?? others[0] ?? left;
  });

  readonly leftItem = computed(() => this.toCompareItem('A', this.leftPost()));
  readonly rightItem = computed(() => this.toCompareItem('B', this.rightPost()));

  constructor() {
    effect(() => {
      const [left, right] = this.group().posts;
      this.selectedLeftId.set(left.id);
      this.selectedRightId.set(right?.id ?? null);
      untracked(() => this.compareModal()?.reset());
    });
  }

  getPost(side: CompareSide): DuplicateComparePost {
    return side === 'left' ? this.leftPost() : this.rightPost();
  }

  selectPost(side: CompareSide, post: DuplicateComparePost): void {
    (side === 'left' ? this.selectedLeftId : this.selectedRightId).set(post.id);
  }

  getFormat(post: DuplicateComparePost): string {
    return getFileFormat(post.relativePath, post.contentType);
  }

  getFolder(post: DuplicateComparePost): string {
    const separator = Math.max(post.relativePath.lastIndexOf('/'), post.relativePath.lastIndexOf('\\'));
    return formatPathForDisplay(separator < 0 ? '' : post.relativePath.slice(0, separator)) || '(library root)';
  }

  private toCompareItem(label: string, post: DuplicateComparePost): CompareItem {
    return {
      label,
      name: getFileNameFromPath(post.relativePath),
      contentUrl: this.damebooru.getPostContentUrl(post),
      isVideo: post.contentType?.startsWith('video/') ?? false,
      width: post.width,
      height: post.height,
      sizeBytes: post.sizeBytes,
      format: this.getFormat(post),
      badge: post.isRecommendedKeep ? '✓ Best' : undefined,
    };
  }
}
