/**
 * Central product identity for the AAA-branded offline UI.
 * The authoritative AAA Safety & Security logo is bundled locally; no runtime asset is fetched from the network.
 */
export const branding = {
  productName: 'AAA Attendance Management System',
  shortName: 'AAA Attendance',
  clientBrand: 'AAA Safety & Security',
  // Preserved legal/copyright wording for the existing installation.
  legalCopyright: `© ${new Date().getFullYear()} Attendance System`,
  logo: {
    alt: 'AAA Safety & Security',
    full: '/branding/aaa-logo-full.png',
    medium: '/branding/aaa-logo-256.png',
    large: '/branding/aaa-logo-128.png',
    compact: '/branding/aaa-logo-64.png',
    small: '/branding/aaa-logo-32.png',
    favicon: '/branding/aaa-favicon-32.png',
    appleTouch: '/apple-touch-icon.png',
  },
} as const;

export function brandLogoSource(size: number): string {
  if (size >= 200) return branding.logo.full;
  if (size >= 64) return branding.logo.large;
  if (size >= 36) return branding.logo.compact;
  return branding.logo.small;
}
