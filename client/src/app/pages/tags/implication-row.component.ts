import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { type TagCategoryKind, type TagImplication } from '@services/api/damebooru/models';
import { CATEGORY_TEXT_CLASSES } from './tag-categories';

@Component({
  selector: 'app-implication-row',
  standalone: true,
  templateUrl: './implication-row.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block' },
})
export class ImplicationRowComponent {
  readonly implication = input.required<TagImplication>();
  readonly selected = input(false);

  readonly toggled = output<void>();

  categoryClass(category: TagCategoryKind): string {
    return CATEGORY_TEXT_CLASSES[category];
  }
}
