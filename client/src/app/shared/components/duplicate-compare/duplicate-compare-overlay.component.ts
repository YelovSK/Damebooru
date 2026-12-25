import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { CdkMenuTrigger } from '@angular/cdk/menu';
import { DamebooruService } from '@services/api/damebooru/damebooru.service';
import { HotkeysService } from '@services/hotkeys.service';
import { type DuplicatePostFile, type SuggestedPair } from '@models';
import { IconComponent } from '@shared/components/icon/icon.component';
import { ButtonDirective, TooltipDirective, MenuDirective, MenuItemDirective } from '@shared/directives';
import { type CompareItem, CompareModalComponent, type CompareSide } from '@shared/components/compare-modal/compare-modal.component';
import { CountdownBarComponent } from '@shared/components/countdown-bar/countdown-bar.component';
import { MiddleEllipsisComponent } from '@shared/components/middle-ellipsis/middle-ellipsis.component';
import { FileNamePipe } from '@shared/pipes/file-name.pipe';
import { DimensionsPipe } from '@shared/pipes/dimensions.pipe';
import { formatPathForDisplay, getFileFormat, getFileNameFromPath } from '@shared/utils/utils';
import { areVariants, describeQualityAdvantage } from './duplicate-posts';

export interface DuplicateComparePost {
  id: number;
  relativePath: string;
  width: number | null;
  height: number | null;
  sizeBytes: number;
  fileModifiedDate: string;
  contentHash: string;
  variantGroupId: number | null;
  files: DuplicatePostFile[];
  contentType?: string;
}

export interface DuplicateCompareGroup {
  key: string;
  similarityPercent: number | null;
  posts: DuplicateComparePost[];
  suggestedPairs: SuggestedPair[];
}

export interface MergeRequest {
  keeper: DuplicateComparePost;
  removed: DuplicateComparePost[];
  /** Otherwise the removed files stay on disk as excluded. */
  deleteFiles: boolean;
}

/** The decision made before the shown pair came up, which can still be undone. */
export interface PreviousDecision {
  message: string;
  /** When it can no longer be undone, in epoch milliseconds, if there is a limit. */
  endsAt: number | null;
}

@Component({
  selector: 'app-duplicate-compare-overlay',
  standalone: true,
  imports: [
    IconComponent,
    CompareModalComponent,
    CountdownBarComponent,
    MiddleEllipsisComponent,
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
  private readonly hotkeys = inject(HotkeysService);
  private readonly compareModal = viewChild(CompareModalComponent);

  readonly group = input.required<DuplicateCompareGroup>();
  /** Position in the review queue, like "3 of 20". Skip only shows up in a queue. */
  readonly progress = input<string | null>(null);
  readonly busy = input(false);
  readonly previousDecision = input<PreviousDecision | null>(null);

  readonly closed = output<void>();
  readonly excludePost = output<DuplicateComparePost>();
  readonly deletePost = output<DuplicateComparePost>();
  readonly merge = output<MergeRequest>();
  readonly markVariants = output<DuplicateComparePost[]>();
  readonly markNotRelated = output<[DuplicateComparePost[], DuplicateComparePost[]]>();
  readonly skip = output<void>();
  readonly undo = output<void>();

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

  readonly alreadyVariants = computed(() => areVariants(this.leftPost(), this.rightPost()));

  readonly similarityPercent = computed(() => {
    const ids = [this.leftPost().id, this.rightPost().id];
    return this.group().suggestedPairs.find(pair => ids.includes(pair.postAId) && ids.includes(pair.postBId))?.similarityPercent ?? null;
  });

  readonly leftItem = computed(() => this.toCompareItem('A', this.leftPost()));
  readonly rightItem = computed(() => this.toCompareItem('B', this.rightPost()));

  constructor() {
    effect(() => {
      const { posts, suggestedPairs } = this.group();
      const pair = suggestedPairs[0];
      const [left, right] = pair ? posts.filter(post => post.id === pair.postAId || post.id === pair.postBId) : posts;
      this.selectedLeftId.set(left.id);
      this.selectedRightId.set(right?.id ?? null);
      untracked(() => this.compareModal()?.reset());
    });

    this.onHotkey('1', () => this.keep('left'));
    this.onHotkey('2', () => this.keep('right'));
    this.onHotkey('3', () => this.onVariants());
    this.onHotkey('4', () => this.onNotRelated());
    this.onHotkey('5', () => {
      if (this.progress() !== null) {
        this.skip.emit();
      }
    });
    this.onHotkey('u', () => {
      if (this.previousDecision()) {
        this.undo.emit();
      }
    });
  }

  keep(side: CompareSide, deleteOther = true): void {
    if (!this.alreadyVariants()) {
      this.merge.emit({ keeper: this.getPost(side), removed: [this.getPost(getOtherSide(side))], deleteFiles: deleteOther });
    }
  }

  onVariants(): void {
    if (!this.alreadyVariants()) {
      this.markVariants.emit([this.leftPost(), this.rightPost()]);
    }
  }

  onNotRelated(): void {
    if (!this.alreadyVariants()) {
      this.markNotRelated.emit([[this.leftPost()], [this.rightPost()]]);
    }
  }

  getPost(side: CompareSide): DuplicateComparePost {
    return side === 'left' ? this.leftPost() : this.rightPost();
  }

  selectPost(side: CompareSide, post: DuplicateComparePost): void {
    (side === 'left' ? this.selectedLeftId : this.selectedRightId).set(post.id);
  }

  getQualityAdvantage(side: CompareSide): string | null {
    return describeQualityAdvantage(this.getPost(side), this.getPost(getOtherSide(side)));
  }

  getFormat(post: DuplicateComparePost): string {
    return getFileFormat(post.relativePath, post.contentType);
  }

  getFolder(post: DuplicateComparePost): string {
    const separator = Math.max(post.relativePath.lastIndexOf('/'), post.relativePath.lastIndexOf('\\'));
    return formatPathForDisplay(separator < 0 ? '' : post.relativePath.slice(0, separator)) || '(library root)';
  }

  readonly getOtherSide = getOtherSide;

  private onHotkey(key: string, action: () => void): void {
    this.hotkeys.on(key).pipe(takeUntilDestroyed()).subscribe(event => {
      const isPlainPress = !event.repeat && !event.ctrlKey && !event.altKey && !event.metaKey;
      if (isPlainPress && !this.busy() && !(event.target as HTMLElement).closest('[role=menu]')) {
        action();
      }
    });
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
    };
  }
}

function getOtherSide(side: CompareSide): CompareSide {
  return side === 'left' ? 'right' : 'left';
}
