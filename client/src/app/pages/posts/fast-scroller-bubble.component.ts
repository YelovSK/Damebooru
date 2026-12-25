import { DecimalPipe } from "@angular/common";
import { ChangeDetectionStrategy, Component, inject } from "@angular/core";

import { PostsRangeCacheStore } from "./posts-range-cache.store";

// Reads the offset from the store instead of an input: binding it in the posts template would recheck the whole grid on every scroll step.
@Component({
  selector: "app-fast-scroller-bubble",
  imports: [DecimalPipe],
  templateUrl: "./fast-scroller-bubble.component.html",
  host: {
    class:
      "pointer-events-none absolute top-1/2 right-[calc(100%+3px)] inline-flex h-9 min-w-[74px] -translate-y-1/2 items-center justify-center whitespace-nowrap rounded-full border border-line-strong bg-surface px-[0.72rem] text-xs font-bold text-fg",
  },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FastScrollerBubbleComponent {
  readonly currentOffset = inject(PostsRangeCacheStore).currentOffset;
}
