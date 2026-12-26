import { brandLogoSource, branding } from '../../lib/branding';

/**
 * Displays the authoritative AAA Safety & Security logo on a light plate so it remains
 * legible on carbon-black and charcoal surfaces. Size selects an optimized local asset.
 */
export function BrandLogo({ size = 40, decorative = false, className = '' }: {
  size?: number; decorative?: boolean; className?: string;
}) {
  const radius = Math.max(6, Math.round(size * 0.22));
  return (
    <span
      className={`brand-logo-plate ${className}`}
      style={{ width: size, height: size, padding: Math.max(2, Math.round(size * 0.08)), borderRadius: radius }}
      aria-hidden={decorative || undefined}
    >
      <img
        src={brandLogoSource(size)}
        width={size}
        height={size}
        alt={decorative ? '' : branding.logo.alt}
        className="block h-full w-full object-contain"
        loading="eager"
        decoding="async"
        draggable={false}
      />
    </span>
  );
}

/** Compact brand lock-up used where space is limited (sidebar, license screens, loading states). */
export function BrandLockup({ size = 40, tone = 'light', className = '' }: {
  size?: number; tone?: 'light' | 'dark'; className?: string;
}) {
  return (
    <span className={`flex min-w-0 items-center gap-3 ${className}`}>
      <BrandLogo size={size} decorative />
      <span className="min-w-0">
        <span className={`block truncate text-sm font-bold tracking-tight ${tone === 'dark' ? 'text-white' : 'text-ink'}`}>{branding.shortName}</span>
        <span className={`mt-0.5 block truncate text-[10px] font-medium uppercase tracking-[.10em] ${tone === 'dark' ? 'text-slate-400' : 'text-slate-500'}`}>{branding.clientBrand}</span>
      </span>
    </span>
  );
}
