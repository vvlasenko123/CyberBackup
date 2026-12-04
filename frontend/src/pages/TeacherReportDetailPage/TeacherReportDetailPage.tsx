import { ReportPreview, ViewerFallback } from '../../components/ReportPreview/ReportPreview';
import TeacherReportSkeleton from './TeacherReportSkeleton';
import { lazy, Suspense, useEffect, useRef, useState } from 'react';
import { useParams, useNavigate, useLocation, useSearchParams } from 'react-router-dom';
import axiosInstance from '../../utils/axiosInstance';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import { ForeignFlagAttemptList } from '../../components/LaboratoryFlagSettings/ForeignFlagAttempts';
import type { ForeignFlagAttempt } from '../../components/LaboratoryFlagSettings/flagSettings';
import '../../components/LaboratoryFlagSettings/LaboratoryFlagSettings.css';
import { downloadProtectedFile, formatFileSize } from '../../utils/files';
import { nextInQueue, readQueueState, REVIEW_LIST_PATH, type ReviewQueueState } from './reviewQueue';
import { ReviewSummary } from './ReviewSummary';
import './TeacherReportDetailPage.css';

// Просмотрщик и docx-preview — отдельные чанки, грузятся только на этом экране
const ReportViewer = lazy(() => import('../../components/ReportPreview/ReportViewer'));

const REVIEW_TEXT = {
    loadFailed: 'Не удалось загрузить отчёт',
    notFound: 'Отчёт не найден или у вас нет к нему доступа',
    backToList: 'К очереди проверки',
    breadcrumbList: 'Проверка',
    saveFailed: 'Не удалось сохранить проверку. Попробуйте ещё раз.',
    downloadFailed: 'Не удалось скачать файл. Попробуйте ещё раз.',
    retrySave: 'Повторить сохранение',
    saved: 'Проверка сохранена',
    pointsRequired: 'Укажите баллы для принятия отчёта',
    pointsRange: 'Баллы должны быть от 0 до максимума за лабораторную',
    fileSection: 'Файл отчёта',
    historySection: 'История версий',
    reviewSection: 'Проверка',
    noVersions: 'Студент ещё не загрузил файл отчёта',
    latest: 'последняя',
    version: (n: number) => `Версия ${n}`,
    uploaded: 'Загружено',
    checked: 'Проверено',
    comment: 'Комментарий',
    fullscreen: 'На весь экран',
    download: 'Скачать',
    next: 'Следующая работа',
    nextLoading: 'Ищем следующую…',
    queueEnd: 'Это последняя работа в очереди',
    nextFailed: 'Не удалось открыть следующую работу. Попробуйте ещё раз.',
    decision: 'Решение',
    accept: 'Принять',
    revise: 'Нужны правки',
    points: 'Баллы',
    commentPlaceholder: 'Что получилось и что поправить — студент увидит этот текст',
    allowResubmit: 'Разрешить повторную загрузку',
    submitAccept: 'Принять отчёт',
    submitRevise: 'Запросить правки',
    saving: 'Сохранение...',
} as const;

/** Коды проверки, которые относятся к конкретному полю формы. */
const REVIEW_FIELD_BY_CODE: Record<string, 'points' | 'comment'> = {
    'laboratory_review.points_required': 'points',
    'laboratory_review.points_out_of_range': 'points',
    'laboratory_review.comment_required': 'comment',
    'laboratory_review.comment_too_long': 'comment',
};

const FOREIGN_FLAG_TEXT = {
    title: 'Сдан чужой флаг',
    hint: 'Студент прислал персональный флаг другого студента этой работы. Попытки отклонены и не принесли баллов.',
} as const;

type ReportStatus = 0 | 1 | 2 | 3 | 4;

type ReportVersion = {
    versionId: string;
    versionNumber: number;
    originalFileName: string;
    fileSizeBytes: number;
    contentType: string | null;
    status: ReportStatus;
    points: number | null;
    teacherComment: string | null;
    createDateUtc: string;
    checkedByTeacherFullName: string | null;
    checkedDateUtc: string | null;
    fileDownloadUrl: string | null;
};

type ReportDetail = {
    reportId: string;
    laboratory: { id: string; title: string; maxPoints: number };
    student: { id: string; fullName: string; groupName: string | null };
    status: ReportStatus;
    points: number | null;
    teacherComment: string | null;
    allowResubmit: boolean;
    versions: ReportVersion[];
    /** CB-18: последние попытки сдать чужой персональный флаг по этой работе */
    foreignFlagAttempts?: ForeignFlagAttempt[];
};

type QueueItem = { reportId: string; status: ReportStatus; lastSubmitDateUtc: string };

const STATUS_META: Record<ReportStatus, { label: string; className: string }> = {
    0: { label: 'Не отправлен', className: 'trp-status--notsubmitted' },
    1: { label: 'На проверке',  className: 'trp-status--submitted' },
    2: { label: 'На проверке',  className: 'trp-status--underreview' },
    3: { label: 'Нужны правки', className: 'trp-status--revision' },
    4: { label: 'Принята',      className: 'trp-status--accepted' },
};

const dateFormat = new Intl.DateTimeFormat('ru-RU', {
    day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit',
});
const formatDate = (iso: string) => {
    const date = new Date(iso);
    return Number.isNaN(date.getTime()) ? '—' : dateFormat.format(date);
};

const fileUrlOf = (reportId: string, version: ReportVersion) =>
    version.fileDownloadUrl ?? `/public/api/v1/teacher/reports/${reportId}/versions/${version.versionId}/file`;

const byNewest = (a: ReportVersion, b: ReportVersion) => b.versionNumber - a.versionNumber;

/** Самый давно ждущий отчёт, кроме текущего, — если экран открыт без очереди (по ссылке). Порядок и фильтр — на сервере. */
async function findNextPending(currentId: string): Promise<string | null> {
    const response = await axiosInstance.get<{ items: QueueItem[] }>('/public/api/v1/teacher/reports', {
        params: { pending: true, sort: 'oldest', page: 1, pageSize: 2 },
    });
    return response.data.items.find(item => item.reportId !== currentId)?.reportId ?? null;
}

function TeacherReportReview({ reportId }: { reportId: string }) {
    const navigate = useNavigate();
    const location = useLocation();
    const queueState = readQueueState(location.state);
    const backTo = queueState?.from ?? REVIEW_LIST_PATH;
    const [searchParams, setSearchParams] = useSearchParams();

    const [report, setReport] = useState<ReportDetail | null>(null);
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState<string | null>(null);
    const [errorInfo, setErrorInfo] = useState<ApiErrorInfo | null>(null);
    const [loadError, setLoadError] = useState<ApiErrorInfo | null>(null);
    const [downloadError, setDownloadError] = useState<ApiErrorInfo | null>(null);
    const [fieldErrors, setFieldErrors] = useState<{ points?: string; comment?: string }>({});

    const [reviewStatus, setReviewStatus] = useState<'3' | '4'>('4');
    const [reviewPoints, setReviewPoints] = useState<string>('');
    const [reviewComment, setReviewComment] = useState('');
    const [allowResubmit, setAllowResubmit] = useState(false);
    const [submitting, setSubmitting] = useState(false);
    const [reviewSuccess, setReviewSuccess] = useState(false);
    const [nextState, setNextState] = useState<'idle' | 'loading' | 'end' | 'failed'>('idle');
    const loadController = useRef<AbortController | null>(null);

    const fetchReport = async () => {
        loadController.current?.abort();
        const controller = new AbortController();
        loadController.current = controller;
        try {
            const res = await axiosInstance.get<ReportDetail>(`/public/api/v1/teacher/reports/${reportId}`, { signal: controller.signal });
            setReport(res.data);
            if (res.data.teacherComment) setReviewComment(res.data.teacherComment);
            if (res.data.points !== null) setReviewPoints(String(res.data.points));
            setLoadError(null);
        } catch (err) {
            const info = parseApiError(err, { fallback: REVIEW_TEXT.loadFailed });
            if (info.isCancelled) return;
            setLoadError(info);
        } finally {
            if (!controller.signal.aborted) setLoading(false);
        }
    };

    const retryLoad = () => {
        setLoading(true);
        void fetchReport();
    };

    useEffect(() => {
        void fetchReport();
        return () => loadController.current?.abort();
    // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [reportId]);

    const handleReview = async () => {
        if (submitting) return;
        setErrorInfo(null);
        setFieldErrors({});
        if (reviewStatus === '4' && reviewPoints === '') {
            setError(REVIEW_TEXT.pointsRequired);
            return;
        }
        if (reviewStatus === '4' && (!Number.isFinite(Number(reviewPoints)) || Number(reviewPoints) < 0 || Number(reviewPoints) > (report?.laboratory.maxPoints ?? 0))) {
            setError(REVIEW_TEXT.pointsRange);
            return;
        }
        setSubmitting(true);
        setError(null);
        try {
            await axiosInstance.post(`/public/api/v1/teacher/reports/${reportId}/review`, {
                status: Number(reviewStatus),
                points: reviewStatus === '4' && reviewPoints !== '' ? Number(reviewPoints) : null,
                comment: reviewComment.trim() || null,
                allowResubmit,
            });
            setReviewSuccess(true);
            await fetchReport();
        } catch (err) {
            const info = parseApiError(err, { fallback: REVIEW_TEXT.saveFailed });
            const field = REVIEW_FIELD_BY_CODE[info.code];
            if (field) {
                setFieldErrors({ [field]: info.message });
            } else {
                setErrorInfo(info);
                setError(info.message);
            }
            // Отчёт уже проверен в другой вкладке — показываем актуальное состояние
            if (info.status === 409) await fetchReport();
        } finally {
            setSubmitting(false);
        }
    };

    const handleDownload = async (version: ReportVersion) => {
        setDownloadError(null);
        try {
            await downloadProtectedFile(fileUrlOf(reportId, version), version.originalFileName || 'report');
        } catch (err) {
            setDownloadError(parseApiError(err, { fallback: REVIEW_TEXT.downloadFailed }));
        }
    };

    const queueNext = queueState ? nextInQueue(queueState.queue, reportId) : null;
    const goNext = async () => {
        if (nextState === 'loading') return;
        if (queueState) {
            if (queueNext) navigate(`/teacher/reports/${queueNext}`, { state: queueState satisfies ReviewQueueState });
            return;
        }
        setNextState('loading');
        try {
            const next = await findNextPending(reportId);
            if (next) navigate(`/teacher/reports/${next}`);
            else setNextState('end');
        } catch {
            setNextState('failed');
        }
    };
    const queueEnded = (queueState !== null && queueNext === null) || nextState === 'end';
    const nextButton = <button type="button" className="trp-next-btn" onClick={() => void goNext()}
        disabled={queueEnded || nextState === 'loading'} title={queueEnded ? REVIEW_TEXT.queueEnd : undefined}>
        {nextState === 'loading' ? REVIEW_TEXT.nextLoading : REVIEW_TEXT.next}
        <span aria-hidden="true">→</span>
    </button>;

    if (loading) return <TeacherReportSkeleton />;
    if (!report) {
        const missing = !loadError || loadError.status === 404 || loadError.status === 403;
        return (
            <div className="trp-page">
                {missing ? (
                    <div className="trp-loading trp-missing" role="alert">
                        <p>{REVIEW_TEXT.notFound}</p>
                        <button type="button" className="trp-breadcrumb-link" onClick={() => navigate(backTo)}>
                            {REVIEW_TEXT.backToList}
                        </button>
                    </div>
                ) : (
                    <ErrorBanner error={loadError} onRetry={retryLoad} />
                )}
            </div>
        );
    }

    const versions = report.versions.slice().sort(byNewest);
    const latestVersion = versions[0];
    const selectedVersion = versions.find(version => version.versionId === searchParams.get('version')) ?? latestVersion;
    const selectVersion = (version: ReportVersion) => {
        const next = new URLSearchParams(searchParams);
        if (version.versionId === latestVersion?.versionId) next.delete('version'); else next.set('version', version.versionId);
        setSearchParams(next, { replace: true, state: location.state });
    };

    const currentMeta = STATUS_META[report.status];
    const maxPts = report.laboratory.maxPoints;
    // m16: проверенный отчёт (принят или возвращён) — режим «Итог»; новая версия снова откроет форму
    const finalStatus = report.status === 3 || report.status === 4 ? report.status : null;

    return (
        <div className="trp-page">
            <nav className="trp-breadcrumb" aria-label="Навигация">
                <button type="button" className="trp-breadcrumb-link" onClick={() => navigate(backTo)}>
                    {REVIEW_TEXT.breadcrumbList}
                </button>
                <span className="trp-breadcrumb-sep" aria-hidden="true">/</span>
                <span className="trp-breadcrumb-current" aria-current="page">{report.student.fullName}</span>
            </nav>

            <div className="trp-header">
                <div className="trp-header-info">
                    <h2 className="trp-title">{report.laboratory.title}</h2>
                    <div className="trp-student-row">
                        <span className="trp-student-name">{report.student.fullName}</span>
                        {report.student.groupName && (
                            <span className="trp-student-group">{report.student.groupName}</span>
                        )}
                        <span className={`trp-status-badge ${currentMeta.className}`}>
                            {currentMeta.label}
                        </span>
                    </div>
                </div>
                <div className="trp-header-side">
                    {report.points !== null && finalStatus === null && (
                        <div className="trp-points-display" aria-label={`Баллы: ${report.points} из ${maxPts}`}>
                            <span className="trp-points-value">{report.points}</span>
                            <span className="trp-points-max">/ {maxPts}</span>
                        </div>
                    )}
                    {finalStatus === null && nextButton}
                </div>
            </div>
            {nextState === 'failed' && <ErrorBanner error={REVIEW_TEXT.nextFailed} onRetry={() => void goNext()} />}

            {report.foreignFlagAttempts && report.foreignFlagAttempts.length > 0 && (
                <section className="trp-foreign-flag lab-flag-settings" aria-labelledby="trp-foreign-flag-title">
                    <h3 className="trp-foreign-flag-title" id="trp-foreign-flag-title">
                        {FOREIGN_FLAG_TEXT.title}
                        <span className="lab-flag-badge">{report.foreignFlagAttempts.length}</span>
                    </h3>
                    <p className="lab-flag-hint">{FOREIGN_FLAG_TEXT.hint}</p>
                    <ForeignFlagAttemptList items={report.foreignFlagAttempts} />
                </section>
            )}

            <div className="trp-layout">
                <div className="trp-main">
                    <section className="trp-viewer-card" aria-labelledby="trp-file-title">
                        {selectedVersion ? <>
                            <div className="trp-viewer-toolbar">
                                <div className="trp-viewer-meta">
                                    <h3 id="trp-file-title" className="trp-viewer-title">
                                        {REVIEW_TEXT.version(selectedVersion.versionNumber)}
                                        {selectedVersion.versionId === latestVersion?.versionId && <span className="trp-version-latest-tag">{REVIEW_TEXT.latest}</span>}
                                    </h3>
                                    <p className="trp-viewer-file">
                                        <span className="trp-version-filename">{selectedVersion.originalFileName}</span>
                                        <span className="trp-version-size">{formatFileSize(selectedVersion.fileSizeBytes)}</span>
                                    </p>
                                </div>
                                <div className="trp-viewer-actions">
                                    <ReportPreview url={fileUrlOf(reportId, selectedVersion)} filename={selectedVersion.originalFileName}
                                        label={REVIEW_TEXT.fullscreen} onDownload={() => void handleDownload(selectedVersion)} />
                                    <button type="button" className="trp-download-btn" onClick={() => void handleDownload(selectedVersion)}>
                                        {REVIEW_TEXT.download}
                                    </button>
                                </div>
                            </div>
                            {downloadError && <ErrorBanner className="trp-download-error" error={downloadError}
                                onRetry={() => void handleDownload(selectedVersion)} />}
                            <Suspense fallback={<div className="report-viewer report-viewer--inline"><div className="report-preview-content"><ViewerFallback /></div></div>}>
                                <ReportViewer url={fileUrlOf(reportId, selectedVersion)} filename={selectedVersion.originalFileName}
                                    layout="inline" onDownload={() => void handleDownload(selectedVersion)} />
                            </Suspense>
                        </> : <>
                            <h3 id="trp-file-title" className="trp-section-title">{REVIEW_TEXT.fileSection}</h3>
                            <div className="trp-empty">{REVIEW_TEXT.noVersions}</div>
                        </>}
                    </section>

                    {versions.length > 0 && <section className="trp-versions" aria-labelledby="trp-history-title">
                        <h3 id="trp-history-title" className="trp-section-title">{REVIEW_TEXT.historySection}</h3>
                        <ol className="trp-versions-list">
                            {versions.map(version => {
                                const vm = STATUS_META[version.status];
                                const isLatest = latestVersion?.versionId === version.versionId;
                                const selected = selectedVersion?.versionId === version.versionId;
                                return (
                                    <li key={version.versionId}>
                                        <button type="button" aria-pressed={selected}
                                            className={`trp-version-card${selected ? ' trp-version-card--selected' : ''}`}
                                            onClick={() => selectVersion(version)}>
                                            <span className="trp-version-header">
                                                <span className="trp-version-num">
                                                    v{version.versionNumber}
                                                    {isLatest && <span className="trp-version-latest-tag">{REVIEW_TEXT.latest}</span>}
                                                </span>
                                                <span className={`trp-status-badge ${vm.className}`}>{vm.label}</span>
                                            </span>
                                            <span className="trp-version-meta">
                                                <span className="trp-version-filename">{version.originalFileName}</span>
                                                <span className="trp-version-size">{formatFileSize(version.fileSizeBytes)}</span>
                                            </span>
                                            <span className="trp-version-date">
                                                {REVIEW_TEXT.uploaded}: {formatDate(version.createDateUtc)}
                                            </span>
                                            {version.checkedByTeacherFullName && version.checkedDateUtc && (
                                                <span className="trp-version-checked">
                                                    {REVIEW_TEXT.checked}: {version.checkedByTeacherFullName} · {formatDate(version.checkedDateUtc)}
                                                </span>
                                            )}
                                            {version.teacherComment && (
                                                <span className="trp-version-comment">
                                                    <span className="trp-version-comment-label">{REVIEW_TEXT.comment}:</span>
                                                    <span className="trp-version-comment-text">{version.teacherComment}</span>
                                                </span>
                                            )}
                                        </button>
                                    </li>
                                );
                            })}
                        </ol>
                    </section>}
                </div>

                {finalStatus !== null ? (
                <aside className="trp-review" aria-label={REVIEW_TEXT.reviewSection}>
                    {reviewSuccess && <div className="trp-review-success" role="status">{REVIEW_TEXT.saved}</div>}
                    <ReviewSummary status={finalStatus} points={report.points} maxPoints={maxPts}
                        comment={report.teacherComment} allowResubmit={report.allowResubmit} versions={versions}
                        nextButton={nextButton} onBackToQueue={() => navigate(backTo)} />
                </aside>
                ) : (
                <aside className="trp-review" aria-labelledby="trp-review-title">
                    <h3 id="trp-review-title" className="trp-section-title">{REVIEW_TEXT.reviewSection}</h3>
                    <form className="trp-review-card" noValidate onSubmit={event => { event.preventDefault(); void handleReview(); }}>
                        {reviewSuccess && (
                            <div className="trp-review-success" role="status">{REVIEW_TEXT.saved}</div>
                        )}

                        <fieldset className="trp-review-field trp-review-fieldset">
                            <legend className="trp-review-label">{REVIEW_TEXT.decision}</legend>
                            <div className="trp-review-radios">
                                <label className={`trp-review-radio ${reviewStatus === '4' ? 'trp-review-radio--active' : ''}`}>
                                    <input
                                        type="radio"
                                        name="reviewStatus"
                                        value="4"
                                        checked={reviewStatus === '4'}
                                        onChange={() => { setReviewStatus('4'); setAllowResubmit(false); }}
                                    />
                                    {REVIEW_TEXT.accept}
                                </label>
                                <label className={`trp-review-radio trp-review-radio--revision ${reviewStatus === '3' ? 'trp-review-radio--active-revision' : ''}`}>
                                    <input
                                        type="radio"
                                        name="reviewStatus"
                                        value="3"
                                        checked={reviewStatus === '3'}
                                        onChange={() => setReviewStatus('3')}
                                    />
                                    {REVIEW_TEXT.revise}
                                </label>
                            </div>
                        </fieldset>

                        {reviewStatus === '4' && (
                            <div className="trp-review-field">
                                <label className="trp-review-label" htmlFor="trp-review-points">
                                    {REVIEW_TEXT.points} <span className="trp-review-label--muted">(макс. {maxPts})</span>
                                </label>
                                <input
                                    id="trp-review-points"
                                    aria-invalid={fieldErrors.points ? true : undefined}
                                    aria-describedby={fieldErrors.points ? 'trp-review-points-error' : undefined}
                                    className="trp-review-input"
                                    type="number"
                                    inputMode="numeric"
                                    min={0}
                                    max={maxPts}
                                    placeholder={`0 – ${maxPts}`}
                                    value={reviewPoints}
                                    onChange={e => setReviewPoints(e.target.value)}
                                />
                                {fieldErrors.points && (
                                    <div className="trp-review-field-error" id="trp-review-points-error">{fieldErrors.points}</div>
                                )}
                            </div>
                        )}

                        <div className="trp-review-field">
                            <label className="trp-review-label" htmlFor="trp-review-comment">{REVIEW_TEXT.comment}</label>
                            <textarea
                                id="trp-review-comment"
                                aria-invalid={fieldErrors.comment ? true : undefined}
                                aria-describedby={fieldErrors.comment ? 'trp-review-comment-error' : undefined}
                                className="trp-review-textarea"
                                rows={4}
                                placeholder={REVIEW_TEXT.commentPlaceholder}
                                value={reviewComment}
                                onChange={e => setReviewComment(e.target.value)}
                            />
                            {fieldErrors.comment && (
                                <div className="trp-review-field-error" id="trp-review-comment-error">{fieldErrors.comment}</div>
                            )}
                        </div>

                        {reviewStatus === '3' && (
                            <label className="trp-review-checkbox-row">
                                <input
                                    type="checkbox"
                                    checked={allowResubmit}
                                    onChange={e => setAllowResubmit(e.target.checked)}
                                />
                                <span>{REVIEW_TEXT.allowResubmit}</span>
                            </label>
                        )}

                        {error && errorInfo ? (
                            <ErrorBanner
                                error={errorInfo}
                                onRetry={errorInfo.retryable ? () => { void handleReview(); } : undefined}
                                retryLabel={REVIEW_TEXT.retrySave}
                                retrying={submitting}
                            />
                        ) : error && <div className="trp-review-error" role="alert">{error}</div>}

                        <button
                            type="submit"
                            className={`trp-review-submit ${reviewStatus === '3' ? 'trp-review-submit--revision' : ''}`}
                            disabled={submitting}
                        >
                            {submitting ? REVIEW_TEXT.saving : reviewStatus === '4' ? REVIEW_TEXT.submitAccept : REVIEW_TEXT.submitRevise}
                        </button>
                        {reviewSuccess && !queueEnded && <div className="trp-review-next">{nextButton}</div>}
                    </form>
                </aside>
                )}
            </div>
        </div>
    );
}

/** Экран проверки: файл выбранной версии, студент и работа, история версий, комментарий и итог — на одном экране. */
const TeacherReportDetailPage = () => {
    const { reportId = '' } = useParams<{ reportId: string }>();
    // Переход к следующей работе сбрасывает форму и просмотр — состояние не переносится между отчётами
    return <TeacherReportReview key={reportId} reportId={reportId} />;
};

export default TeacherReportDetailPage;
