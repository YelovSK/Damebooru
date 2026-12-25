import { booleanAttribute, ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import { type Icon, type IconName, ICONS } from './icons';

/** Decorative icon in the text color. Set the size with classes. */
@Component({
  selector: 'app-icon',
  templateUrl: './icon.component.html',
  host: {
    class: 'block shrink-0',
    'aria-hidden': 'true',
    '[class.-translate-y-px]': 'inline()',
  },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class IconComponent {
  readonly name = input.required<IconName>();
  /** Fills an outlined icon, e.g. for an active state. */
  readonly filled = input(false, { transform: booleanAttribute });
  readonly strokeWidth = input<number>();
  /** For icons beside text. Letters sit above the middle of their line, so a centered icon looks too low. */
  readonly inline = input(false, { transform: booleanAttribute });

  protected readonly icon = computed<Icon>(() => ICONS[this.name()]);
}
