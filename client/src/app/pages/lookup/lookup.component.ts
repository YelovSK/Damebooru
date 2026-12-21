import { ChangeDetectionStrategy, Component, HostListener, viewChild } from '@angular/core';
import { ImageLookupComponent } from '@shared/components/image-lookup/image-lookup.component';
import { PageComponent } from '@shared/components/page/page.component';

/** The lookup as a page of its own, which the browser extension (chrome-extension/) opens to hand over an image. */
@Component({
  selector: 'app-lookup-page',
  standalone: true,
  imports: [PageComponent, ImageLookupComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './lookup.component.html',
})
export class LookupPageComponent {
  private readonly lookup = viewChild.required(ImageLookupComponent);
  private lastExternalLookupId: string | null = null;

  // The extension retries until it gets the acknowledgement, so the same request id can arrive more than once.
  @HostListener('window:message', ['$event'])
  onWindowMessage(event: MessageEvent) {
    const data: unknown = event.data;
    if (event.source !== window || !isExternalLookupMessage(data)) {
      return;
    }

    window.postMessage({ type: 'damebooru:lookup-file-received', id: data.id }, window.location.origin);
    if (this.lastExternalLookupId === data.id) {
      return;
    }

    this.lastExternalLookupId = data.id;
    this.lookup().setFile(data.file);
  }
}

function isExternalLookupMessage(data: unknown): data is { id: string; file: File } {
  if (typeof data !== 'object' || data === null) {
    return false;
  }

  const message = data as Record<string, unknown>;
  return message['type'] === 'damebooru:lookup-file'
    && typeof message['id'] === 'string'
    && message['file'] instanceof File;
}
