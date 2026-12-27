import { afterNextRender, ChangeDetectionStrategy, Component, DestroyRef, type ElementRef, computed, inject, input, model, signal, viewChild } from '@angular/core';

import { ButtonDirective } from '@shared/directives/button.directive';

export interface LineChartPoint {
  label: string;
  value: number;
}

/** Inclusive indexes into the chart's points. */
export interface LineChartRange {
  start: number;
  end: number;
}

interface ChartDrag {
  x: number;
  /** The range being panned, or null when the drag selects a new one. */
  range: LineChartRange | null;
}

interface ChartPoint extends LineChartPoint {
  x: number;
  y: number;
}

interface ChartTick {
  index: number;
  label: string;
  y: number;
}

interface ChartLabel {
  index: number;
  label: string;
  x: number;
}

interface ChartBounds {
  min: number;
  max: number;
}

interface ActiveChartPoint extends ChartPoint {
  formattedValue: string;
  tooltipXPercent: number;
  tooltipYPercent: number;
  tooltipAlign: 'left' | 'center' | 'right';
  tooltipVerticalAlign: 'above' | 'below';
  tooltipTransform: string;
}

const MIN_ZOOM_SPAN = 2;

@Component({
  selector: 'app-line-chart',
  standalone: true,
  imports: [ButtonDirective],
  templateUrl: './line-chart.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LineChartComponent {
  private static nextId = 0;
  private readonly destroyRef = inject(DestroyRef);

  readonly points = input<readonly LineChartPoint[]>([]);
  readonly range = model<LineChartRange | null>(null);
  readonly title = input('');
  readonly description = input('');
  readonly emptyLabel = input('No chart data yet');
  readonly valueFormatter = input<(value: number) => string>((value) => value.toLocaleString());
  readonly showArea = input(true);
  readonly chartHeight = input(280);

  readonly chartSurface = viewChild.required<ElementRef<HTMLElement>>('chartSurface');
  readonly activePointIndex = signal<number | null>(null);
  readonly selection = signal<LineChartRange | null>(null);
  readonly measuredWidth = signal(720);
  private drag: ChartDrag | null = null;

  readonly gradientId = `line-chart-area-gradient-${LineChartComponent.nextId}`;
  readonly glowId = `line-chart-glow-${LineChartComponent.nextId++}`;

  readonly padding = {
    top: 18,
    right: 18,
    bottom: 34,
    left: 58,
  } as const;

  readonly width = computed(() => Math.max(320, this.measuredWidth()));
  readonly height = computed(() => Math.max(160, this.chartHeight()));
  readonly viewBox = computed(() => `0 0 ${this.width()} ${this.height()}`);
  readonly plotWidth = computed(() => this.width() - this.padding.left - this.padding.right);
  readonly plotHeight = computed(() => this.height() - this.padding.top - this.padding.bottom);
  readonly baselineY = computed(() => this.padding.top + this.plotHeight());

  constructor() {
    afterNextRender(() => {
      const element = this.chartSurface().nativeElement;
      const syncWidth = () => {
        const width = Math.round(element.getBoundingClientRect().width);
        if (width > 0) {
          this.measuredWidth.set(width);
        }
      };

      syncWidth();

      const resizeObserver = new ResizeObserver(syncWidth);
      resizeObserver.observe(element);
      this.destroyRef.onDestroy(() => resizeObserver.disconnect());
    });
  }

  readonly sanitizedPoints = computed(() =>
    this.points().filter(point => Number.isFinite(point.value))
  );

  readonly visiblePoints = computed(() => {
    const range = this.range();
    return range ? this.sanitizedPoints().slice(range.start, range.end + 1) : this.sanitizedPoints();
  });

  readonly hasData = computed(() => this.sanitizedPoints().length > 0);

  readonly bounds = computed<ChartBounds>(() => {
    const values = this.visiblePoints().map(point => point.value);

    if (values.length === 0) {
      return { min: 0, max: 1 };
    }

    const rawMin = Math.min(...values);
    const rawMax = Math.max(...values);
    const min = rawMin < rawMax ? rawMin : Math.min(0, rawMin);
    let max = rawMax;

    if (max === min) {
      max = min + 1;
    }

    return { min, max };
  });

  private readonly xStep = computed(() => this.plotWidth() / Math.max(1, this.visiblePoints().length - 1));

  readonly chartPoints = computed<readonly ChartPoint[]>(() => {
    const points = this.visiblePoints();
    const bounds = this.bounds();
    const range = bounds.max - bounds.min;
    const xStep = this.xStep();
    const plotHeight = this.plotHeight();

    return points.map((point, index) => ({
      ...point,
      x: this.padding.left + (points.length > 1 ? index * xStep : this.plotWidth() / 2),
      y: this.padding.top + plotHeight - ((point.value - bounds.min) / range) * plotHeight,
    }));
  });

  readonly linePath = computed(() => {
    const points = this.chartPoints();

    return points
      .map((point, index) => `${index === 0 ? 'M' : 'L'} ${point.x.toFixed(2)} ${point.y.toFixed(2)}`)
      .join(' ');
  });

  readonly areaPath = computed(() => {
    const points = this.chartPoints();

    if (points.length === 0) {
      return '';
    }

    const first = points[0];
    const last = points[points.length - 1];
    const baselineY = this.baselineY();

    return `${this.linePath()} L ${last.x.toFixed(2)} ${baselineY.toFixed(2)} L ${first.x.toFixed(2)} ${baselineY.toFixed(2)} Z`;
  });

  readonly yTicks = computed<readonly ChartTick[]>(() => {
    const bounds = this.bounds();
    const formatter = this.valueFormatter();
    const tickCount = 5;
    const plotHeight = this.plotHeight();

    return Array.from({ length: tickCount }, (_, index) => {
      const ratio = index / (tickCount - 1);
      const value = bounds.max - (bounds.max - bounds.min) * ratio;

      return {
        index,
        label: formatter(value),
        y: this.padding.top + plotHeight * ratio,
      };
    });
  });

  readonly xLabels = computed<readonly ChartLabel[]>(() => {
    const points = this.chartPoints();

    if (points.length <= 3) {
      return points.map((point, index) => ({ index, label: point.label, x: point.x }));
    }

    const middleIndex = Math.floor((points.length - 1) / 2);
    const indexes = [0, middleIndex, points.length - 1];

    return indexes.map(index => ({
      index,
      label: points[index].label,
      x: points[index].x,
    }));
  });

  readonly activePoint = computed<ActiveChartPoint | null>(() => {
    const index = this.activePointIndex();
    const points = this.chartPoints();

    if (index === null || !points[index]) {
      return null;
    }

    const point = points[index];
    const width = this.width();
    const xPercent = (point.x / width) * 100;

    const horizontalTransform = xPercent < 24 ? '0' : xPercent > 76 ? '-100%' : '-50%';
    const verticalAlign = point.y < this.height() / 2 ? 'below' : 'above';
    const verticalTransform = verticalAlign === 'below' ? '0.75rem' : 'calc(-100% - 0.75rem)';

    return {
      ...point,
      formattedValue: this.valueFormatter()(point.value),
      tooltipXPercent: xPercent,
      tooltipYPercent: (point.y / this.height()) * 100,
      tooltipAlign: xPercent < 24 ? 'left' : xPercent > 76 ? 'right' : 'center',
      tooltipVerticalAlign: verticalAlign,
      tooltipTransform: `translate(${horizontalTransform}, ${verticalTransform})`,
    };
  });

  onPointerDown(event: PointerEvent): void {
    if (event.button !== 0 || !event.isPrimary) {
      return;
    }

    (event.currentTarget as SVGSVGElement).setPointerCapture(event.pointerId);
    this.drag = { x: this.toChartX(event), range: this.range() };
  }

  onPointerMove(event: PointerEvent): void {
    const x = this.toChartX(event);
    const index = this.nearestIndex(x);

    if (this.drag?.range) {
      this.pan(this.drag.range, this.drag.x - x);
    } else if (this.drag) {
      const anchor = this.nearestIndex(this.drag.x);
      this.selection.set({ start: Math.min(anchor, index), end: Math.max(anchor, index) });
    }

    this.activePointIndex.set(index);
  }

  onPointerUp(): void {
    const selection = this.selection();

    // A shaky click covers a point or two and shouldn't zoom.
    if (selection && selection.end - selection.start >= MIN_ZOOM_SPAN) {
      this.range.set(selection);
    }

    this.cancelDrag();
  }

  cancelDrag(): void {
    this.drag = null;
    this.selection.set(null);
  }

  onPointerLeave(): void {
    this.activePointIndex.set(null);
  }

  onWheel(event: WheelEvent): void {
    const zoomingOut = event.deltaY > 0;

    // Fully zoomed out, scrolling down is left to the page.
    if (event.deltaY === 0 || (zoomingOut && !this.range())) {
      return;
    }

    event.preventDefault();
    this.cancelDrag();

    const x = this.toChartX(event);
    this.zoom(x, Math.exp(event.deltaY * 0.002));
    this.activePointIndex.set(this.nearestIndex(x));
  }

  private zoom(x: number, factor: number): void {
    const fullSpan = this.sanitizedPoints().length - 1;
    const { start, end } = this.range() ?? { start: 0, end: fullSpan };
    const span = end - start;
    // Rounding away from the current span, so small steps still change it.
    const newSpan = Math.max(MIN_ZOOM_SPAN, factor > 1 ? Math.ceil(span * factor) : Math.floor(span * factor));

    if (newSpan >= fullSpan) {
      this.range.set(null);
      return;
    }

    const cursor = Math.min(1, Math.max(0, (x - this.padding.left) / this.plotWidth()));
    this.showRange(Math.round(start + cursor * (span - newSpan)), newSpan);
  }

  private pan(from: LineChartRange, distance: number): void {
    this.showRange(from.start + Math.round(distance / this.xStep()), from.end - from.start);
  }

  private showRange(start: number, span: number): void {
    const lastStart = this.sanitizedPoints().length - 1 - span;
    const clampedStart = Math.min(lastStart, Math.max(0, start));
    const range = { start: clampedStart, end: clampedStart + span };
    const current = this.range();

    if (range.start !== current?.start || range.end !== current.end) {
      this.range.set(range);
    }
  }

  private toChartX(event: MouseEvent): number {
    const rect = (event.currentTarget as SVGSVGElement).getBoundingClientRect();
    return ((event.clientX - rect.left) / rect.width) * this.width();
  }

  private nearestIndex(x: number): number {
    const index = Math.round((x - this.padding.left) / this.xStep());
    return Math.min(this.visiblePoints().length - 1, Math.max(0, index));
  }
}
