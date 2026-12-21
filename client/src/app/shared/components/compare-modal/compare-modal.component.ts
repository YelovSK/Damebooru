import { ChangeDetectionStrategy, Component, HostListener, type TemplateRef, computed, input, output, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { ModalComponent } from '@shared/components/modal/modal.component';
import { ZoomPanContainerComponent, ZoomPanSync } from '@shared/components/zoom-pan-container/zoom-pan-container.component';
import { DimensionsPipe } from '@shared/pipes/dimensions.pipe';
import { FileSizePipe } from '@shared/pipes/file-size.pipe';
import { getPixelCount } from '@shared/utils/utils';

export type CompareMode = 'side-by-side' | 'flip';
export type CompareSide = 'left' | 'right';

export interface CompareItem {
  /** Short name for the flip switch, like "A" or "Current". */
  label: string;
  name: string;
  contentUrl: string;
  isVideo: boolean;
  width: number | null;
  height: number | null;
  sizeBytes: number | null;
  format?: string;
  badge?: string;
}

export interface ComparePanelContext {
  $implicit: CompareItem;
  other: CompareItem;
  side: CompareSide;
  flipping: boolean;
}

/** Shows two images or videos next to each other, or on top of each other to flip between, with synced zoom. */
@Component({
  selector: 'app-compare-modal',
  standalone: true,
  imports: [NgTemplateOutlet, ModalComponent, ZoomPanContainerComponent, DimensionsPipe, FileSizePipe],
  templateUrl: './compare-modal.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CompareModalComponent {
  readonly title = input('Compare');
  readonly left = input.required<CompareItem>();
  readonly right = input.required<CompareItem>();
  /** Replaces the plain item name. */
  readonly nameTemplate = input<TemplateRef<ComparePanelContext> | null>(null);
  readonly actionsTemplate = input<TemplateRef<ComparePanelContext> | null>(null);
  readonly footerTemplate = input<TemplateRef<ComparePanelContext> | null>(null);

  readonly closed = output<void>();

  readonly mode = signal<CompareMode>('side-by-side');
  readonly shownSide = signal<CompareSide>('left');
  readonly zoomSync = new ZoomPanSync();
  private readonly isCompactViewport = signal(this.resolveIsCompactViewport());
  private readonly failedUrls = signal<ReadonlySet<string>>(new Set());

  readonly flipping = computed(() => this.isCompactViewport() || this.mode() === 'flip');
  readonly panels = computed<ComparePanelContext[]>(() => {
    const left = this.left();
    const right = this.right();
    const flipping = this.flipping();
    return [
      { $implicit: left, other: right, side: 'left', flipping },
      { $implicit: right, other: left, side: 'right', flipping },
    ];
  });

  @HostListener('window:resize')
  onWindowResize(): void {
    this.isCompactViewport.set(this.resolveIsCompactViewport());
  }

  @HostListener('document:keydown.space', ['$event'])
  onSpace(event: Event): void {
    if (!this.flipping() || (event.target as HTMLElement | null)?.closest('input, textarea, [contenteditable]')) {
      return;
    }

    event.preventDefault();
    this.shownSide.update(side => side === 'left' ? 'right' : 'left');
  }

  reset(): void {
    this.shownSide.set('left');
    this.zoomSync.publish({ zoomLevel: 1, panX: 0, panY: 0 });
  }

  hasFailed(item: CompareItem): boolean {
    return this.failedUrls().has(item.contentUrl);
  }

  onMediaError(item: CompareItem): void {
    this.failedUrls.update(urls => new Set(urls).add(item.contentUrl));
  }

  hasMorePixels(item: CompareItem, other: CompareItem): boolean {
    return getPixelCount(item) > getPixelCount(other);
  }

  private resolveIsCompactViewport(): boolean {
    return typeof window !== 'undefined' && window.matchMedia('(max-width: 767px)').matches;
  }
}
