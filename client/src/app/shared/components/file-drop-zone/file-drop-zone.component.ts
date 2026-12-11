import { ChangeDetectionStrategy, Component, HostListener, input, output, signal } from '@angular/core';

@Component({
  selector: 'app-file-drop-zone',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './file-drop-zone.component.html',
})
export class FileDropZoneComponent {
  readonly accept = input<string | null>(null);
  readonly pasteEnabled = input(true);
  readonly fileSelected = output<File>();

  readonly dropActive = signal(false);

  onFileInputChange(event: Event): void {
    const inputEl = event.target as HTMLInputElement;
    const file = inputEl.files?.[0] ?? null;
    if (file) {
      this.fileSelected.emit(file);
    }
    inputEl.value = '';
  }

  onDragOver(event: DragEvent): void {
    event.preventDefault();
    this.dropActive.set(true);
  }

  onDragLeave(event: DragEvent): void {
    event.preventDefault();
    this.dropActive.set(false);
  }

  onDrop(event: DragEvent): void {
    event.preventDefault();
    this.dropActive.set(false);
    const file = event.dataTransfer?.files?.[0] ?? null;
    if (file) {
      this.fileSelected.emit(file);
    }
  }

  @HostListener('document:paste', ['$event'])
  onPaste(event: ClipboardEvent): void {
    if (!this.pasteEnabled()) {
      return;
    }

    const items = event.clipboardData?.items;
    if (!items || items.length === 0) {
      return;
    }

    for (const item of Array.from(items)) {
      if (!item.type.startsWith('image/')) {
        continue;
      }

      const blob = item.getAsFile();
      if (!blob) {
        continue;
      }

      event.preventDefault();
      const extension = this.getImageExtension(blob.type);
      this.fileSelected.emit(new File([blob], `clipboard-image${extension}`, { type: blob.type }));
      return;
    }
  }

  private getImageExtension(contentType: string): string {
    switch (contentType.toLowerCase()) {
      case 'image/jpeg':
        return '.jpg';
      case 'image/png':
        return '.png';
      case 'image/gif':
        return '.gif';
      case 'image/webp':
        return '.webp';
      case 'image/bmp':
        return '.bmp';
      case 'image/tga':
        return '.tga';
      case 'image/jxl':
        return '.jxl';
      default:
        return '';
    }
  }
}
