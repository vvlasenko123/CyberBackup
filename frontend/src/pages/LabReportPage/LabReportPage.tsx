import { ReportPreview } from '../../components/ReportPreview/ReportPreview';
import { Skeleton } from '../../components/Skeleton/Skeleton';
import LabReportSkeleton from './LabReportSkeleton';
import { useState, useEffect, useRef } from 'react';
import { useParams, useNavigate, useLocation } from 'react-router-dom';
import axiosInstance from '../../utils/axiosInstance';
import { Icon } from '../../components/Icon';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { parseApiError, UPLOAD_TIMEOUT_MS } from '../../utils/apiError';
import '../../components/HeroPanel/HeroPanel.css';
import './LabReportPage.css';
import { useIsPhone } from '../../hooks/useIsPhone';
import { serverNow } from '../../utils/serverClock';
import LabReportMobile, { type MobileReportView, type SentReport } from './LabReportMobile';
import { LinkifiedText } from '../../components/LinkifiedText/LinkifiedText';

const LAB_REPORT_TEXT = {
    uploadFailed: 'Не удалось загрузить отчёт. Попробуйте ещё раз.',
    historyFailed: 'Не удалось обновить историю отчётов. Попробуйте обновить страницу.',
    downloadFailed: 'Не удалось скачать отчёт. Попробуйте ещё раз.',
    retryUpload: 'Повторить отправку',
    retryHistory: 'Обновить историю',
    wrongType: 'Загрузите отчёт в формате PDF или DOCX.',
    tooLarge: 'Файл больше 10 МБ. Сожмите его или сохраните заново и попробуйте ещё раз.',
    empty: 'Файл пустой. Выберите другой файл.',
    progress: 'Загрузка отчёта',
} as const;

/** Ограничения отчёта — те же, что на сервере (LaboratoryService): PDF и DOCX до 10 МБ, тип проверяется по содержимому. */
const REPORT_ACCEPT = '.pdf,.docx';
const REPORT_MAX_BYTES = 10 * 1024 * 1024;

function reportFileProblem(file: File): string | null {
    if (!/\.(pdf|docx)$/i.test(file.name)) return LAB_REPORT_TEXT.wrongType;
    if (file.size === 0) return LAB_REPORT_TEXT.empty;
    if (file.size > REPORT_MAX_BYTES) return LAB_REPORT_TEXT.tooLarge;
    return null;
}

type ScreenError = { message: string; traceId?: string | null; retry?: () => void; retryLabel?: string };

const downloadFileByUrl = async (url: string, fallbackName: string, onError: () => void) => {
    try {
        const response = await axiosInstance.get(url, { responseType: 'blob' });
        const contentDisposition = response.headers['content-disposition'] as string | undefined;
        let filename = fallbackName;
        if (contentDisposition) {
            const match = contentDisposition.match(/filename\*?=(?:UTF-8'')?["']?([^"';\n]+)/i);
            if (match) filename = decodeURIComponent(match[1]);
        }
        const blob = new Blob([response.data as BlobPart], { type: response.headers['content-type'] as string });
        const blobUrl = window.URL.createObjectURL(blob);
        const link = document.createElement('a');
        link.href = blobUrl;
        link.download = filename;
        document.body.appendChild(link);
        link.click();
        document.body.removeChild(link);
        window.URL.revokeObjectURL(blobUrl);
    } catch {
        onError();
    }
};

type ReportStatus = 0 | 1 | 2 | 3 | 4;

type ReportVersion = {
    versionId: string;
    versionNumber: number;
    originalFileName: string;
    fileSizeBytes: number;
    status: ReportStatus;
    points: number | null;
    teacherComment: string | null;
    createDateUtc: string;
    checkedByTeacherFullName: string | null;
    fileDownloadUrl: string | null;
};

type MyReport = {
    reportId: string;
    status: ReportStatus;
    points: number | null;
    teacherComment: string | null;
    allowResubmit: boolean;
    versions: ReportVersion[];
};

type LocationState = {
    labTitle?: string;
    /** Срок работы из карточки; без него экран берёт срок из карточки работы вместе с названием */
    deadlineAtUtc?: string | null;
};

const STATUS_META: Record<ReportStatus, { label: string; className: string }> = {
    0: { label: 'Не отправлен', className: 'lab-report-status-badge--not-submitted' },
    1: { label: 'На проверке', className: 'lab-report-status-badge--submitted' },
    2: { label: 'На проверке', className: 'lab-report-status-badge--underreview' },
    3: { label: 'Нужны правки', className: 'lab-report-status-badge--revision' },
    4: { label: 'Принята', className: 'lab-report-status-badge--accepted' },
};

const formatDate = (iso: string) => {
    const d = new Date(iso);
    return d.toLocaleDateString('ru-RU', { day: '2-digit', month: '2-digit', year: 'numeric' });
};

/** Строки экрана отчёта на компьютере (редизайн, макет m06). */
const REPORT_VIEW_TEXT = {
    lab: 'Лабораторная',
    kicker: (title: string) => `${title} · отчёт`,
    title: (report: MyReport | null, revision: ReportVersion | null) => {
        if (!report || report.status === 0) return 'Сдайте отчёт';
        if (report.status === 3) return `Нужны правки — загрузите версию ${(revision?.versionNumber ?? report.versions.length) + 1}`;
        if (report.status === 4) return 'Отчёт принят';
        return 'Отчёт на проверке';
    },
    trackLabel: 'Состояние отчёта',
    steps: { submitted: 'Сдан', review: 'На проверке', revision: 'Нужны правки', accepted: 'Принят' },
    comment: 'Комментарий преподавателя',
    version: (n: number) => `версия ${n}`,
    choose: 'Выбрать файл отчёта',
    drop: 'Перетащите файл сюда или выберите на компьютере',
    dropHint: 'PDF или DOCX, до 10 МБ — проверяем до отправки',
    submit: 'Сдать отчёт',
    submitFix: 'Загрузить исправленную версию',
    sending: 'Отправка…',
    sent: 'Отчёт отправлен. Преподаватель увидит его в очереди проверки.',
    noUpload: 'Повторная загрузка отчёта сейчас недоступна',
    deadlineClosed: (date: string) => `Срок сдачи истёк ${date}. Новую версию отправить нельзя — напишите преподавателю.`,
    ask: 'Задать вопрос преподавателю',
    acceptedNoUpload: 'Отчёт принят — новую версию отправлять не нужно',
    summary: 'Итог',
    summaryPending: 'Баллы появятся, когда отчёт примут.',
    summaryAccepted: (who: string | null) => who ? `Проверил(а): ${who}` : 'Отчёт принят',
    history: 'История версий',
} as const;

type TrackState = 'done' | 'current' | 'todo';

/** Лента «Сдан — На проверке — Нужны правки — Принят»: шаг правок виден только когда отчёт вернули. */
function reportTrack(status: ReportStatus): { key: string; label: string; state: TrackState }[] {
    const steps: { key: string; label: string; state: TrackState }[] = [
        { key: 'submitted', label: REPORT_VIEW_TEXT.steps.submitted, state: status >= 1 ? 'done' : 'current' },
        { key: 'review', label: REPORT_VIEW_TEXT.steps.review, state: status === 1 || status === 2 ? 'current' : status >= 3 ? 'done' : 'todo' },
    ];
    if (status === 3) steps.push({ key: 'revision', label: REPORT_VIEW_TEXT.steps.revision, state: 'current' });
    steps.push({ key: 'accepted', label: REPORT_VIEW_TEXT.steps.accepted, state: status === 4 ? 'done' : 'todo' });
    return steps;
}

const latestCheckedBy = (report: MyReport) =>
    report.versions.slice().sort((a, b) => b.versionNumber - a.versionNumber).find(v => v.checkedByTeacherFullName)?.checkedByTeacherFullName ?? null;

const CloudUploadIcon = () => (
    <svg width="40" height="40" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round">
        <polyline points="16 16 12 12 8 16" />
        <line x1="12" y1="12" x2="12" y2="21" />
        <path d="M20.39 18.39A5 5 0 0018 9h-1.26A8 8 0 103 16.3" />
    </svg>
);

const LabReportContent = () => {
    const { labId } = useParams<{ labId: string }>();
    const navigate = useNavigate();
    const location = useLocation();
    const state = location.state as LocationState | null;

    // CB-23: на телефоне без явного выбора открывается «Новая версия», если загрузка разрешена (макет 122)
    const isPhone = useIsPhone();
    const [chosenView, setView] = useState<MobileReportView | null>(null);
    const [titleLoading, setTitleLoading] = useState(!state?.labTitle);
    const [report, setReport] = useState<MyReport | null>(null);
    const [labTitle, setLabTitle] = useState(state?.labTitle ?? '');
    const [deadlineAtUtc, setDeadlineAtUtc] = useState<string | null>(state?.deadlineAtUtc ?? null);
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState<ScreenError | null>(null);

    const [selectedFile, setSelectedFile] = useState<File | null>(null);
    const [isDragOver, setIsDragOver] = useState(false);
    const [uploading, setUploading] = useState(false);
    const [uploadSuccess, setUploadSuccess] = useState(false);
    const [uploadProgress, setUploadProgress] = useState<number | null>(null);
    const [sent, setSent] = useState<SentReport | null>(null);
    const fileInputRef = useRef<HTMLInputElement>(null);

    const currentLabId = useRef(labId);

    const requestReport = async () =>
        (await axiosInstance.get<MyReport>(`/public/api/v1/laboratories/${labId}/reports/my`)).data;

    const fetchReport = async () => {
        try {
            const data = await requestReport();
            if (currentLabId.current === labId) setReport(data);
        } catch (err) {
            if (currentLabId.current !== labId) return;
            const info = parseApiError(err, { fallback: LAB_REPORT_TEXT.historyFailed });
            if (info.status !== 404) setError({
                message: LAB_REPORT_TEXT.historyFailed,
                traceId: info.traceId,
                retry: () => { setError(null); void fetchReport(); },
                retryLabel: LAB_REPORT_TEXT.retryHistory,
            });
        } finally {
            if (currentLabId.current === labId) setLoading(false);
        }
    };

    useEffect(() => {
        currentLabId.current = labId;
        let active = true;
        const fetchLabTitle = async () => {
            if (state?.labTitle) return;
            try {
                const res = await axiosInstance.get<{ title: string; deadlineAtUtc?: string | null }>(`/public/api/v1/laboratories/${labId}`);
                if (active) {
                    setLabTitle(res.data.title);
                    setDeadlineAtUtc(res.data.deadlineAtUtc ?? null);
                }
            } catch {
                // ignore
            } finally {
                if (active) setTitleLoading(false);
            }
        };

        void fetchReport();
        fetchLabTitle();
        return () => { active = false; currentLabId.current = undefined; };
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [labId]);

    const handleFileSelect = (file: File) => {
        setUploadSuccess(false);
        const problem = reportFileProblem(file);
        if (problem) {
            setSelectedFile(null);
            setError({ message: problem });
            return;
        }
        setError(null);
        setSelectedFile(file);
    };

    const handleDrop = (e: React.DragEvent) => {
        e.preventDefault();
        setIsDragOver(false);
        const file = e.dataTransfer.files[0];
        if (file) handleFileSelect(file);
    };

    const markUploaded = (file: File, versionNumber: number | null) => {
        setSelectedFile(null);
        setUploadSuccess(true);
        setSent({ fileName: file.name, size: file.size, versionNumber });
    };

    const lastVersion = (data: MyReport | null | undefined) =>
        (data?.versions ?? []).reduce((max, version) => Math.max(max, version.versionNumber), 0);

    const handleUpload = async () => {
        if (!selectedFile || uploading) return;
        const file = selectedFile;
        const versionsBefore = report?.versions?.length ?? 0;
        const afterView: MobileReportView = isPhone ? 'sent' : 'history';
        setUploading(true);
        setUploadProgress(0);
        setError(null);
        try {
            const formData = new FormData();
            formData.append('file', selectedFile);
            await axiosInstance.post(
                `/public/api/v1/laboratories/${labId}/reports`,
                formData,
                {
                    headers: { 'Content-Type': 'multipart/form-data' },
                    timeout: UPLOAD_TIMEOUT_MS,
                    onUploadProgress: event => {
                        if (event.total) setUploadProgress(Math.min(100, Math.round(event.loaded * 100 / event.total)));
                    },
                }
            );
            if (currentLabId.current !== labId) return;
            markUploaded(file, lastVersion(report) + 1);
            await fetchReport();
            if (currentLabId.current === labId) setView(afterView);
        } catch (err) {
            if (currentLabId.current !== labId) return;
            const info = parseApiError(err, { fallback: LAB_REPORT_TEXT.uploadFailed });
            if (info.isNetwork || info.isTimeout || info.status === 409) {
                // Ответ мог потеряться уже после того, как сервер принял файл: сверяемся с историей,
                // чтобы не отправить ту же версию второй раз вслепую
                const fresh = await requestReport().catch(() => null);
                if (currentLabId.current !== labId) return;
                if (fresh) setReport(fresh);
                if (fresh && (fresh.versions?.length ?? 0) > versionsBefore && info.status !== 409) {
                    markUploaded(file, lastVersion(fresh));
                    setView(afterView);
                    return;
                }
            }
            setError({
                message: info.message,
                traceId: info.traceId,
                retry: info.retryable ? () => { void handleUpload(); } : undefined,
                retryLabel: LAB_REPORT_TEXT.retryUpload,
            });
        } finally {
            if (currentLabId.current === labId) {
                setUploading(false);
                setUploadProgress(null);
            }
        }
    };

    // Комментарий к правкам показывается, пока он актуален: после принятия более новой версии он уже не про текущий отчёт
    const newestRevision = report?.versions
        ?.filter(v => v.status === 3)
        .sort((a, b) => b.versionNumber - a.versionNumber)[0] ?? null;
    const acceptedAfterRevision = Boolean(newestRevision && report?.versions
        .some(v => v.status === 4 && v.versionNumber > newestRevision.versionNumber));
    const latestRevisionVersion = acceptedAfterRevision ? null : newestRevision;

    // Срок сверяется по часам сервера: после него сервер не примет версию (laboratory_report.deadline_expired)
    const deadlinePassed = Boolean(deadlineAtUtc && new Date(deadlineAtUtc).getTime() < serverNow().getTime());
    const canUpload = (!report || report.allowResubmit) && !deadlinePassed;
    const closedByDeadline = deadlinePassed && (!report || report.allowResubmit)
        ? REPORT_VIEW_TEXT.deadlineClosed(new Date(deadlineAtUtc!).toLocaleString('ru-RU', { day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit' }))
        : null;
    const askTeacher = () => navigate(`/questions/new?labId=${encodeURIComponent(labId ?? '')}`);

    if (loading) return <LabReportSkeleton />;

    const view: MobileReportView = chosenView ?? (isPhone && canUpload ? 'upload' : 'history');
    const download = (url: string, name: string) =>
        downloadFileByUrl(url, name, () => setError({ message: LAB_REPORT_TEXT.downloadFailed }));

    if (isPhone) {
        const versions = (report?.versions ?? []).slice().sort((a, b) => b.versionNumber - a.versionNumber);
        return <LabReportMobile labId={labId ?? ''} labTitle={labTitle} titleLoading={titleLoading} view={view}
            onViewChange={next => { setView(next); if (next === 'upload') setUploadSuccess(false); }}
            versions={versions} canUpload={canUpload} revision={latestRevisionVersion}
            selectedFile={selectedFile} onFileSelect={handleFileSelect} accept={REPORT_ACCEPT}
            uploading={uploading} uploadProgress={uploadProgress} onUpload={() => void handleUpload()}
            error={error} sent={sent} closedNote={closedByDeadline} onAsk={askTeacher}
            onDownload={version => { if (version.fileDownloadUrl) void download(version.fileDownloadUrl, version.originalFileName); }} />;
    }

    return (
        <div className="lab-report-page">
            <div className="lab-report-breadcrumb">
                <button className="lab-report-breadcrumb-link" onClick={() => navigate('/labs')}>
                    Лабораторные
                </button>
                <span className="lab-report-breadcrumb-sep">/</span>
                <button className="lab-report-breadcrumb-link" onClick={() => navigate(`/labs/${labId}`)}>
                    {titleLoading ? <Skeleton width={180} height={18} /> : labTitle || 'Лабораторная'}
                </button>
                <span className="lab-report-breadcrumb-sep">/</span>
                <span className="lab-report-breadcrumb-current">Отчёт</span>
            </div>

            <section className="hero-panel lab-report-hero" aria-labelledby="lab-report-hero-title">
                <p className="hero-panel__kicker">{titleLoading ? <Skeleton width={180} height={14} /> : REPORT_VIEW_TEXT.kicker(labTitle || REPORT_VIEW_TEXT.lab)}</p>
                <h2 className="hero-panel__title" id="lab-report-hero-title">{REPORT_VIEW_TEXT.title(report, latestRevisionVersion)}</h2>
                <ol className="lab-report-track" aria-label={REPORT_VIEW_TEXT.trackLabel}>
                    {reportTrack(report?.status ?? 0).map(step => (
                        <li key={step.key} className={`lab-report-track__step lab-report-track__step--${step.state}`}
                            aria-current={step.state === 'current' ? 'step' : undefined}>{step.label}</li>
                    ))}
                </ol>
            </section>

            <ErrorBanner
                className="lab-report-error-banner"
                error={error ? { message: error.message, traceId: error.traceId ?? null } : null}
                onRetry={error?.retry}
                retryLabel={error?.retryLabel}
                retrying={uploading}
            />

            <div className="lab-report-layout">
                <div className="lab-report-upload">
                    {latestRevisionVersion && (
                        <section className="lab-report-revision-card" aria-labelledby="lab-report-comment">
                            <div className="lab-report-revision-header">
                                <h3 className="lab-report-comment-title" id="lab-report-comment">{REPORT_VIEW_TEXT.comment}</h3>
                                <span>{REPORT_VIEW_TEXT.version(latestRevisionVersion.versionNumber)}{latestRevisionVersion.checkedByTeacherFullName ? ` · ${latestRevisionVersion.checkedByTeacherFullName}` : ''}</span>
                            </div>
                            <LinkifiedText as="p" className="lab-report-revision-comment-text" text={latestRevisionVersion.teacherComment ? `«${latestRevisionVersion.teacherComment}»` : '—'} />
                        </section>
                    )}

                    {canUpload ? (
                        <div className="lab-report-upload-card">
                            <div
                                className={[
                                    'lab-report-dropzone',
                                    isDragOver ? 'lab-report-dropzone--over' : '',
                                    selectedFile ? 'lab-report-dropzone--has-file' : '',
                                ].filter(Boolean).join(' ')}
                                onDragOver={e => { e.preventDefault(); setIsDragOver(true); }}
                                onDragLeave={() => setIsDragOver(false)}
                                onDrop={handleDrop}
                                onClick={() => fileInputRef.current?.click()}
                            >
                                <input
                                    ref={fileInputRef}
                                    className="lab-report-dropzone-input"
                                    type="file"
                                    accept={REPORT_ACCEPT}
                                    aria-label={REPORT_VIEW_TEXT.choose}
                                    onChange={e => {
                                        const file = e.target.files?.[0];
                                        if (file) handleFileSelect(file);
                                    }}
                                    onClick={e => e.stopPropagation()}
                                />
                                <div className="lab-report-dropzone-icon">
                                    {selectedFile
                                        ? <Icon name="check" size={40} color="#22C55E" />
                                        : <CloudUploadIcon />}
                                </div>
                                {selectedFile ? (
                                    <p className="lab-report-dropzone-filename">{selectedFile.name}</p>
                                ) : (
                                    <>
                                        <p className="lab-report-dropzone-text">{REPORT_VIEW_TEXT.drop}</p>
                                        <p className="lab-report-dropzone-hint">{REPORT_VIEW_TEXT.dropHint}</p>
                                    </>
                                )}
                            </div>

                            {uploading && uploadProgress !== null && (
                                <progress className="lab-report-progress" max={100} value={uploadProgress}
                                    aria-label={LAB_REPORT_TEXT.progress} />
                            )}

                            {/* Одна главная кнопка: её текст зависит от состояния отчёта */}
                            <button
                                className="lab-report-submit"
                                onClick={handleUpload}
                                disabled={!selectedFile || uploading}
                            >
                                {uploading ? REPORT_VIEW_TEXT.sending : latestRevisionVersion ? REPORT_VIEW_TEXT.submitFix : REPORT_VIEW_TEXT.submit}
                            </button>
                        </div>
                    ) : (
                        <div className="lab-report-history-empty">
                            {report?.status === 4 ? REPORT_VIEW_TEXT.acceptedNoUpload : closedByDeadline ?? REPORT_VIEW_TEXT.noUpload}
                            {closedByDeadline && (
                                <button type="button" className="lab-report-ask" onClick={askTeacher}>{REPORT_VIEW_TEXT.ask}</button>
                            )}
                        </div>
                    )}

                    {uploadSuccess && (
                        <p className="lab-report-success" role="status">{REPORT_VIEW_TEXT.sent}</p>
                    )}
                </div>

                <aside className="lab-report-summary" aria-labelledby="lab-report-summary-title">
                    <h3 className="lab-report-comment-title" id="lab-report-summary-title">{REPORT_VIEW_TEXT.summary}</h3>
                    <p className="lab-report-summary__points">{report?.status === 4 && report.points != null ? report.points : '—'}</p>
                    <p className="lab-report-summary__hint">{report?.status === 4 ? REPORT_VIEW_TEXT.summaryAccepted(latestCheckedBy(report)) : REPORT_VIEW_TEXT.summaryPending}</p>
                </aside>
            </div>

            <section className="lab-report-history" aria-labelledby="lab-report-history-title">
                    <h3 className="lab-report-comment-title" id="lab-report-history-title">{REPORT_VIEW_TEXT.history}</h3>
                    {!report || !report.versions || report.versions.length === 0 ? (
                        <div className="lab-report-history-empty">Отчёты ещё не загружались</div>
                    ) : (
                        <table className="lab-report-history-table">
                            <thead>
                                <tr>
                                    <th>Версия</th>
                                    <th>Дата</th>
                                    <th>Статус</th>
                                    <th></th>
                                </tr>
                            </thead>
                            <tbody>
                                {report.versions
                                    .sort((a, b) => b.versionNumber - a.versionNumber)
                                    .map(version => {
                                        const statusMeta = STATUS_META[version.status];
                                        return (
                                            <tr key={version.versionId}>
                                                <td className="lab-report-history-version">
                                                    v{version.versionNumber}
                                                </td>
                                                <td>{formatDate(version.createDateUtc)}</td>
                                                <td>
                                                    <span className={`lab-report-status-badge ${statusMeta.className}`}>
                                                        {statusMeta.label}
                                                    </span>
                                                </td>
                                                <td>
                                                    {version.fileDownloadUrl && (
                                                        <>
                                                            <ReportPreview url={version.fileDownloadUrl} filename={version.originalFileName} />
                                                            <button
                                                                className="lab-report-download-btn"
                                                                onClick={() => downloadFileByUrl(version.fileDownloadUrl!, version.originalFileName, () => setError({ message: LAB_REPORT_TEXT.downloadFailed }))}
                                                            >
                                                                Скачать
                                                            </button>
                                                        </>
                                                    )}
                                                </td>
                                            </tr>
                                        );
                                    })}
                            </tbody>
                        </table>
                    )}
            </section>
        </div>
    );
};

const LabReportPage = () => {
    const { labId } = useParams<{ labId: string }>();
    return <LabReportContent key={labId} />;
};

export default LabReportPage;
