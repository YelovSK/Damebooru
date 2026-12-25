export interface Icon {
  path: string;
  /** Filled instead of outlined. */
  solid?: boolean;
  viewBox?: string;
  /** In viewBox units, so icons with a smaller viewBox need a thinner stroke to match. */
  strokeWidth?: number;
}

export const ICONS = {
  'arrow-right': { path: 'M4 12h15M13 6l6 6-6 6' },
  book: { path: 'M2 4h6a4 4 0 0 1 4 4v13a3 3 0 0 0-3-3H2ZM22 4h-6a4 4 0 0 0-4 4v13a3 3 0 0 1 3-3h7Z' },
  check: { path: 'm5 12 5 5 9-10' },
  'chevron-down': { path: 'm6 9 6 6 6-6' },
  'chevron-left': { path: 'm15 18-6-6 6-6' },
  'chevron-right': { path: 'm9 18 6-6-6-6' },
  'chevron-up': { path: 'm6 15 6-6 6 6' },
  'external-link': { path: 'M14 4h6v6M20 4 10 14M18 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h5' },
  filter: { path: 'M4 6h16M7 12h10M10 18h4' },
  folder: { path: 'M3 6a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2Z' },
  grid: { path: 'M4 3h5a1 1 0 0 1 1 1v5a1 1 0 0 1-1 1h-5a1 1 0 0 1-1-1v-5a1 1 0 0 1 1-1ZM15 3h5a1 1 0 0 1 1 1v5a1 1 0 0 1-1 1h-5a1 1 0 0 1-1-1v-5a1 1 0 0 1 1-1ZM4 14h5a1 1 0 0 1 1 1v5a1 1 0 0 1-1 1h-5a1 1 0 0 1-1-1v-5a1 1 0 0 1 1-1ZM15 14h5a1 1 0 0 1 1 1v5a1 1 0 0 1-1 1h-5a1 1 0 0 1-1-1v-5a1 1 0 0 1 1-1Z' },
  heart: { path: 'M12 20.5s-7.5-4.4-9.3-9.2C1.4 7.9 3.7 4.5 7.2 4.5c2 0 3.5 1.1 4.8 2.8 1.3-1.7 2.8-2.8 4.8-2.8 3.5 0 5.8 3.4 4.5 6.8-1.8 4.8-9.3 9.2-9.3 9.2Z' },
  help: { path: 'M3 12a9 9 0 1 0 18 0a9 9 0 1 0-18 0M9.5 9a2.5 2.5 0 1 1 3.5 2.3c-.6.3-1 .8-1 1.5V14M12 17h.01' },
  image: { path: 'M5 3h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2h-14a2 2 0 0 1-2-2v-14a2 2 0 0 1 2-2ZM7 9a2 2 0 1 0 4 0a2 2 0 1 0-4 0M21 15l-5-5L5 21' },
  'image-search': { path: 'M21 11V5a2 2 0 0 0-2-2H5a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h6M3 16l5-5 4 4M13.5 8a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0M14 17a3 3 0 1 0 6 0a3 3 0 1 0-6 0M22 22l-2.8-2.8' },
  maximize: { path: 'M8 3H5a2 2 0 0 0-2 2v3M21 8V5a2 2 0 0 0-2-2h-3M3 16v3a2 2 0 0 0 2 2h3M16 21h3a2 2 0 0 0 2-2v-3' },
  menu: { path: 'M4 7h16M4 12h16M4 17h16' },
  minimize: { path: 'M8 3v3a2 2 0 0 1-2 2H3M21 8h-3a2 2 0 0 1-2-2V3M3 16h3a2 2 0 0 1 2 2v3M16 21v-3a2 2 0 0 1 2-2h3' },
  more: { path: 'M3 12a2 2 0 1 0 4 0a2 2 0 1 0-4 0M10 12a2 2 0 1 0 4 0a2 2 0 1 0-4 0M17 12a2 2 0 1 0 4 0a2 2 0 1 0-4 0', solid: true },
  'panel-left': { path: 'M5 4h14a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-14a2 2 0 0 1-2-2v-12a2 2 0 0 1 2-2ZM9 4v16' },
  'panel-right': { path: 'M5 4h14a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-14a2 2 0 0 1-2-2v-12a2 2 0 0 1 2-2ZM15 4v16' },
  pencil: { path: 'M12 20h9M16.5 3.5a2.1 2.1 0 0 1 3 3L7 19l-4 1 1-4Z' },
  play: { path: 'M12 2C6.48 2 2 6.48 2 12s4.48 10 10 10 10-4.48 10-10S17.52 2 12 2zm-2 14.5v-9l6 4.5-6 4.5z', solid: true },
  search: { path: 'M4 11a7 7 0 1 0 14 0a7 7 0 1 0-14 0M16.5 16.5 21 21' },
  settings: { path: 'M9 12a3 3 0 1 0 6 0a3 3 0 1 0-6 0M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 1 1-4 0v-.09A1.65 1.65 0 0 0 9 19.4a1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06A1.65 1.65 0 0 0 4.68 15a1.65 1.65 0 0 0-1.51-1H3a2 2 0 1 1 0-4h.09A1.65 1.65 0 0 0 4.6 9a1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06A1.65 1.65 0 0 0 9 4.68a1.65 1.65 0 0 0 1-1.51V3a2 2 0 1 1 4 0v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06A1.65 1.65 0 0 0 19.4 9a1.65 1.65 0 0 0 1.51 1H21a2 2 0 1 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1Z' },
  sparkles: { path: 'M12 3l1.9 5.1L19 10l-5.1 1.9L12 17l-1.9-5.1L5 10l5.1-1.9ZM19 15v4M17 17h4' },
  undo: { path: 'M9 14 4 9l5-5M4 9h10.5a5.5 5.5 0 0 1 0 11H11' },
  video: { path: 'M17 10.5V7c0-.55-.45-1-1-1H4c-.55 0-1 .45-1 1v10c0 .55.45 1 1 1h12c.55 0 1-.45 1-1v-3.5l4 4v-11l-4 4z', solid: true },
  x: { path: 'M18 6 6 18M6 6l12 12' },

  // Danbooru's icon is its favicon's outline; Gelbooru's is a plain G, since its logo doesn't work as an outline.
  danbooru: { path: 'M1.5 14.5V4.25L4.25 1.5H14.5v10.25l-2.75 2.75ZM1.5 4.5h10v10M14.5 1.5l-3 3', viewBox: '0 0 16 16', strokeWidth: 1.4 },
  gelbooru: { path: 'M19.37 6.84A9 9 0 1 0 21 12h-8', strokeWidth: 2.4 },
} satisfies Record<string, Icon>;

export type IconName = keyof typeof ICONS;
