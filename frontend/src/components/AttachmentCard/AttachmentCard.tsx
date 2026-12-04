import { useState } from 'react';
import { ReportPreview } from '../ReportPreview/ReportPreview';
import { parseApiError } from '../../utils/apiError';
import { downloadProtectedFile, formatFileSize, previewKindOf } from '../../utils/files';
import { FileTypeIcon } from './FileTypeIcon';
import './AttachmentCard.css';

const ATTACHMENT_TEXT = {
    preview: 'Предпросмотр',
    download: 'Скачать',
    downloading: 'Скачиваем…',
    downloadFailed: 'Не удалось скачать файл. Попробуйте ещё раз.',
} as const;

export type AttachmentFile = { id: string; fileName: string; contentType: string; sizeBytes: number };

/**
 * Карточка вложения переписки (макеты стр. 6, 138): значок типа, имя, размер, «Предпросмотр» и «Скачать».
 * Файл читается по авторизованному маршруту вложения; PDF и DOCX открываются в просмотрщике, изображения — лайтбоксом.
 */
export function AttachmentCard({ file, url }: { file: AttachmentFile; url: string }) {
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState('');
    const canPreview = previewKindOf(file.fileName) !== null;

    async function download() {
        if (busy) return;
        setBusy(true);
        setError('');
        try {
            await downloadProtectedFile(url, file.fileName);
        } catch (err) {
            setError(parseApiError(err, { fallback: ATTACHMENT_TEXT.downloadFailed }).message);
        } finally {
            setBusy(false);
        }
    }

    return <div className="attachment-card">
        <FileTypeIcon name={file.fileName} />
        <div className="attachment-card__body">
            <span className="attachment-card__name" title={file.fileName}>{file.fileName}</span>
            <span className="attachment-card__size">{formatFileSize(file.sizeBytes)}</span>
            <div className="attachment-card__actions">
                {canPreview && <ReportPreview url={url} filename={file.fileName} className="attachment-card__action"
                    label={ATTACHMENT_TEXT.preview} onDownload={() => void download()} />}
                <button type="button" className="attachment-card__action" disabled={busy}
                    aria-label={`${ATTACHMENT_TEXT.download} ${file.fileName}`} onClick={() => void download()}>
                    {busy ? ATTACHMENT_TEXT.downloading : ATTACHMENT_TEXT.download}
                </button>
            </div>
            {error && <span role="alert" className="attachment-card__error">{error}</span>}
        </div>
    </div>;
}
