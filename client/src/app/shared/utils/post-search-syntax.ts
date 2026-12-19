// Mirrors the directives parsed by server/Damebooru.Processing/Services/Posts/QueryParser.cs; keep both in sync.

export interface SearchValueOption {
  value: string;
  label: string;
  aliases?: readonly string[];
}

export type SearchDirectiveValue =
  | { kind: 'options'; options: readonly SearchValueOption[]; multiple: boolean }
  /** A yes/no filter; `key:false` and `-key:true` both mean excluded. `label` names the included state. */
  | { kind: 'flag'; label: string }
  /** One comparison (`>=5`) or range (`2..10`) of the unit's values. */
  | { kind: 'range'; unit: SearchRangeUnit; placeholder: string }
  | { kind: 'text'; placeholder: string }
  | {
    kind: 'sort';
    fields: readonly SearchValueOption[];
    /** Shorthands for a `field:direction` pair. */
    presets: readonly SortPreset[];
    /** The server's order when the query has no sort, as `field:direction`. */
    defaultSort: string;
  };

export interface SortPreset extends SearchValueOption {
  sort: string;
}

export interface SearchDirective {
  key: string;
  aliases: readonly string[];
  label: string;
  description: string;
  negatable: boolean;
  value: SearchDirectiveValue;
  examples: readonly string[];
}

export interface SearchSyntaxSuggestion {
  text: string;
  label: string;
  /** Complete tokens end the word; incomplete ones expect more input, e.g. a value after `key:`. */
  complete: boolean;
}

export interface ActiveSearchValue {
  directive: SearchDirective;
  value: string;
  negated: boolean;
}

export type SearchRangeUnit = 'count' | 'size' | 'ratio' | 'date';

const RANGE_VALUE_PATTERNS: Record<SearchRangeUnit, RegExp> = {
  count: /^\d+$/,
  size: /^\d+(\.\d+)?(b|kb|mb|gb)?$/,
  ratio: /^\d+(\.\d+)?([:/]\d+(\.\d+)?)?$/,
  date: /^(\d{4}(-\d{1,2}(-\d{1,2})?)?|\d{1,5}(d|w|mo|y))$/,
};

export const RANDOM_SORT_FIELD = 'random';

const BOOLEAN_OPTIONS: readonly SearchValueOption[] = [
  { value: 'true', label: 'Yes', aliases: ['yes', 'on', '1'] },
  { value: 'false', label: 'No', aliases: ['no', 'off', '0'] },
];

export const SORT_DIRECTIONS: readonly SearchValueOption[] = [
  { value: 'desc', label: 'Descending' },
  { value: 'asc', label: 'Ascending' },
];

export const SORT_DIRECTIVE = {
  key: 'sort',
  aliases: ['order'],
  label: 'Sort',
  description: 'Sort results. Fields sort ascending unless a direction is given; new and old sort by file date, newest or oldest first. Without a sort, newest files come first. random shuffles; the number after it picks the shuffle and is added when you search.',
  negatable: false,
  value: {
    kind: 'sort',
    fields: [
      { value: 'modified-date', label: 'File date', aliases: ['date', 'file-date', 'file-modified-date'] },
      { value: 'import-date', label: 'Import date', aliases: ['imported-date'] },
      { value: 'tag-count', label: 'Tag count', aliases: ['tagcount', 'tags'] },
      { value: 'size', label: 'File size', aliases: ['size-bytes', 'filesize'] },
      { value: 'width', label: 'Width' },
      { value: 'height', label: 'Height' },
      { value: 'id', label: 'ID' },
      { value: RANDOM_SORT_FIELD, label: 'Random' },
    ],
    presets: [
      { value: 'new', label: 'File date, newest first', aliases: ['newest'], sort: 'modified-date:desc' },
      { value: 'old', label: 'File date, oldest first', aliases: ['oldest'], sort: 'modified-date:asc' },
    ],
    defaultSort: 'modified-date:desc',
  },
  examples: ['sort:new', 'sort:tag-count:desc', 'sort:random'],
} satisfies SearchDirective;

export const SEARCH_DIRECTIVES: readonly SearchDirective[] = [
  {
    key: 'type',
    aliases: [],
    label: 'Media type',
    description: 'Filter by media type. Combine several with commas.',
    negatable: true,
    value: {
      kind: 'options',
      multiple: true,
      options: [
        { value: 'image', label: 'Image', aliases: ['img'] },
        { value: 'gif', label: 'Animated', aliases: ['animation', 'animated'] },
        { value: 'video', label: 'Video', aliases: ['mp4', 'webm'] },
      ],
    },
    examples: ['type:video', '-type:image,gif'],
  },
  {
    key: 'rating',
    aliases: [],
    label: 'Rating',
    description: 'Filter by content rating. Combine several with commas; none matches unrated posts.',
    negatable: true,
    value: {
      kind: 'options',
      multiple: true,
      options: [
        { value: 'general', label: 'General', aliases: ['g', 'safe'] },
        { value: 'sensitive', label: 'Sensitive', aliases: ['s'] },
        { value: 'questionable', label: 'Questionable', aliases: ['q'] },
        { value: 'explicit', label: 'Explicit', aliases: ['e'] },
        { value: 'none', label: 'Unrated', aliases: ['unrated'] },
      ],
    },
    examples: ['rating:general', '-rating:questionable,explicit'],
  },
  {
    key: 'favorite',
    aliases: ['fav'],
    label: 'Favorite',
    description: 'Show only favorites, or only non-favorites.',
    negatable: true,
    value: { kind: 'flag', label: 'Favorites' },
    examples: ['favorite:true', 'fav:false'],
  },
  {
    key: 'better-copy',
    aliases: ['bettercopy'],
    label: 'Better copy',
    description: 'Show posts where Danbooru or Gelbooru has the same picture at a higher resolution, found by auto-tagging.',
    negatable: true,
    value: { kind: 'flag', label: 'Better copy' },
    examples: ['better-copy:true'],
  },
  {
    key: 'inbox',
    aliases: [],
    label: 'Inbox',
    description: 'Show posts with a file waiting in an inbox library. Posts only in inboxes are hidden otherwise.',
    negatable: true,
    value: { kind: 'flag', label: 'Inbox' },
    examples: ['inbox:true'],
  },
  {
    key: 'tag-count',
    aliases: ['tagcount'],
    label: 'Tag count',
    description: 'Filter by number of tags.',
    negatable: false,
    value: { kind: 'range', unit: 'count', placeholder: '0, >=5, 2..10' },
    examples: ['tag-count:0', 'tag-count:>=5'],
  },
  {
    key: 'width',
    aliases: [],
    label: 'Width',
    description: 'Filter by width in pixels.',
    negatable: false,
    value: { kind: 'range', unit: 'count', placeholder: '>=1920' },
    examples: ['width:>=1920'],
  },
  {
    key: 'height',
    aliases: [],
    label: 'Height',
    description: 'Filter by height in pixels.',
    negatable: false,
    value: { kind: 'range', unit: 'count', placeholder: '<1000' },
    examples: ['height:1080', 'height:<1000'],
  },
  {
    key: 'ratio',
    aliases: ['aspect'],
    label: 'Aspect ratio',
    description: 'Filter by width divided by height, as a decimal or W:H. Exact values allow a small tolerance; >1 is landscape, <1 portrait.',
    negatable: false,
    value: { kind: 'range', unit: 'ratio', placeholder: '16:9, >1' },
    examples: ['ratio:16:9', 'ratio:>1'],
  },
  {
    key: 'size',
    aliases: ['filesize'],
    label: 'File size',
    description: 'Filter by file size in b, kb, mb or gb. The precision typed sets how close a match must be: 1.5mb covers up to 1.6mb.',
    negatable: false,
    value: { kind: 'range', unit: 'size', placeholder: '>5mb, 100kb..2mb' },
    examples: ['size:>5mb', 'size:100kb..2mb'],
  },
  {
    key: 'date',
    aliases: [],
    label: 'File date',
    description: 'Filter by file date. A year, month or day covers the whole period. Ages like 7d, 2w, 3mo or 1y count back from now, so <30d is the last 30 days.',
    negatable: false,
    value: { kind: 'range', unit: 'date', placeholder: '2024, >=2024-05, <30d' },
    examples: ['date:2024', 'date:2023..2024-06', 'date:<30d'],
  },
  {
    key: 'imported',
    aliases: ['import-date'],
    label: 'Import date',
    description: 'Filter by when the file was imported, with the same values as the file date.',
    negatable: false,
    value: { kind: 'range', unit: 'date', placeholder: '<7d, 2025-01' },
    examples: ['imported:<7d', 'imported:2025-01'],
  },
  {
    key: 'filename',
    aliases: ['file'],
    label: 'Filename',
    description: 'Match text in the relative file path, folders included. Supports * and ? wildcards.',
    negatable: true,
    value: { kind: 'text', placeholder: 'Path contains… (* and ? wildcards)' },
    examples: ['filename:abc.jpg', 'filename:*wallpaper*', 'file:rezero/emilia/*', '-filename:tmp'],
  },
  {
    key: 'source',
    aliases: [],
    label: 'Source',
    description: 'Match text in source URLs; * matches anything. none matches posts without sources.',
    negatable: true,
    value: { kind: 'text', placeholder: 'URL contains… (none for no sources)' },
    examples: ['source:none', 'source:pixiv', '-source:twitter'],
  },
  SORT_DIRECTIVE,
];

export function formatSearchDirectiveSyntax(directive: SearchDirective): string {
  const value = directive.value;
  switch (value.kind) {
    case 'options':
      return `${directive.key}:${value.options.map(o => o.value).join(value.multiple ? ',' : '|')}`;
    case 'flag':
      return `${directive.key}:true|false`;
    case 'range':
      return `${directive.key}:[=|>|>=|<|<=]VALUE or ${directive.key}:FROM..TO`;
    case 'text':
      return `${directive.key}:TEXT`;
    case 'sort':
      return `${directive.key}:FIELD[:${SORT_DIRECTIONS.map(d => d.value).join('|')}]`;
  }
}

/**
 * Returns the query with the directive token added. Single-value directives replace any existing token,
 * multi-option directives merge into an existing token with the same polarity.
 */
export function applySearchDirective(query: string, directive: SearchDirective, value: string, negated = false): string {
  const prefix = negated ? '-' : '';
  const tokens = query.split(/\s+/).filter(Boolean);
  const parsed = tokens.map(parseDirectiveToken);

  if (isMultiOption(directive)) {
    const index = parsed.findIndex(p => p?.directive === directive && p.negated === negated);
    if (index >= 0) {
      const values = parsed[index]!.value.split(',').filter(Boolean);
      if (!values.some(v => canonicalValue(directive, v) === value)) {
        values.push(value);
      }
      tokens[index] = `${prefix}${directive.key}:${values.join(',')}`;
      return joinTokens(tokens);
    }
  }

  const token = directive.value.kind === 'flag'
    ? `${directive.key}:${!negated}`
    : `${prefix}${directive.key}:${value}`;

  if (directive.value.kind === 'text' || isMultiOption(directive)) {
    return joinTokens(tokens.includes(token) ? tokens : [...tokens, token]);
  }

  // Single-value directives replace their existing token where it stands, so the query doesn't reorder.
  const existing = parsed.findIndex(p => p?.directive === directive);
  if (existing < 0) {
    return joinTokens([...tokens, token]);
  }
  return joinTokens(tokens.flatMap((t, i) => i === existing ? [token] : parsed[i]?.directive === directive ? [] : [t]));
}

/** Switches a value between included and excluded, keeping its position where the syntax allows. */
export function flipSearchDirective(query: string, directive: SearchDirective, value: string, negated: boolean): string {
  if (isMultiOption(directive)) {
    return applySearchDirective(removeSearchDirective(query, directive, value, negated), directive, value, !negated);
  }
  if (directive.value.kind === 'flag') {
    return applySearchDirective(query, directive, value, !negated);
  }

  return joinTokens(query.split(/\s+/).filter(Boolean).map(token => {
    const parsed = parseDirectiveToken(token);
    const matches = parsed?.directive === directive && parsed.negated === negated
      && canonicalValue(directive, parsed.value) === value;
    return !matches ? token : negated ? token.slice(1) : `-${token}`;
  }));
}

/** Returns the query without the given canonical value; multi-option tokens keep their other values. */
export function removeSearchDirective(query: string, directive: SearchDirective, value: string, negated: boolean): string {
  const tokens = query.split(/\s+/).filter(Boolean).flatMap(token => {
    const parsed = parseDirectiveToken(token);
    if (parsed?.directive === directive && directive.value.kind === 'flag') {
      return [];
    }
    if (parsed?.directive !== directive || parsed.negated !== negated) {
      return [token];
    }

    if (!isMultiOption(directive)) {
      return canonicalValue(directive, parsed.value) === value ? [] : [token];
    }

    const remaining = parsed.value.split(',').filter(v => v && canonicalValue(directive, v) !== value);
    return remaining.length > 0 ? [`${negated ? '-' : ''}${directive.key}:${remaining.join(',')}`] : [];
  });

  return joinTokens(tokens);
}

/** Returns the query without any token of the directive, including ones the panel can't parse. */
export function clearSearchDirective(query: string, directive: SearchDirective): string {
  return joinTokens(query.split(/\s+/).filter(token => token && parseDirectiveToken(token)?.directive !== directive));
}

/**
 * Directive values present in the query, canonicalized so aliases match the definitions
 * (`fav:yes` → favorite `true`, `sort:tags` → sort `tag-count:asc`). Unparseable values are skipped.
 */
export function getActiveSearchValues(query: string): ActiveSearchValue[] {
  return query.split(/\s+/).flatMap(token => {
    const parsed = parseDirectiveToken(token);
    if (!parsed) {
      return [];
    }

    const { directive, negated } = parsed;
    if (directive.value.kind === 'flag') {
      const flag = parseBoolean(parsed.value);
      return flag === null ? [] : [{ directive, value: 'true', negated: flag === negated }];
    }

    const rawValues = isMultiOption(directive) ? parsed.value.split(',') : [parsed.value];
    return rawValues.flatMap(raw => {
      const value = canonicalValue(directive, raw);
      return value === null ? [] : [{ directive, value, negated }];
    });
  });
}

/** Suggestions for a partially typed word: directive keys, or values once the key is complete. */
export function getSearchSyntaxSuggestions(word: string): SearchSyntaxSuggestion[] {
  const negated = word.startsWith('-');
  const body = negated ? word.slice(1) : word;
  const prefix = negated ? '-' : '';
  const separatorIndex = indexOfUnescapedColon(body);

  if (separatorIndex < 0) {
    const typed = body.toLowerCase();
    if (typed.length === 0) {
      return [];
    }

    return SEARCH_DIRECTIVES
      .filter(d => (!negated || d.negatable) && [d.key, ...d.aliases].some(k => k.startsWith(typed)))
      .map(d => ({ text: `${prefix}${d.key}:`, label: d.label, complete: false }));
  }

  const directive = findSearchDirective(body.slice(0, separatorIndex));
  if (!directive || (negated && !directive.negatable)) {
    return [];
  }

  const head = `${prefix}${body.slice(0, separatorIndex + 1)}`;
  const typedValue = body.slice(separatorIndex + 1).toLowerCase();
  const value = directive.value;

  switch (value.kind) {
    case 'options': {
      if (!value.multiple) {
        return matchOptions(value.options, typedValue)
          .map(o => ({ text: head + o.value, label: o.label, complete: true }));
      }

      const chosen = typedValue.split(',');
      const last = chosen.pop() ?? '';
      return matchOptions(value.options, last)
        .filter(o => !chosen.includes(o.value))
        .map(o => ({ text: head + [...chosen, o.value].join(','), label: o.label, complete: true }));
    }
    case 'sort': {
      const directionIndex = typedValue.indexOf(':');
      if (directionIndex >= 0) {
        const field = typedValue.slice(0, directionIndex);
        if (field === RANDOM_SORT_FIELD) {
          return [];
        }
        return matchOptions(SORT_DIRECTIONS, typedValue.slice(directionIndex + 1))
          .map(d => ({ text: `${head}${field}:${d.value}`, label: d.label, complete: true }));
      }

      return [
        ...matchOptions(value.presets, typedValue).map(p => ({ text: head + p.value, label: p.label, complete: true })),
        ...matchOptions(value.fields, typedValue).map(f => f.value === RANDOM_SORT_FIELD
          ? { text: head + f.value, label: f.label, complete: true }
          : { text: `${head}${f.value}:`, label: f.label, complete: false }),
      ];
    }
    case 'flag':
      return matchOptions(BOOLEAN_OPTIONS, typedValue)
        .map(o => ({ text: head + o.value, label: o.label, complete: true }));
    case 'range':
    case 'text':
      return [];
  }
}

/** True when the word is a directive being typed, so tag lookups are pointless. */
export function isSearchDirectiveWord(word: string): boolean {
  const body = word.startsWith('-') ? word.slice(1) : word;
  const separatorIndex = indexOfUnescapedColon(body);
  return separatorIndex > 0 && findSearchDirective(body.slice(0, separatorIndex)) !== undefined;
}

function findSearchDirective(key: string): SearchDirective | undefined {
  const normalized = key.toLowerCase();
  return SEARCH_DIRECTIVES.find(d => d.key === normalized || d.aliases.includes(normalized));
}

function parseDirectiveToken(token: string): { directive: SearchDirective; negated: boolean; value: string } | null {
  const negated = token.startsWith('-');
  const body = negated ? token.slice(1) : token;
  const separatorIndex = indexOfUnescapedColon(body);
  if (separatorIndex <= 0) {
    return null;
  }

  const directive = findSearchDirective(body.slice(0, separatorIndex));
  return directive ? { directive, negated, value: body.slice(separatorIndex + 1) } : null;
}

function isMultiOption(directive: SearchDirective): boolean {
  return directive.value.kind === 'options' && directive.value.multiple;
}

/** Maps a raw token value to the value the definitions use; null when the server would not parse it. */
function canonicalValue(directive: SearchDirective, raw: string): string | null {
  const typed = raw.trim().toLowerCase();
  const value = directive.value;
  switch (value.kind) {
    case 'options':
      return findOption(value.options, typed)?.value ?? null;
    case 'sort': {
      const preset = value.presets.find(p => p.value === typed || p.aliases?.includes(typed));
      if (preset) {
        return preset.sort;
      }

      const random = /^random(?::(\d+))?$/.exec(typed);
      if (random) {
        return random[1] === undefined ? RANDOM_SORT_FIELD : `${RANDOM_SORT_FIELD}:${random[1]}`;
      }

      const [fieldPart, directionPart, ...rest] = typed.split(':');
      const field = findOption(value.fields, fieldPart);
      const direction = directionPart === undefined ? 'asc' : findOption(SORT_DIRECTIONS, directionPart)?.value;
      return field && direction && rest.length === 0 ? `${field.value}:${direction}` : null;
    }
    case 'flag': {
      const flag = parseBoolean(raw);
      return flag === null ? null : String(flag);
    }
    case 'range':
      return isValidRangeValue(value.unit, typed) ? typed : null;
    case 'text':
      return raw.length > 0 ? raw : null;
  }
}

export function isValidRangeValue(unit: SearchRangeUnit, raw: string): boolean {
  const value = raw.trim().toLowerCase();
  const dots = value.indexOf('..');
  if (dots < 0) {
    return isValidRangeOperand(unit, value.replace(/^(>=|<=|>|<|=)/, ''));
  }

  const bounds = [value.slice(0, dots), value.slice(dots + 2)];
  return bounds.some(Boolean) && bounds.every(b => b === '' || isValidRangeOperand(unit, b));
}

function isValidRangeOperand(unit: SearchRangeUnit, value: string): boolean {
  if (!RANGE_VALUE_PATTERNS[unit].test(value)) {
    return false;
  }
  if (unit === 'ratio') {
    return !/[:/]0+(\.0+)?$/.test(value);
  }
  if (unit === 'date' && value.includes('-')) {
    const [year, month, day] = value.split('-').map(Number);
    return month >= 1 && month <= 12 && (day === undefined || (day >= 1 && day <= new Date(year, month, 0).getDate()));
  }
  return true;
}

/** Fills in a seed for a seedless `sort:random`, so paging and prev/next keep one shuffle. */
export function withRandomSeed(query: string): string {
  return query.split(/(\s+)/).map(token => {
    const parsed = parseDirectiveToken(token);
    return parsed?.directive === SORT_DIRECTIVE && parsed.value.toLowerCase() === RANDOM_SORT_FIELD
      ? `${token}:${newRandomSeed()}`
      : token;
  }).join('');
}

export function newRandomSeed(): number {
  return Math.floor(Math.random() * 1_000_000);
}

function parseBoolean(raw: string): boolean | null {
  const option = findOption(BOOLEAN_OPTIONS, raw.trim().toLowerCase());
  return option ? option.value === 'true' : null;
}

function findOption(options: readonly SearchValueOption[], typed: string): SearchValueOption | undefined {
  return options.find(o => o.value === typed || o.aliases?.includes(typed));
}

function matchOptions(options: readonly SearchValueOption[], typed: string): readonly SearchValueOption[] {
  return options.filter(o => [o.value, ...(o.aliases ?? [])].some(v => v.startsWith(typed)));
}

function indexOfUnescapedColon(value: string): number {
  for (let i = 0; i < value.length; i++) {
    if (value[i] === '\\') {
      i++;
    } else if (value[i] === ':') {
      return i;
    }
  }
  return -1;
}

function joinTokens(tokens: string[]): string {
  return tokens.length > 0 ? `${tokens.join(' ')} ` : '';
}
