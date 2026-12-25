import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import { PostTagSource } from '@models';
import { IconComponent } from '@shared/components/icon/icon.component';
import { type IconName } from '@shared/components/icon/icons';
import { TooltipDirective } from '@shared/directives/tooltip.directive';

const SOURCES: Record<PostTagSource, { label: string; icon: IconName }> = {
  [PostTagSource.Manual]: { label: 'Manual', icon: 'pencil' },
  [PostTagSource.Folder]: { label: 'Folder', icon: 'folder' },
  [PostTagSource.Ai]: { label: 'AI', icon: 'sparkles' },
  [PostTagSource.Danbooru]: { label: 'Danbooru', icon: 'danbooru' },
  [PostTagSource.Gelbooru]: { label: 'Gelbooru', icon: 'gelbooru' },
  [PostTagSource.Implication]: { label: 'Implied', icon: 'arrow-right' },
};

@Component({
  selector: 'app-post-tag-sources',
  standalone: true,
  imports: [IconComponent, TooltipDirective],
  templateUrl: './post-tag-sources.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PostTagSourcesComponent {
  readonly sources = input<PostTagSource[]>([]);

  /** Sources that keep their place even when missing, so icons line up across the rows of a list. */
  readonly columns = input<PostTagSource[]>([]);

  protected readonly items = computed(() => Array.from(new Set([...this.columns(), ...this.sources()]))
    .sort((a, b) => a - b)
    .map(source => ({ source, present: this.sources().includes(source), ...SOURCES[source] })));
}
