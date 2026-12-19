import { Injectable, signal, computed, inject, type DestroyRef } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { type Observable, of, catchError, tap, switchMap } from 'rxjs';
import { DamebooruService } from '@services/api/damebooru/damebooru.service';
import { ToastService } from '@services/toast.service';
import { type DamebooruPostDto, type UpdatePostMetadata, PostTagSource, type TagCategoryKind, type PostRating } from '@models';
import { areArraysEqual, areSetsEqual } from '@shared/utils/utils';
import { errorMessage } from '@shared/utils/http-error';

export interface PostEditTag {
  tagId?: number;
  name: string;
  sources: PostTagSource[];
  category?: TagCategoryKind;
}

export interface PostEditState {
  sources: string[];
  tags: PostEditTag[];
  rating: PostRating | null;
}

@Injectable()
export class PostEditService {
  private readonly damebooru = inject(DamebooruService);
  private readonly toast = inject(ToastService);

  private originalPost = signal<DamebooruPostDto | null>(null);
  private editState = signal<PostEditState | null>(null);

  isEditing = signal(false);
  isSaving = signal(false);

  currentState = computed(() => this.editState());

  isDirty = computed(() => {
    const original = this.originalPost();
    const current = this.editState();
    if (!original || !current) return false;

    const originalSources = original.sources || [];
    const originalTags = new Set(original.tags.map(t => this.getTagKey({
      tagId: t.id,
      name: t.name,
      sources: t.sources,
    })));
    const currentTags = new Set(current.tags.map(t => this.getTagKey(t)));

    return (
      !areArraysEqual(originalSources, current.sources) ||
      !areSetsEqual(originalTags, currentTags) ||
      (original.rating ?? null) !== current.rating
    );
  });

  startEditing(post: DamebooruPostDto) {
    this.originalPost.set(post);
    this.editState.set({
      sources: post.sources || [],
      tags: post.tags.map(t => ({
        tagId: t.id,
        name: t.name,
        sources: [...t.sources],
        category: t.category,
      })),
      rating: post.rating ?? null,
    });
    this.isEditing.set(true);
  }

  cancelEditing() {
    this.isEditing.set(false);
    this.editState.set(null);
  }

  setSources(sources: string[]) {
    this.editState.update(state => state ? { ...state, sources } : null);
  }

  setRating(rating: PostRating | null) {
    this.editState.update(state => state ? { ...state, rating } : null);
  }

  addTag(tag: string, tagId?: number, category?: TagCategoryKind) {
    const normalized = this.normalizeTagName(tag);
    if (!normalized) return;

    this.editState.update(state => {
      if (!state) return state;

      const manualTagKey = this.getTagKey({
        name: normalized,
        sources: [PostTagSource.Manual],
      });
      const hasManualTag = state.tags.some(t => this.getTagKey(t) === manualTagKey);
      if (hasManualTag) {
        return state;
      }

      return {
        ...state,
        tags: (() => {
          const existingTag = state.tags.find(t => t.name === normalized);
          if (existingTag) {
            return state.tags.map(tag => tag === existingTag
              ? { ...tag, sources: this.normalizeSources([...tag.sources, PostTagSource.Manual]) }
              : tag);
          }

          return [
            ...state.tags,
            {
              tagId,
              name: normalized,
              sources: [PostTagSource.Manual],
              category,
            },
          ];
        })(),
      };
    });
  }

  /** Implied tags follow the tags that imply them, so only the other sources can be removed. */
  canRemoveTag(tag: PostEditTag): boolean {
    return tag.sources.some(source => source !== PostTagSource.Implication);
  }

  removeTag(tag: PostEditTag) {
    const targetKey = this.getTagKey(tag);
    this.editState.update(state => {
      if (!state) return state;
      return {
        ...state,
        tags: state.tags.flatMap(t => {
          if (this.getTagKey(t) !== targetKey) return [t];
          return t.sources.includes(PostTagSource.Implication) ? [{ ...t, sources: [PostTagSource.Implication] }] : [];
        }),
      };
    });
  }

  save(destroyRef: DestroyRef): Observable<DamebooruPostDto | null> {
    const post = this.originalPost();
    const state = this.editState();
    if (!post || !state) return of(null);

    this.isSaving.set(true);

    const payload: UpdatePostMetadata = {};
    const originalSources = post.sources || [];
    if (!areArraysEqual(originalSources, state.sources)) {
      payload.sources = state.sources;
    }

    const originalTags = new Set(post.tags.map(t => this.getTagKey({
      tagId: t.id,
      name: t.name,
      sources: t.sources,
    })));
    const currentTags = new Set(state.tags.map(t => this.getTagKey(t)));
    if (!areSetsEqual(originalTags, currentTags)) {
      payload.tagsWithSources = state.tags
        .flatMap(t => this.normalizeSources(t.sources).map(source => ({
          name: this.normalizeTagName(t.name),
          source,
        })))
        .filter(t => !!t.name);
    }

    const ratingChanged = (post.rating ?? null) !== state.rating;

    return this.damebooru.updatePost(post.id, payload).pipe(
      switchMap(() => ratingChanged ? this.damebooru.setPostRating(post.id, state.rating) : of(undefined)),
      switchMap(() => this.damebooru.getPost(post.id)),
      tap(updatedPost => {
        this.isSaving.set(false);
        this.isEditing.set(false);
        this.originalPost.set(updatedPost);
        this.editState.set(null);
        this.toast.success('Post updated successfully');
      }),
      catchError(err => {
        this.isSaving.set(false);
        this.toast.error(errorMessage('Failed to update post', err));
        return of(null);
      }),
      takeUntilDestroyed(destroyRef),
    );
  }

  private normalizeTagName(tag: string): string {
    return tag.trim().toLowerCase();
  }

  private getTagKey(tag: PostEditTag): string {
    return `${this.normalizeSources(tag.sources).join(',')}|${this.normalizeTagName(tag.name)}`;
  }

  private normalizeSources(sources: PostTagSource[]): PostTagSource[] {
    return Array.from(new Set(sources)).sort((a, b) => a - b);
  }
}
