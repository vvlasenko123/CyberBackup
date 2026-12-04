import { fileExtension, previewKindOf } from '../../utils/files';

const LABELS: Record<string, string> = { pdf: 'PDF', docx: 'DOC', image: 'IMG' };

/** Значок типа файла по макету (стр. 6): лист с подписью формата. */
export function FileTypeIcon({ name }: { name: string }) {
    const kind = previewKindOf(name);
    const label = kind ? LABELS[kind === 'image' ? 'image' : kind] : (fileExtension(name).slice(0, 4).toUpperCase() || 'FILE');
    return <span className={`file-type-icon file-type-icon--${kind ?? 'other'}`} aria-hidden="true">
        <svg width="28" height="34" viewBox="0 0 28 34" focusable="false">
            <path d="M3 0h15l10 10v21a3 3 0 0 1-3 3H3a3 3 0 0 1-3-3V3a3 3 0 0 1 3-3z" fill="currentColor" />
            <path d="M18 0v7a3 3 0 0 0 3 3h7" fill="rgba(255,255,255,.35)" />
            <path d="M6 22h16M6 26h16M6 30h10" stroke="rgba(255,255,255,.55)" strokeWidth="1.5" />
        </svg>
        <span className="file-type-icon__label">{label}</span>
    </span>;
}
