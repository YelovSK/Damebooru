export interface Point2d {
  x: number;
  y: number;
}

// Pointers send no events while held still, so a longer gap means the movement stopped.
const MAX_SAMPLE_GAP_MS = 80;

/** Smoothed pointer velocity in pixels per second. */
export class VelocityTracker {
  private lastPoint: Point2d = { x: 0, y: 0 };
  private lastTime = 0;
  private currentVelocity: Point2d = { x: 0, y: 0 };

  /** @param response How quickly the velocity follows the pointer. Higher is quicker. */
  constructor(private readonly response = 25) {}

  velocityAt(time = performance.now()): Point2d {
    return time - this.lastTime > MAX_SAMPLE_GAP_MS ? { x: 0, y: 0 } : this.currentVelocity;
  }

  reset(point: Point2d, time = performance.now()): void {
    this.currentVelocity = { x: 0, y: 0 };
    this.lastPoint = point;
    this.lastTime = time;
  }

  sample(point: Point2d, time = performance.now()): void {
    const elapsedMs = time - this.lastTime;
    if (elapsedMs <= 0) {
      return;
    }
    if (elapsedMs > MAX_SAMPLE_GAP_MS) {
      this.reset(point, time);
      return;
    }

    const elapsed = elapsedMs / 1000;
    // Weighted by time, so the smoothing doesn't depend on how often the pointer reports.
    const weight = 1 - Math.exp(-this.response * elapsed);
    const { x, y } = this.currentVelocity;
    this.currentVelocity = {
      x: x + ((point.x - this.lastPoint.x) / elapsed - x) * weight,
      y: y + ((point.y - this.lastPoint.y) / elapsed - y) * weight,
    };
    this.lastPoint = point;
    this.lastTime = time;
  }
}
