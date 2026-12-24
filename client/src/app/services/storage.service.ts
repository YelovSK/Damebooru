import { Injectable } from '@angular/core';

export const STORAGE_KEYS = {
    POSTS_GRID_DENSITY: 'posts_gridDensity',
    POST_SETTINGS: 'damebooru_post_settings',
    PERFORMANCE_SETTINGS: 'damebooru_performance_settings',
    THEME_SETTINGS: 'damebooru_theme_settings',
    POST_DETAILS_COLLAPSED: 'damebooru_post_details_collapsed',
    INBOX_RECENT_DESTINATIONS: 'damebooru_inbox_recent_destinations',
} as const;

@Injectable({
    providedIn: 'root'
})
export class StorageService {

    getItem(key: string): string | null {
        return localStorage.getItem(key);
    }

    setItem(key: string, value: string): void {
        localStorage.setItem(key, value);
    }

    removeItem(key: string): void {
        localStorage.removeItem(key);
    }

    getJson<T>(key: string): T | null {
        const val = this.getItem(key);
        if (!val) return null;
        try {
            return JSON.parse(val) as T;
        } catch {
            console.warn(`StorageService: Removing corrupted data for key ${key}`);
            this.removeItem(key);
            return null;
        }
    }

    setJson<T>(key: string, value: T): void {
        try {
            this.setItem(key, JSON.stringify(value));
        } catch (e) {
            console.error(`StorageService: Failed to stringify JSON for key ${key}`, e);
        }
    }
}
