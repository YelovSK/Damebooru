import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

/** A bar along the bottom of the nearest positioned parent that shrinks until `endsAt`. */
@Component({
  selector: 'app-countdown-bar',
  standalone: true,
  templateUrl: './countdown-bar.component.html',
  styleUrl: './countdown-bar.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CountdownBarComponent {
  /** Epoch milliseconds. */
  readonly endsAt = input.required<number>();
  protected readonly remainingMs = computed(() => Math.max(0, this.endsAt() - Date.now()));
}
