import { useEffect, useState } from 'react';
import { api } from '../../lib/api';

function toApiPath(path: string): string {
  if (path.startsWith('/api/v1')) return path.slice('/api/v1'.length) || '/';
  if (path.startsWith('api/v1')) return `/${path.slice('api/v1'.length)}`;
  return path;
}

export function ProtectedImage({ src, alt, className, onError }: {
  src: string; alt: string; className?: string; onError?: () => void;
}) {
  const [url, setUrl] = useState<string | null>(null);

  useEffect(() => {
    let active = true;
    let objectUrl: string | undefined;
    setUrl(null);
    api.get(toApiPath(src), { responseType: 'blob' })
      .then((response) => {
        if (!active) return;
        objectUrl = URL.createObjectURL(response.data as Blob);
        setUrl(objectUrl);
      })
      .catch(() => { if (active) onError?.(); });
    return () => {
      active = false;
      if (objectUrl) URL.revokeObjectURL(objectUrl);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [src]);

  if (!url) return null;
  return <img src={url} alt={alt} className={className} />;
}

export function EmployeeAvatar({ name, code, photoUrl, className = 'h-8 w-8 text-xs', onClick, title }: {
  name?: string | null; code?: string | null; photoUrl?: string | null; className?: string;
  onClick?: () => void; title?: string;
}) {
  const [failed, setFailed] = useState(false);
  useEffect(() => { setFailed(false); }, [photoUrl]);
  const initials = (name || code || '?')
    .split(/\s+/).filter(Boolean).slice(0, 2).map((part) => part[0]?.toUpperCase()).join('') || '?';
  const content = photoUrl && !failed
    ? <ProtectedImage src={photoUrl} alt={name ?? code ?? 'Employee'} className={`${className} object-cover`} onError={() => setFailed(true)} />
    : <span className={`${className} inline-flex items-center justify-center rounded-full bg-slate-200 font-medium text-slate-600`}>{initials}</span>;
  return onClick
    ? <button type="button" title={title} className="rounded-full focus:outline-none focus:ring-2 focus:ring-accent" onClick={onClick}>{content}</button>
    : content;
}