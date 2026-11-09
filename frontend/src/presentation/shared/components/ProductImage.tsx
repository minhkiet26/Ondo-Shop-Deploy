import { ImageOff } from 'lucide-react';
import { useState } from 'react';

type Props = {
  src?: string | null;
  alt: string;
  className?: string;
};

export function ProductImage({ src, alt, className }: Props) {
  // Remount the image state when its URL changes, including after a product edit.
  return <ProductImageContent key={src} src={src} alt={alt} className={className} />;
}

function ProductImageContent({ src, alt, className }: Props) {
  const [failed, setFailed] = useState(false);

  if (!src?.trim() || failed) {
    return (
      <div
        role="img"
        aria-label={`${alt}: image unavailable`}
        className={`flex flex-col items-center justify-center gap-2 text-zinc-400 ${className ?? ''}`}
      >
        <ImageOff className="h-8 w-8" aria-hidden="true" />
        <span className="text-xs">Image unavailable</span>
      </div>
    );
  }

  return <img src={src} alt={alt} className={className} onError={() => setFailed(true)} />;
}
