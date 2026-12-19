import { TagCategoryKind } from '@services/api/damebooru/models';
import { type FormDropdownOption } from '@shared/components/dropdown/form-dropdown.component';

export const CATEGORY_OPTIONS: FormDropdownOption<TagCategoryKind>[] = [
  { label: 'General', value: TagCategoryKind.General },
  { label: 'Artist', value: TagCategoryKind.Artist },
  { label: 'Character', value: TagCategoryKind.Character },
  { label: 'Copyright', value: TagCategoryKind.Copyright },
  { label: 'Meta', value: TagCategoryKind.Meta },
];

export const CATEGORY_TEXT_CLASSES: Record<TagCategoryKind, string> = {
  [TagCategoryKind.General]: 'text-tag-general',
  [TagCategoryKind.Artist]: 'text-tag-artist',
  [TagCategoryKind.Character]: 'text-tag-character',
  [TagCategoryKind.Copyright]: 'text-tag-copyright',
  [TagCategoryKind.Meta]: 'text-tag-meta',
};
