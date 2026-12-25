import { afterRenderEffect, ChangeDetectionStrategy, Component, computed, ElementRef, inject, input, viewChild } from '@angular/core';
import { closeEllipsisGap } from './ellipsis-gap';

const TAIL_LENGTH = 12;

/**
 * Shortens text in the middle, so the end of a file name stays visible. Only the first part shrinks,
 * which leaves the shortening to CSS.
 */
@Component({
  selector: 'app-middle-ellipsis',
  templateUrl: './middle-ellipsis.component.html',
  host: {
    class: 'flex min-w-0 overflow-hidden',
    '(copy)': 'onCopy($event)',
  },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MiddleEllipsisComponent {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly text = input.required<string>();
  private readonly head = viewChild.required<ElementRef<HTMLElement>>('head');

  protected readonly parts = computed(() => {
    // Spread by code point, so an emoji isn't cut in half.
    const characters = [...this.text()];
    return {
      head: characters.slice(0, -TAIL_LENGTH).join(''),
      tail: characters.slice(-TAIL_LENGTH).join(''),
    };
  });

  constructor() {
    afterRenderEffect(onCleanup => {
      this.parts();
      onCleanup(closeEllipsisGap(this.head().nativeElement));
    });
  }

  /** Browsers put a line break between the two parts when copying. */
  protected onCopy(event: ClipboardEvent): void {
    const selection = window.getSelection();
    if (!selection?.rangeCount || !this.host.nativeElement.contains(selection.getRangeAt(0).commonAncestorContainer)) {
      return;
    }

    event.clipboardData?.setData('text/plain', selection.toString().replace(/[\r\n]+/g, ''));
    event.preventDefault();
  }
}
