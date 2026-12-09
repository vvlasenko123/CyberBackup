import LabDetailSkeleton from './LabDetailSkeleton';
import { lazy, Suspense, useState, useEffect } from 'react';
import { Link, useParams, useNavigate } from 'react-router-dom';
import { reviewPathOf } from '../../features/review/reviewApi';
import { labQuestionsPath } from '../../features/questions/labQuestions';
import axiosInstance from '../../utils/axiosInstance';
import { lockFromSeconds } from './flagAttempts';
import type { FlagAttempts, FlagLock } from './flagAttempts';
import './LabDetailPage.css';
import { useIsPhone } from '../../hooks/useIsPhone';
import { parseApiError } from '../../utils/apiError';
import StudentLabMobile from './StudentLabMobile';
import StudentLabDesktop from './StudentLabDesktop';
import HintConfirmDialog from './HintConfirmDialog';
import { HINT_CONFIRM_TEXT, LAB_MOBILE_TEXT } from './labDetailText';
import { serverNow } from '../../utils/serverClock';
import Icon from '../../components/Icon';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { MobileBackBar } from '../../components/MobileUi/MobileUi';
import '../../components/MobileUi/MobileUi.css';
import LabManualCard from '../../features/labManual/LabManualCard';
import { teacherManualUrl, type LabManual } from '../../features/labManual/labManual';
import { LinkifiedText } from '../../components/LinkifiedText/LinkifiedText';

type LabDifficulty = 1 | 2 | 3;

type StudentHint = {
    id: string;
    orderNumber: number;
    title: string | null;
    penaltyPoints: number;
    isOpened: boolean;
    text: string | null;
};

type StudentLabDetail = {
    id: string;
    title: string;
    shortDescription: string;
    description: string;
    narrative: string;
    goal: string;
    environmentUrl: string | null;
    credentials: string | null;
    difficulty: LabDifficulty;
    difficultyName: string;
    block: string;
    maxPoints: number;
    earnedPoints: number;
    hasFlag: boolean;
    flagAlreadySubmitted: boolean;
    /** 0 — общий флаг, 1 — персональный (CB-18) */
    flagMode?: 0 | 1;
    flagTemplate?: string | null;
    standKey?: string | null;
    reportStatus: number;
    allowReportUpload: boolean;
    canResubmitReport: boolean;
    deadlineAtUtc: string | null;
    hints: StudentHint[];
    report: { reportId: string; status: number; teacherComment?: string | null } | null;
    flagAttempts?: FlagAttempts | null;
    manual?: LabManual | null;
};

type TeacherHint = {
    id: string;
    orderNumber: number;
    title: string | null;
    penaltyPoints: number;
    text: string;
};

type TeacherLabDetail = {
    id: string;
    title: string;
    shortDescription: string;
    description: string;
    narrative: string;
    goal: string;
    environmentUrl: string | null;
    credentials: string | null;
    difficulty: LabDifficulty;
    block: string;
    maxPoints: number;
    hasFlag: boolean;
    isPublished: boolean;
    deadlineAtUtc: string | null;
    hints: TeacherHint[];
    flagMode?: number;
    /** CB-21: работа в архиве с этого момента и источник копии. */
    archivedAtUtc?: string | null;
    sourceLaboratoryId?: string | null;
    sourceLaboratoryTitle?: string | null;
    manual?: LabManual | null;
};

const CopyLabsDialog = lazy(() => import('../../features/labLifecycle/CopyLabsDialog'));
const LabActionDialog = lazy(() => import('../../features/labLifecycle/LabActionDialog'));

const TEACHER_TEXT = {
    copy: 'Скопировать в новый период',
    archive: 'В архив',
    restore: 'Вернуть из архива',
    edit: 'Редактировать',
    reports: 'Отчёты по работе',
    questions: 'Вопросы студентов по работе',
    copiedFrom: 'Скопировано из',
    archivedTitle: 'Работа в архиве',
    archivedBody: (date: string) => `С ${date} её не видят студенты и её нельзя назначить. Отчёты, оценки и ведомость сохранены. Чтобы изменить работу, верните её из архива.`,
    archivedNotice: 'Работа в архиве. Отчёты и оценки сохранены',
    restoredNotice: 'Работа возвращена из архива',
} as const;

const archiveDate = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', year: 'numeric' });

type OpenHintResponse = {
    hintId: string;
    orderNumber: number;
    text: string;
    penaltyPoints: number;
    totalPenaltyPoints: number;
    availablePoints: number;
};


const LabDetailPage = () => {
    const { labId } = useParams<{ labId: string }>();
    const navigate = useNavigate();
    const role = localStorage.getItem('user_role') || 'student';
    // Администратор работает с лабораторной как преподаватель: сервер пускает его в teacher/laboratories (CB-4, К-1)
    const isStaff = role === 'teacher' || role === 'admin';

    const [studentLab, setStudentLab] = useState<StudentLabDetail | null>(null);
    const [teacherLab, setTeacherLab] = useState<TeacherLabDetail | null>(null);
    const [hints, setHints] = useState<StudentHint[]>([]);
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState<string | null>(null);
    const [attempt, setAttempt] = useState(0);

    const [flagLock, setFlagLock] = useState<FlagLock | null>(null);

    const [openingHintId, setOpeningHintId] = useState<string | null>(null);
    // CB-23: платная подсказка открывается только после подтверждения; сбой открытия показываем, а не глотаем
    const [confirmHint, setConfirmHint] = useState<StudentHint | null>(null);
    const [hintError, setHintError] = useState<string | null>(null);
    const isPhone = useIsPhone();

    useEffect(() => {
        const fetchStudent = async () => {
            try {
                const res = await axiosInstance.get<StudentLabDetail>(`/public/api/v1/laboratories/${labId}`);
                const attempts = res.data.flagAttempts;
                setFlagLock(attempts?.isLocked ? lockFromSeconds(attempts.retryAfterSeconds) : null);
                setStudentLab(res.data);
                setHints(res.data.hints ?? []);
            } catch {
                setError('Не удалось загрузить лабораторную работу');
            } finally {
                setLoading(false);
            }
        };

        const fetchTeacher = async () => {
            try {
                const res = await axiosInstance.get<TeacherLabDetail>(`/public/api/v1/teacher/laboratories/${labId}`);
                setTeacherLab(res.data);
            } catch {
                setError('Не удалось загрузить лабораторную работу');
            } finally {
                setLoading(false);
            }
        };

        if (role === 'student') {
            fetchStudent();
        } else if (isStaff) {
            fetchTeacher();
        } else {
            setLoading(false);
        }
    }, [labId, role, attempt]);

    const handleOpenHint = async (hintId: string) => {
        if (openingHintId) return;
        setOpeningHintId(hintId);
        setHintError(null);
        try {
            const res = await axiosInstance.post<OpenHintResponse>(
                `/public/api/v1/laboratories/${labId}/hints/${hintId}/open`
            );
            setHints(prev => prev.map(h =>
                h.id === hintId ? { ...h, isOpened: true, text: res.data.text } : h
            ));
            setConfirmHint(null);
        } catch (err) {
            setHintError(parseApiError(err, { fallback: HINT_CONFIRM_TEXT.failed }).message);
            setConfirmHint(null);
        } finally {
            setOpeningHintId(null);
        }
    };

    /** Бесплатная подсказка открывается сразу, за платную сначала спрашиваем (разбор концепции С5). */
    const requestHint = (hint: StudentHint) => {
        if (hint.penaltyPoints > 0) setConfirmHint(hint);
        else void handleOpenHint(hint.id);
    };

    const hintDialog = confirmHint && (
        <HintConfirmDialog orderNumber={confirmHint.orderNumber} penaltyPoints={confirmHint.penaltyPoints}
            busy={openingHintId === confirmHint.id}
            onConfirm={() => void handleOpenHint(confirmHint.id)}
            onCancel={() => setConfirmHint(null)} />
    );

    const handleFlagAccepted = (earnedPoints: number) => {
        setStudentLab(prev => prev ? { ...prev, flagAlreadySubmitted: true, earnedPoints } : prev);
    };

    if (loading) return <LabDetailSkeleton />;
    // Не тупик: повторить загрузку или вернуться к списку (на телефоне шапки и нижнего меню на этом экране нет)
    if (error) return (
        <div className="lab-detail-page lab-detail-error-screen">
            {isPhone
                ? <MobileBackBar label={LAB_MOBILE_TEXT.back} onBack={() => navigate('/labs')} />
                : <nav className="lab-detail-breadcrumb" aria-label="Навигация">
                    <button className="lab-detail-breadcrumb-link" onClick={() => navigate('/labs')}>Лабораторные</button>
                </nav>}
            <ErrorBanner error={error} onRetry={() => { setError(null); setLoading(true); setAttempt(value => value + 1); }} />
        </div>
    );

    if (isStaff && teacherLab) {
        return <TeacherView key={teacherLab.id} lab={teacherLab} onBack={() => navigate('/labs')} onEdit={() => navigate(`/labs/${labId}/edit`)}
            onOpen={id => navigate(`/labs/${id}`)}
            onArchiveChange={archivedAtUtc => setTeacherLab(prev => prev ? { ...prev, archivedAtUtc } : prev)} />;
    }

    if (role === 'student' && studentLab && isPhone) {
        return <>
            <StudentLabMobile lab={studentLab} hints={hints} flagLock={flagLock} openingHintId={openingHintId}
                hintError={hintError} onRequestHint={requestHint} onFlagAccepted={handleFlagAccepted} />
            {hintDialog}
        </>;
    }

    if (role === 'student' && studentLab) {
        return <>
            <StudentLabDesktop lab={studentLab} hints={hints} flagLock={flagLock} openingHintId={openingHintId}
                hintError={hintError} onRequestHint={requestHint} onFlagAccepted={handleFlagAccepted} />
            {hintDialog}
        </>;
    }

    return null;
};

type TeacherViewProps = {
    lab: TeacherLabDetail;
    onBack: () => void;
    onEdit: () => void;
    onOpen: (laboratoryId: string) => void;
    onArchiveChange: (archivedAtUtc: string | null) => void;
};

const TeacherView = ({ lab, onBack, onEdit, onOpen, onArchiveChange }: TeacherViewProps) => {
    const [dialog, setDialog] = useState<'copy' | 'archive' | 'unarchive' | null>(null);
    const [notice, setNotice] = useState<string | null>(null);
    const archived = Boolean(lab.archivedAtUtc);

    return (
    <div className="lab-detail-page">
        <div className="lab-detail-breadcrumb">
            <button className="lab-detail-breadcrumb-link" onClick={onBack}>
                Лабораторные
            </button>
            <span className="lab-detail-breadcrumb-sep">/</span>
            <span className="lab-detail-breadcrumb-current">{lab.title}</span>
        </div>

        {notice && <p className="lab-detail-lifecycle-notice" role="status">{notice}</p>}

        {archived && lab.archivedAtUtc && (
            <section className="lab-detail-archived" aria-labelledby="lab-detail-archived-title">
                <h2 id="lab-detail-archived-title" className="lab-detail-archived-title">{TEACHER_TEXT.archivedTitle}</h2>
                <p className="lab-detail-archived-text">{TEACHER_TEXT.archivedBody(archiveDate.format(new Date(lab.archivedAtUtc)))}</p>
            </section>
        )}

        {lab.sourceLaboratoryId && lab.sourceLaboratoryTitle && (
            <p className="lab-detail-source">
                {TEACHER_TEXT.copiedFrom}{' '}
                <button type="button" className="lab-detail-source-link" onClick={() => onOpen(lab.sourceLaboratoryId!)}>
                    «{lab.sourceLaboratoryTitle}»
                </button>
            </p>
        )}

        <div className="lab-detail-content">
            <div className="lab-detail-main">
                {lab.narrative && (
                    <div className="lab-detail-narrative">
                        <div className="lab-detail-narrative-header">
                            <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="#60A5FA" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
                                <path d="M4 19.5A2.5 2.5 0 016.5 17H20" />
                                <path d="M6.5 2H20v20H6.5A2.5 2.5 0 014 19.5v-15A2.5 2.5 0 016.5 2z" />
                            </svg>
                            <span className="lab-detail-narrative-label">НАРРАТИВ</span>
                        </div>
                        <p className="lab-detail-narrative-text">{lab.narrative}</p>
                    </div>
                )}

                {lab.description && (
                    <div className="lab-detail-card">
                        <h3 className="lab-detail-card-title">Описание</h3>
                        <LinkifiedText as="p" className="lab-detail-task-description" text={lab.description} />
                    </div>
                )}

                {(lab.goal || lab.environmentUrl || lab.credentials) && (
                    <div className="lab-detail-card">
                        <h3 className="lab-detail-card-title">Задание</h3>
                        {lab.goal && <LinkifiedText as="p" className="lab-detail-task-description" text={lab.goal} />}
                        {lab.environmentUrl && (
                            <div className="lab-detail-task-row">
                                <span className="lab-detail-task-label">{LAB_MOBILE_TEXT.standUrl}:</span>
                                <a href={lab.environmentUrl} title={lab.environmentUrl} target="_blank" rel="noopener noreferrer" className="lab-detail-task-link">
                                    {lab.environmentUrl}
                                </a>
                            </div>
                        )}
                        {lab.credentials && (
                            <div className="lab-detail-task-row">
                                <span className="lab-detail-task-label">{LAB_MOBILE_TEXT.credentials}:</span>
                                <span className="lab-detail-task-creds">{lab.credentials}</span>
                            </div>
                        )}
                    </div>
                )}

                {lab.manual && <LabManualCard manual={lab.manual} url={teacherManualUrl(lab.id)} className="lab-detail-card"
                    titleClassName="lab-detail-card-title" />}

                {lab.hints.length > 0 && (
                    <div className="lab-detail-card">
                        <h3 className="lab-detail-card-title">Подсказки</h3>
                        <div className="lab-detail-hints">
                            {lab.hints
                                .sort((a, b) => a.orderNumber - b.orderNumber)
                                .map(hint => (
                                    <div key={hint.id} className="lab-detail-hint-row">
                                        <div className="lab-detail-teacher-hint">
                                            {hint.title && <strong>{hint.title}: </strong>}
                                            {hint.text}
                                            {hint.penaltyPoints > 0 && (
                                                <div className="lab-detail-teacher-hint-meta">
                                                    Штраф: {LAB_MOBILE_TEXT.points(hint.penaltyPoints)}
                                                </div>
                                            )}
                                        </div>
                                    </div>
                                ))}
                        </div>
                    </div>
                )}
            </div>

            <div className="lab-detail-sidebar">
                <div className="lab-detail-sidebar-card">
                    <h4 className="lab-detail-sidebar-title">Информация</h4>
                    <div className="lab-detail-info-row">
                        <span className="lab-detail-info-label">Статус</span>
                        <span className={`lab-detail-publish-badge lab-detail-publish-badge--${lab.isPublished ? 'published' : 'draft'}`}>
                            {lab.isPublished ? 'Опубликована' : 'Черновик'}
                        </span>
                    </div>
                    <div className="lab-detail-info-row">
                        <span className="lab-detail-info-label">Баллов</span>
                        <span className="lab-detail-info-value">{LAB_MOBILE_TEXT.points(lab.maxPoints)}</span>
                    </div>
                    <div className="lab-detail-info-row">
                        <span className="lab-detail-info-label">Блок</span>
                        <span className="lab-detail-info-value">{lab.block}</span>
                    </div>
                    <div className="lab-detail-info-row">
                        <span className="lab-detail-info-label">Флаг</span>
                        <span className="lab-detail-info-value">{lab.hasFlag ? 'Есть' : 'Нет'}</span>
                    </div>
                    {lab.deadlineAtUtc && (
                        <div className="lab-detail-info-row">
                            <span className="lab-detail-info-label">Дедлайн</span>
                            <span className="lab-detail-info-value" style={{
                                color: new Date(lab.deadlineAtUtc) < serverNow() ? '#ef4444' : 'inherit'
                            }}>
                                {new Date(lab.deadlineAtUtc).toLocaleString('ru-RU', {
                                    day: '2-digit', month: '2-digit', year: 'numeric',
                                    hour: '2-digit', minute: '2-digit'
                                })}
                            </span>
                        </div>
                    )}
                    <div className="lab-detail-teacher-actions">
                        <button
                            className="lab-detail-btn-primary"
                            onClick={onEdit}
                            disabled={archived}
                            aria-describedby={archived ? 'lab-detail-archived-title' : undefined}
                        >
                            <Icon name="edit" size={15} /> {TEACHER_TEXT.edit}
                        </button>
                        <Link className="lab-detail-btn-outline lab-detail-btn-link" to={reviewPathOf({ tab: 'all', sort: 'oldest', group: '', lab: lab.id, q: '' })}>
                            {TEACHER_TEXT.reports}
                        </Link>
                        <Link className="lab-detail-btn-outline lab-detail-btn-link" to={labQuestionsPath(lab.id)} state={{ labTitle: lab.title }}>
                            {TEACHER_TEXT.questions}
                        </Link>
                        <button type="button" className="lab-detail-btn-outline" onClick={() => setDialog('copy')}>
                            {TEACHER_TEXT.copy}
                        </button>
                        <button type="button" className="lab-detail-btn-ghost" onClick={() => setDialog(archived ? 'unarchive' : 'archive')}>
                            {archived ? TEACHER_TEXT.restore : TEACHER_TEXT.archive}
                        </button>
                    </div>
                </div>
            </div>
        </div>

        <Suspense fallback={null}>
            {dialog === 'copy' && (
                <CopyLabsDialog
                    sources={[{ id: lab.id, title: lab.title, deadlineAtUtc: lab.deadlineAtUtc, hasFlag: lab.hasFlag, flagMode: lab.flagMode }]}
                    onClose={() => setDialog(null)} onCopied={() => undefined}
                    onOpenCopy={id => { setDialog(null); onOpen(id); }} />
            )}
            {(dialog === 'archive' || dialog === 'unarchive') && (
                <LabActionDialog action={dialog} lab={lab} onClose={() => setDialog(null)}
                    onDone={outcome => {
                        setDialog(null);
                        const nowArchived = outcome === 'archived';
                        onArchiveChange(nowArchived ? new Date().toISOString() : null);
                        setNotice(nowArchived ? TEACHER_TEXT.archivedNotice : TEACHER_TEXT.restoredNotice);
                    }} />
            )}
        </Suspense>
    </div>
    );
};

export default LabDetailPage;
