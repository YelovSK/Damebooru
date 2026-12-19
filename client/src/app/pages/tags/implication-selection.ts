import { type Signal, computed, signal } from '@angular/core';
import { type TagImplication, type TagImplicationPair } from '@services/api/damebooru/models';

export function implicationKey(implication: TagImplication): string {
  return `${implication.tag.id}>${implication.impliedTag.id}`;
}

export function toImplicationPair(implication: TagImplication): TagImplicationPair {
  return { tagId: implication.tag.id, impliedTagId: implication.impliedTag.id };
}

/** Selection over the shown rows, kept by key so it survives the rows being replaced by equal ones. */
export class ImplicationSelection<T extends TagImplication> {
  private readonly keys = signal<ReadonlySet<string>>(new Set());

  readonly selected = computed(() => this.rows().filter(row => this.keys().has(implicationKey(row))));
  readonly allSelected = computed(() => this.rows().length > 0 && this.selected().length === this.rows().length);

  constructor(private readonly rows: Signal<T[]>) {}

  isSelected(row: T): boolean {
    return this.keys().has(implicationKey(row));
  }

  toggle(row: T): void {
    const key = implicationKey(row);
    this.keys.update(current => {
      const next = new Set(current);
      if (!next.delete(key)) next.add(key);
      return next;
    });
  }

  toggleAll(): void {
    this.keys.set(this.allSelected() ? new Set() : new Set(this.rows().map(implicationKey)));
  }

  clear(): void {
    this.keys.set(new Set());
  }

  forget(rows: readonly T[]): void {
    const removed = new Set(rows.map(implicationKey));
    this.keys.update(current => new Set([...current].filter(key => !removed.has(key))));
  }
}
