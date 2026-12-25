/*
 * CSS cuts text at a whole letter, which leaves a gap of up to one letter between the ellipsis and what follows.
 * This slides the following element left over that gap. Text is measured on a canvas and moved with a transform,
 * so neither causes a layout, and the observer runs before the browser paints.
 */

const ELLIPSIS = '…';
const canvas = document.createElement('canvas').getContext('2d');

const observer = new ResizeObserver(entries => {
  // All reads come before the writes, since reading styles after a write makes the browser recalculate them.
  const shifts = entries.map(({ target, contentRect }) => ({
    next: target.nextElementSibling as HTMLElement | null,
    gap: measureGap(target, contentRect.width),
  }));

  for (const { next, gap } of shifts) {
    if (next) {
      next.style.transform = gap > 0 ? `translateX(${-gap}px)` : '';
    }
  }
});

/** Keeps the element after `truncated` next to its ellipsis. Call again when the text changes. */
export function closeEllipsisGap(truncated: Element): () => void {
  observer.observe(truncated);
  return () => observer.unobserve(truncated);
}

function measureGap(element: Element, width: number): number {
  if (!canvas || element.scrollWidth <= element.clientWidth) {
    return 0;
  }

  canvas.font = getComputedStyle(element).font;
  const available = width - canvas.measureText(ELLIPSIS).width;
  const characters = [...(element.textContent ?? '')];
  const measure = (count: number) => canvas.measureText(characters.slice(0, count).join('')).width;

  let fitting = 0;
  let tooMany = characters.length;
  while (tooMany - fitting > 1) {
    const middle = (fitting + tooMany) >> 1;
    if (measure(middle) <= available) {
      fitting = middle;
    } else {
      tooMany = middle;
    }
  }

  return Math.max(0, available - measure(fitting));
}
