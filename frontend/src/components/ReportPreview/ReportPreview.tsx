import { lazy, Suspense, useEffect, useId, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { Skeleton, SkeletonRegion } from '../Skeleton/Skeleton';
import './ReportPreview.css';

// Просмотрщик (и через него docx-preview) — отдельный чанк: кнопка в основном бандле весит несколько байт
const ReportViewer = lazy(() => import('./ReportViewer'));

const PREVIEW_TEXT = {
    open: 'Предпросмотр',
    close: 'Закрыть',
    loading: 'Открываем просмотр…',
} as const;

type Props = {
    url: string;
    filename: string;
    /** Скачать оригинал из окна просмотра. */
    onDownload?: () => void;
    /** Текст кнопки, по умолчанию «Предпросмотр». */
    label?: string;
    className?: string;
    /** Вызывается после закрытия окна — например, чтобы вернуть фокус. */
    onClose?: () => void;
};

export function ViewerFallback() {
    return <SkeletonRegion className="report-viewer__loading report-viewer__loading--static" label={PREVIEW_TEXT.loading}>
        <div className="report-viewer__page">
            <Skeleton width="45%" height={20} />
            <Skeleton height={14} />
            <Skeleton width="80%" height={14} />
            <Skeleton height={160} />
        </div>
    </SkeletonRegion>;
}

function PreviewDialog({ url, filename, onDownload, onClose }: Props & { onClose: () => void }) {
    const dialog = useRef<HTMLDialogElement>(null);
    const titleId = useId();

    useEffect(() => {
        dialog.current?.showModal();
    }, []);

    return createPortal(<dialog ref={dialog} className="report-preview-dialog" aria-labelledby={titleId}
        onCancel={event => { event.preventDefault(); onClose(); }}
        onClick={event => { if (event.target === dialog.current) onClose(); }}>
        <header className="report-preview-header">
            <h2 id={titleId}>{filename}</h2>
            <button type="button" onClick={onClose} autoFocus>{PREVIEW_TEXT.close}</button>
        </header>
        <Suspense fallback={<div className="report-preview-content"><ViewerFallback /></div>}>
            <ReportViewer url={url} filename={filename} onDownload={onDownload} layout="dialog" />
        </Suspense>
    </dialog>, document.body);
}

/**
 * Кнопка «Предпросмотр» и модальное окно просмотра (PDF, DOCX, изображения — лайтбокс).
 * Файл запрашивается только при открытии; при закрытии запрос отменяется, фокус возвращается на кнопку.
 */
export function ReportPreview({ url, filename, onDownload, label = PREVIEW_TEXT.open, className, onClose }: Props) {
    const [open, setOpen] = useState(false);
    const button = useRef<HTMLButtonElement>(null);
    const close = () => {
        setOpen(false);
        button.current?.focus();
        onClose?.();
    };
    return <>
        <button ref={button} type="button" className={['report-preview-button', className].filter(Boolean).join(' ')}
            aria-haspopup="dialog" onClick={() => setOpen(true)}>{label}</button>
        {open && <PreviewDialog url={url} filename={filename} onDownload={onDownload} onClose={close} />}
    </>;
}
