export const PREMIUM_THEMES = [
  { value: 'classic', label: 'Clásico' },
  { value: 'nebula', label: 'Nebulosa' },
  { value: 'glacial', label: 'Glacial' },
  { value: 'solar', label: 'Solar' },
] as const;

export type PremiumTheme = (typeof PREMIUM_THEMES)[number]['value'];
