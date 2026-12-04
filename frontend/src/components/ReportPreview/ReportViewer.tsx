import { useEffect, useState } from 'react';
import axiosInstance from '../../utils/axiosInstance';
import { parseApiError } from '../../utils/apiError';
import { blobTypeOf, previewKindOf } from '../../utils/files';
import { Skeleton, SkeletonRegion } from '../Skeleton/Skeleton';
import './ReportPreview.css';

const VIEWER_TEXT = {
    loadingDocument: 'Загружаем документ…',
    loadingImage: 'Загружаем изображение…',
    unsupported: 'Предпросмотр этого формата недоступен. Скачайте файл — просматривать можно PDF, DOCX, JPG, PNG и GIF.',
    failedDocument: 'Не удалось открыть документ. Попробуйте ещё раз или скачайте файл.',
    failedImage: 'Не удалось открыть изображение. Попробуйте ещё раз или скачайте файл.',
    missing: 'Файл не найден или недоступен. Обновите страницу: возможно, версия была заменена.',
    retry: 'Повторить',
    download: 'Скачать оригинал',
    openSeparately: 'Открыть в новой вкладке',
    hint: 'Если документ отображается некорректно, скачайте оригинал.',
    frameTitle: (name: string) => `Предпросмотр: ${name}`,
} as const;

/**
 * Встроенный PDF-просмотрщик браузера пишет в своей панели имя blob-адреса (`df14bedd-1…`), а не имя файла.
 * Панель скрываем: имя файла показывает наш заголовок, скачивание — наши кнопки «Скачать» и «Открыть в новой вкладке».
 */
export const PDF_FRAME_FRAGMENT = '#toolbar=0&navpanes=0';

// DOCX показывается в изолированном фрейме без скриптов, сетевых запросов и форм
const DOCX_POLICY = "default-src 'none'; img-src data:; font-src data:; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'";

type Preview = { kind: 'pdf' | 'image'; url: string } | { kind: 'docx'; html: string };

export type ReportViewerProps = {
    /** Авторизованный маршрут файла. */
    url: string;
    filename: string;
    /** Скачать оригинал — кнопка в подсказке, при ошибке и для неподдерживаемого формата. */
    onDownload?: () => void;
    /** `inline` — встроенная панель на экране, `dialog` — содержимое модального окна. */
    layout?: 'inline' | 'dialog';
};

/**
 * Просмотрщик защищённого файла: PDF — браузерный просмотр blob во фрейме, DOCX — `docx-preview`
 * (подгружается лениво и рисует в изолированный фрейм), изображения — `<img>`.
 * Файл запрашивается с авторизацией; при смене файла или закрытии запрос отменяется, blob освобождается.
 */
export default function ReportViewer({ url, filename, onDownload, layout = 'dialog' }: ReportViewerProps) {
    const kind = previewKindOf(filename);
    const [attempt, setAttempt] = useState(0);
    // Результат привязан к ключу запроса: при смене файла или повторе прежний результат сразу перестаёт показываться
    const requestKey = `${attempt}|${url}|${filename}`;
    const [result, setResult] = useState<{ key: string; preview?: Preview; error?: string }>({ key: '' });
    const [readyKey, setReadyKey] = useState('');
    const preview = result.key === requestKey ? result.preview ?? null : null;
    const error = result.key === requestKey ? result.error ?? null : null;
    const imageReady = readyKey === requestKey;
    const isImage = kind === 'image';

    useEffect(() => {
        if (!kind) return;
        const controller = new AbortController();
        let objectUrl: string | undefined;
        const key = `${attempt}|${url}|${filename}`;
        async function load() {
            try {
                const response = await axiosInstance.get<ArrayBuffer>(url, {
                    responseType: 'arraybuffer',
                    // Тот же адрес, что и у «Скачать»: после просмотра скачивание отвечает 304 из кэша браузера
                    signal: controller.signal,
                });
                if (controller.signal.aborted) return;
                if (kind === 'docx') {
                    const { renderAsync } = await import('docx-preview');
                    if (controller.signal.aborted) return;
                    // Отрисовка вне документа; результат показывается только в фрейме с sandbox и CSP
                    const container = document.createElement('div');
                    await renderAsync(response.data, container, undefined, { useBase64URL: true, renderAltChunks: false });
                    if (controller.signal.aborted) return;
                    setResult({ key, preview: { kind: 'docx', html: `<!doctype html><html><head><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="${DOCX_POLICY}"><style>body{margin:0} .docx-wrapper{padding:16px!important}</style></head><body>${container.innerHTML}</body></html>` } });
                } else {
                    objectUrl = URL.createObjectURL(new Blob([response.data], { type: blobTypeOf(filename) }));
                    setResult({ key, preview: { kind: kind === 'image' ? 'image' : 'pdf', url: objectUrl } });
                }
            } catch (err) {
                if (controller.signal.aborted) return;
                const info = parseApiError(err, { fallback: kind === 'image' ? VIEWER_TEXT.failedImage : VIEWER_TEXT.failedDocument });
                setResult({ key, error: info.status === 404 ? VIEWER_TEXT.missing : info.isNetwork || info.isTimeout ? info.message
                    : kind === 'image' ? VIEWER_TEXT.failedImage : VIEWER_TEXT.failedDocument });
            }
        }
        void load();
        return () => {
            controller.abort();
            if (objectUrl) URL.revokeObjectURL(objectUrl);
        };
    }, [url, filename, kind, attempt]);

    const loading = Boolean(kind) && !error && (!preview || (preview.kind === 'image' && !imageReady));
    const downloadButton = onDownload && <button type="button" className="report-viewer__download" onClick={onDownload}>
        {VIEWER_TEXT.download}
    </button>;

    return <div className={`report-viewer report-viewer--${layout}`}>
        <div className="report-preview-content" aria-busy={loading}>
            {loading && <SkeletonRegion className="report-viewer__loading"
                label={isImage ? VIEWER_TEXT.loadingImage : VIEWER_TEXT.loadingDocument}>
                <div className="report-viewer__page">
                    <Skeleton width="45%" height={20} />
                    <Skeleton height={14} />
                    <Skeleton height={14} />
                    <Skeleton width="80%" height={14} />
                    <Skeleton height={160} />
                    <Skeleton width="60%" height={14} />
                </div>
            </SkeletonRegion>}
            {!kind ? <div className="report-viewer__message" role="status">
                <p>{VIEWER_TEXT.unsupported}</p>
                {downloadButton}
            </div>
                : error ? <div className="report-viewer__message" role="alert">
                    <p>{error}</p>
                    <div className="report-viewer__actions">
                        <button type="button" className="report-viewer__retry" onClick={() => setAttempt(n => n + 1)}>{VIEWER_TEXT.retry}</button>
                        {downloadButton}
                    </div>
                </div>
                    : preview?.kind === 'image' ? <img className="report-preview-image" src={preview.url} alt={filename}
                        decoding="async" onLoad={() => setReadyKey(requestKey)} onError={() => setResult({ key: requestKey, error: VIEWER_TEXT.failedImage })} />
                        : preview?.kind === 'pdf' ? <iframe className="report-preview-frame" title={VIEWER_TEXT.frameTitle(filename)} src={`${preview.url}${PDF_FRAME_FRAGMENT}`} />
                            : preview?.kind === 'docx' ? <iframe className="report-preview-frame report-preview-frame--docx"
                                title={VIEWER_TEXT.frameTitle(filename)} sandbox="" srcDoc={preview.html} /> : null}
        </div>
        {preview && preview.kind !== 'image' && !error && <div className="report-preview-hint">
            <span>{VIEWER_TEXT.hint}</span>
            {preview.kind === 'pdf' && <a className="report-viewer__link" href={preview.url} target="_blank" rel="noopener noreferrer">
                {VIEWER_TEXT.openSeparately}
            </a>}
            {downloadButton}
        </div>}
    </div>;
}
