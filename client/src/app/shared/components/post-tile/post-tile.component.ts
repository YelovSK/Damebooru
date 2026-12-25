import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  linkedSignal,
} from "@angular/core";
import { RouterLink, type Params } from "@angular/router";

import { AppPaths } from "@app/app.paths";
import { type DamebooruPostDto } from "@models";
import { DamebooruService } from "@services/api/damebooru/damebooru.service";
import { getMediaType } from "@shared/utils/utils";
import { IconComponent } from "@shared/components/icon/icon.component";
import { ScheduledSrcDirective } from "@shared/directives/scheduled-src.directive";

@Component({
  selector: "app-post-tile",
  standalone: true,
  imports: [IconComponent, RouterLink, ScheduledSrcDirective],
  templateUrl: "./post-tile.component.html",
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PostTileComponent {
  private readonly damebooru = inject(DamebooruService);

  readonly appPaths = AppPaths;

  post = input.required<DamebooruPostDto>();
  queryParams = input<Params | null>(null);

  readonly postId = computed(() => this.post().id);
  readonly isFavorite = computed(() => this.post().isFavorite);
  readonly thumbnailUrl = computed(() => {
    const post = this.post();
    return this.damebooru.getThumbnailUrl(post.contentHash);
  });
  readonly mediaType = computed(() => getMediaType(this.post().contentType));
  /** Resets whenever the tile is reused for another post. */
  readonly thumbnailFailed = linkedSignal({ source: this.thumbnailUrl, computation: () => false });
}
