import { useEffect, useRef, type ReactNode } from 'react';
import { useNavigate } from 'react-router-dom';
import { ReportPreview } from '../../components/ReportPreview/ReportPreview';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { MobileActionBar, MobileBackBar } from '../../components/MobileUi/MobileUi';
import { Skeleton } from '../../components/Skeleton/Skeleton';
import { Icon } from '../../components/Icon';
import { fileExtension, formatFileSize } from '../../utils/files';
import '../../components/MobileUi/MobileUi.css';
import { LinkifiedText } from '../../components/LinkifiedText/LinkifiedText';

type ReportStatus = 0 | 1 | 2 | 3 | 4;

export type MobileReportVersion = {
    versionId: string;
    versionNumber: number;
    originalFileName: string;
    fileSizeBytes: number;
    status: ReportStatus;
    points: number | null;
    teacherComment: string | null;
    createDateUtc: string;
    fileDownloadUrl: string | null;
};

export type MobileReportView = 'upload' | 'history' | 'sent';
export type SentReport = { fileName: string; size: number; versionNumber: number | null };

type Props = {
    labId: string;
    labTitle: string;
    titleLoading: boolean;
    view: MobileReportView;
    onViewChange: (view: MobileReportView) => void;
    versions: MobileReportVersion[];
    canUpload: boolean;
    revision: MobileReportVersion | null;
    selectedFile: File | null;
    onFileSelect: (file: File) => void;
    accept: string;
    uploading: boolean;
    uploadProgress: number | null;
    onUpload: () => void;
    error: { message: string; traceId?: string | null; retry?: () => void; retryLabel?: string } | null;
    sent: SentReport | null;
    onDownload: (version: MobileReportVersion) => void;
    /** Почему загрузка закрыта сроком; null — закрыта статусом отчёта или открыта */
    closedNote?: string | null;
    onAsk?: () => void;
};

const TEXT = {
    title: 'Сдача отчёта',
    tabs: 'Отчёт',
    newVersion: 'Новая версия',
    history: 'История версий',
    revisionTitle: (n: number) => `Версия ${n} · Нужны правки`,
    teacherComment: 'Комментарий преподавателя',
    revisionHint: 'Исправьте отчёт и загрузите новую версию.',
    uploadTitle: 'Новая версия отчёта',
    addFile: 'Добавьте файл отчёта',
    limits: 'PDF или DOCX · до 10 МБ',
    choose: 'Выбрать файл',
    replace: 'Заменить файл',
    afterSend: 'После отправки отчёт появится в истории версий со статусом «На проверке».',
    send: 'Отправить отчёт',
    sending: (progress: number | null) => (progress === null ? 'Отправляем…' : `Отправляем… ${progress} %`),
    progressLabel: 'Загрузка отчёта',
    uploadClosed: 'Новую версию сейчас загрузить нельзя: отчёт на проверке или уже принят.',
    ask: 'Задать вопрос преподавателю',
    historyIntro: (title: string) => `Только ваши отчёты по работе «${title}»`,
    historyEmpty: 'Отчёты ещё не загружались',
    historyEmptyHint: 'Загрузите первую версию — она появится здесь со статусом «На проверке».',
    version: (n: number) => `Версия ${n}`,
    uploadNew: 'Загрузить новую версию',
    preview: 'Предпросмотр',
    download: 'Скачать',
    downloadLabel: (n: number) => `Скачать версию ${n}`,
    points: (points: number) => `Оценка: ${points}`,
    sentTitle: 'Отчёт отправлен',
    sentText: (n: number | null) => `${n ? `Версия ${n} передана` : 'Отчёт передан'} преподавателю. Результат появится после проверки.`,
    pending: 'На проверке',
    uploaded: 'Файл загружен',
    nextStep: 'Следующий шаг — проверка преподавателем',
    toLabs: 'К лабораторным',
    lab: 'Лабораторная',
} as const;

const STATUS: Record<ReportStatus, { label: string; tone: string; note: string }> = {
    0: { label: 'Не отправлен', tone: 'muted', note: '' },
    1: { label: 'На проверке', tone: 'info', note: 'Отчёт передан преподавателю.' },
    2: { label: 'На проверке', tone: 'info', note: 'Преподаватель проверяет отчёт.' },
    3: { label: 'Нужны правки', tone: 'warning', note: 'Преподаватель попросил исправить отчёт.' },
    4: { label: 'Принят', tone: 'success', note: 'Отчёт принят.' },
};

const dateFormat = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit' });
const fileMeta = (name: string, size: number) => `${fileExtension(name).toUpperCase() || '—'} · ${formatFileSize(size)}`;

const FileIcon = () => (
    <svg width="28" height="28" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round"
        strokeLinejoin="round" aria-hidden="true">
        <path d="M14 3H7a2 2 0 00-2 2v14a2 2 0 002 2h10a2 2 0 002-2V8z" /><path d="M14 3v5h5" /><path d="M9 13h6M9 17h6" />
    </svg>
);

const CloudIcon = () => (
    <svg width="40" height="40" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round"
        strokeLinejoin="round" aria-hidden="true">
        <path d="M7 18a4.5 4.5 0 01-.6-8.96A6 6 0 0118 8.5a4 4 0 01-.5 9.5" /><path d="M12 12v8" /><path d="M9 15l3-3 3 3" />
    </svg>
);

function Tabs({ view, onViewChange }: { view: MobileReportView; onViewChange: (view: MobileReportView) => void }) {
    const tabs: { id: MobileReportView; label: string }[] = [{ id: 'upload', label: TEXT.newVersion }, { id: 'history', label: TEXT.history }];
    const move = (event: React.KeyboardEvent, index: number) => {
        if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return;
        event.preventDefault();
        const next = tabs[(index + (event.key === 'ArrowRight' ? 1 : tabs.length - 1)) % tabs.length];
        onViewChange(next.id);
        document.getElementById(`lab-rm-tab-${next.id}`)?.focus();
    };
    return (
        <div className="lab-rm-tabs" role="tablist" aria-label={TEXT.tabs}>
            {tabs.map((tab, index) => (
                <button key={tab.id} id={`lab-rm-tab-${tab.id}`} type="button" role="tab" className="lab-rm-tab"
                    aria-selected={view === tab.id} aria-controls={`lab-rm-panel-${tab.id}`} tabIndex={view === tab.id ? 0 : -1}
                    onClick={() => onViewChange(tab.id)} onKeyDown={event => move(event, index)}>
                    {tab.label}
                </button>
            ))}
        </div>
    );
}

/** Заголовок экрана «Отчёт отправлен» получает фокус: программа экранного доступа сразу сообщает об успехе. */
function SentHeading() {
    const heading = useRef<HTMLHeadingElement>(null);
    useEffect(() => heading.current?.focus(), []);
    return <h1 ref={heading} className="lab-rm-sent__title" id="lab-rm-sent-title" tabIndex={-1}>{TEXT.sentTitle}</h1>;
}

function Panel({ id, children }: { id: MobileReportView; children: ReactNode }) {
    return <div className="lab-rm-panel" role="tabpanel" id={`lab-rm-panel-${id}`} aria-labelledby={`lab-rm-tab-${id}`}>{children}</div>;
}

/**
 * Сдача отчёта на телефоне (CB-23, макеты 122, 125, 123, 126): вкладки «Новая версия / История версий»,
 * комментарий преподавателя, выбор файла с проверкой до отправки, прогресс, экран «Отчёт отправлен»
 * и история версий карточками с предпросмотром (ReportPreview, CB-16) и скачиванием.
 */
export default function LabReportMobile(props: Props) {
    const { labId, labTitle, titleLoading, view, onViewChange, versions, canUpload, revision, selectedFile, onFileSelect, accept,
        uploading, uploadProgress, onUpload, error, sent, onDownload, closedNote = null, onAsk } = props;
    // Срок истёк: почему нельзя отправить и что делать — на обеих вкладках, иначе на «Истории» это не видно
    const closedCard = closedNote ? (
        <div className="lab-rm-empty" role="status">
            <p>{closedNote}</p>
            {onAsk && <button type="button" className="m-btn m-btn--secondary" onClick={onAsk}>{TEXT.ask}</button>}
        </div>
    ) : null;
    const navigate = useNavigate();
    const input = useRef<HTMLInputElement>(null);
    const title = labTitle || TEXT.lab;
    const back = <MobileBackBar label={titleLoading ? TEXT.lab : title} onBack={() => navigate(`/labs/${labId}`)} />;
    const banner = <ErrorBanner className="lab-rm-error" error={error ? { message: error.message, traceId: error.traceId ?? null } : null}
        onRetry={error?.retry} retryLabel={error?.retryLabel} retrying={uploading} />;

    if (view === 'sent' && sent) {
        return (
            <div className="lab-rm">
                {back}
                <section className="lab-rm-sent" aria-labelledby="lab-rm-sent-title">
                    <span className="lab-rm-sent__icon" aria-hidden="true"><Icon name="checkCircle" size={36} /></span>
                    <SentHeading />
                    <p className="lab-rm-sent__text">{TEXT.sentText(sent.versionNumber)}</p>
                    <span className="lab-rm-badge lab-rm-badge--info">{TEXT.pending}</span>
                </section>
                <div className="lab-rm-card">
                    <p className="lab-rm-card__title">{title}</p>
                    <p className="lab-rm-file-name">{sent.fileName}</p>
                    <p className="lab-rm-muted">
                        {sent.versionNumber ? `${TEXT.version(sent.versionNumber)} · ` : ''}{fileMeta(sent.fileName, sent.size)}
                    </p>
                    <hr className="lab-rm-divider" />
                    <p className="lab-rm-success">{TEXT.uploaded}</p>
                    <p className="lab-rm-muted">{TEXT.nextStep}</p>
                </div>
                <button type="button" className="m-btn m-btn--secondary" onClick={() => onViewChange('history')}>{TEXT.history}</button>
                <MobileActionBar>
                    <button type="button" className="m-btn m-btn--primary" onClick={() => navigate('/labs')}>{TEXT.toLabs}</button>
                </MobileActionBar>
            </div>
        );
    }

    const tabView = view === 'sent' ? 'history' : view;

    return (
        <div className="lab-rm">
            {back}
            <header className="lab-rm-head">
                <h1 className="lab-rm-title">{TEXT.title}</h1>
                <p className="lab-rm-subtitle">{titleLoading ? <Skeleton width={180} height={18} /> : title}</p>
            </header>

            <Tabs view={tabView} onViewChange={onViewChange} />
            {banner}

            {tabView === 'upload' && (
                <Panel id="upload">
                    {revision && (
                        <div className="lab-rm-revision">
                            <p className="lab-rm-revision__title">{TEXT.revisionTitle(revision.versionNumber)}</p>
                            <p className="lab-rm-revision__label">{TEXT.teacherComment}</p>
                            <LinkifiedText as="p" className="lab-rm-revision__comment" text={revision.teacherComment || '—'} />
                            {!closedNote && <p className="lab-rm-revision__hint">{TEXT.revisionHint}</p>}
                        </div>
                    )}

                    {canUpload ? (
                        <>
                            <h2 className="lab-rm-h2">{TEXT.uploadTitle}</h2>
                            <input ref={input} className="lab-rm-input" type="file" accept={accept} tabIndex={-1} aria-hidden="true"
                                onChange={event => {
                                    const file = event.target.files?.[0];
                                    if (file) onFileSelect(file);
                                    event.target.value = '';
                                }} />
                            {selectedFile ? (
                                <div className="lab-rm-file">
                                    <span className="lab-rm-file__icon"><FileIcon /></span>
                                    <span className="lab-rm-file__text">
                                        <span className="lab-rm-file-name">{selectedFile.name}</span>
                                        <span className="lab-rm-muted">{fileMeta(selectedFile.name, selectedFile.size)}</span>
                                    </span>
                                </div>
                            ) : (
                                // Карточка выглядит как место для файла — по нажатию она и открывает выбор файла
                                <button type="button" className="lab-rm-drop" onClick={() => input.current?.click()} disabled={uploading}>
                                    <span className="lab-rm-drop__icon"><CloudIcon /></span>
                                    <span className="lab-rm-drop__title">{TEXT.addFile}</span>
                                    <span className="lab-rm-muted">{TEXT.limits}</span>
                                </button>
                            )}
                            <button type="button" className="m-btn m-btn--secondary" onClick={() => input.current?.click()} disabled={uploading}>
                                {selectedFile ? TEXT.replace : TEXT.choose}
                            </button>
                            {uploading && uploadProgress !== null && (
                                <progress className="lab-rm-progress" max={100} value={uploadProgress} aria-label={TEXT.progressLabel} />
                            )}
                            <p className="lab-rm-muted">{TEXT.afterSend}</p>
                            <MobileActionBar>
                                <button type="button" className="m-btn m-btn--primary" onClick={onUpload} disabled={!selectedFile || uploading}>
                                    {uploading ? TEXT.sending(uploadProgress) : TEXT.send}
                                </button>
                            </MobileActionBar>
                        </>
                    ) : (
                        closedCard ?? <p className="lab-rm-empty">{TEXT.uploadClosed}</p>
                    )}
                </Panel>
            )}

            {tabView === 'history' && (
                <Panel id="history">
                    {closedCard}
                    {versions.length === 0 ? (
                        <div className="lab-rm-empty">
                            <p className="lab-rm-card__title">{TEXT.historyEmpty}</p>
                            {canUpload && <p className="lab-rm-muted">{TEXT.historyEmptyHint}</p>}
                        </div>
                    ) : (
                        <>
                            <p className="lab-rm-muted">{TEXT.historyIntro(title)}</p>
                            <ol className="lab-rm-versions">
                                {versions.map(version => {
                                    const status = STATUS[version.status] ?? STATUS[0];
                                    return (
                                        <li key={version.versionId} className="lab-rm-card">
                                            <div className="lab-rm-version-head">
                                                <h2 className="lab-rm-card__title">{TEXT.version(version.versionNumber)}</h2>
                                                <span className={`lab-rm-badge lab-rm-badge--${status.tone}`}>{status.label}</span>
                                            </div>
                                            <p className="lab-rm-file-name lab-rm-file-name--muted">{version.originalFileName}</p>
                                            <LinkifiedText as="p" className="lab-rm-version-note" text={version.teacherComment || status.note} />
                                            <p className="lab-rm-muted">
                                                <time dateTime={version.createDateUtc}>{dateFormat.format(new Date(version.createDateUtc))}</time>
                                                {' · '}{formatFileSize(version.fileSizeBytes)}
                                                {version.points !== null && ` · ${TEXT.points(version.points)}`}
                                            </p>
                                            {version.fileDownloadUrl && (
                                                <div className="lab-rm-version-actions">
                                                    <ReportPreview url={version.fileDownloadUrl} filename={version.originalFileName}
                                                        label={TEXT.preview} className="m-btn m-btn--secondary" onDownload={() => onDownload(version)} />
                                                    <button type="button" className="m-btn m-btn--secondary" aria-label={TEXT.downloadLabel(version.versionNumber)}
                                                        onClick={() => onDownload(version)}>{TEXT.download}</button>
                                                </div>
                                            )}
                                        </li>
                                    );
                                })}
                            </ol>
                        </>
                    )}
                    {canUpload && (
                        <MobileActionBar>
                            <button type="button" className="m-btn m-btn--primary" onClick={() => onViewChange('upload')}>{TEXT.uploadNew}</button>
                        </MobileActionBar>
                    )}
                </Panel>
            )}
        </div>
    );
}
