import { AutoTagProvider } from '@models';

const LABELS: Record<AutoTagProvider, string> = {
  [AutoTagProvider.SauceNao]: 'SauceNAO',
  [AutoTagProvider.Iqdb]: 'IQDB',
  [AutoTagProvider.Danbooru]: 'Danbooru',
  [AutoTagProvider.Gelbooru]: 'Gelbooru',
};

export function getAutoTagProviderLabel(provider: AutoTagProvider): string {
  return LABELS[provider] ?? 'Unknown';
}
