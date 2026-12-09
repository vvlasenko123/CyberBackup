import { useState, useEffect } from 'react';
import { Link, useLocation, useNavigate, useSearchParams } from 'react-router-dom';
import { LAB_QUESTIONS_PARAM, type LabQuestionsState } from '../../features/questions/labQuestions';
import axiosInstance from '../../utils/axiosInstance';
import { Icon } from '../../components/Icon';
import CustomSelect from '../../components/CustomSelect/CustomSelect';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import { QuestionCardsSkeleton } from './QuestionsSkeleton';
import { QUESTION_SKELETON_ROWS, QUESTIONS_TEXT } from './questionsText';
import './QuestionsPage.css';

const LIST_LOAD_FAILED = 'Не удалось загрузить вопросы';


const QuestionStatus = {
    Open: 0,
    Answered: 1,
    Closed: 2,
} as const;
type QuestionStatus = typeof QuestionStatus[keyof typeof QuestionStatus];

interface QuestionListItemDto {
    id: string;
    laboratoryId?: string | null;
    laboratoryTitle: string | null;
    description: string;
    status: QuestionStatus;
    createdAtUtc: string;
}

interface TeacherQuestionListItemDto {
    id: string;
    studentFullName: string;
    groupName: string | null;
    laboratoryId?: string | null;
    laboratoryTitle: string | null;
    description: string;
    status: QuestionStatus;
    createdAtUtc: string;
}

interface PagedResult<T> {
    items: T[];
    totalCount: number;
    page: number;
    pageSize: number;
}


function formatDate(iso: string): string {
    const d = new Date(iso);
    return d.toLocaleDateString('ru-RU', { day: '2-digit', month: '2-digit', year: 'numeric' });
}

function StatusBadge({ status }: { status: QuestionStatus }) {
    const map: Record<QuestionStatus, { cls: string; label: string }> = {
        [QuestionStatus.Open]:     { cls: 'qst-badge--open',     label: 'Открыт' },
        [QuestionStatus.Answered]: { cls: 'qst-badge--answered', label: 'Отвечен' },
        [QuestionStatus.Closed]:   { cls: 'qst-badge--closed',   label: 'Закрыт' },
    };
    const { cls, label } = map[status] ?? { cls: 'qst-badge--open', label: 'Неизвестно' };
    return <span className={`qst-badge ${cls}`}>{label}</span>;
}


/** Фильтр «вопросы по работе» из адреса (`?labId=`), с подписью и сбросом. */
function useLabFilter(items: { laboratoryId?: string | null; laboratoryTitle: string | null }[]) {
    const [params, setParams] = useSearchParams();
    const location = useLocation();
    const labId = params.get(LAB_QUESTIONS_PARAM) ?? '';
    const labTitle = (location.state as LabQuestionsState)?.labTitle
        ?? items.find(q => q.laboratoryId === labId)?.laboratoryTitle
        ?? null;
    const clear = () => setParams(prev => {
        const next = new URLSearchParams(prev);
        next.delete(LAB_QUESTIONS_PARAM);
        return next;
    }, { replace: true });
    return { labId, labTitle, clear };
}

function LabFilterChip({ title, onClear }: { title: string | null; onClear: () => void }) {
    return (
        <div className="qst-lab-filter" role="status">
            <span className="qst-lab-filter__text">{title ? QUESTIONS_TEXT.labFilterOn(title) : QUESTIONS_TEXT.labFilterOnUnknown}</span>
            <button type="button" className="qst-lab-filter__clear" onClick={onClear}>{QUESTIONS_TEXT.showAll}</button>
        </div>
    );
}

function StudentQuestionsList() {
    const navigate = useNavigate();
    const [items, setItems] = useState<QuestionListItemDto[]>([]);
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState<ApiErrorInfo | null>(null);
    const [attempt, setAttempt] = useState(0);

    useEffect(() => {
        const controller = new AbortController();
        axiosInstance.get<QuestionListItemDto[]>('/public/api/v1/questions/my', { signal: controller.signal })
            .then(r => { setItems(r.data); setError(null); })
            .catch(err => {
                const info = parseApiError(err, { fallback: LIST_LOAD_FAILED });
                if (!info.isCancelled) setError(info);
            })
            .finally(() => { if (!controller.signal.aborted) setLoading(false); });
        return () => controller.abort();
    }, [attempt]);

    const retry = () => {
        setError(null);
        setLoading(true);
        setAttempt(value => value + 1);
    };
    // Студенческий список приходит целиком — фильтр по работе на клиенте
    const { labId, labTitle, clear } = useLabFilter(items);
    const shown = labId ? items.filter(q => q.laboratoryId === labId) : items;

    return (
        <div className="qst-page">
            <div className="qst-header qst-header--end">
                <button className="qst-new-btn" onClick={() => navigate(labId ? `/questions/new?labId=${encodeURIComponent(labId)}` : '/questions/new')}>
                    <Icon name="plus" size={14} />
                    {QUESTIONS_TEXT.ask}
                </button>
            </div>

            <ErrorBanner className="qst-error-banner" error={error} onRetry={retry} />
            {loading && <QuestionCardsSkeleton rows={items.length || QUESTION_SKELETON_ROWS} />}

            {labId && <LabFilterChip title={labTitle} onClear={clear} />}

            {!loading && !error && shown.length === 0 && (
                <div className="qst-empty">{labId ? QUESTIONS_TEXT.emptyForLab : 'У вас пока нет вопросов'}</div>
            )}

            {!loading && shown.length > 0 && (
                <div className="qst-list">
                    {shown.map(q => (
                        <Link key={q.id} className="qst-card" to={`/questions/${q.id}`}>
                            <div className="qst-card__header">
                                <p className="qst-card__title">{q.description.slice(0, 80)}{q.description.length > 80 ? '…' : ''}</p>
                                <span className="qst-card__date">{formatDate(q.createdAtUtc)}</span>
                            </div>
                            <div className="qst-card__meta">
                                <StatusBadge status={q.status} />
                                {q.laboratoryTitle && (
                                    <span className="qst-lab-link">{q.laboratoryTitle}</span>
                                )}
                            </div>
                        </Link>
                    ))}
                </div>
            )}
        </div>
    );
}


const STATUS_OPTIONS = [
    { value: '', label: 'Все статусы' },
    { value: '0', label: 'Открытые' },
    { value: '1', label: 'Отвеченные' },
    { value: '2', label: 'Закрытые' },
];

function TeacherQuestionsList() {
    const [items, setItems] = useState<TeacherQuestionListItemDto[]>([]);
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState<ApiErrorInfo | null>(null);
    const [attempt, setAttempt] = useState(0);
    const [labTitles, setLabTitles] = useState<string[]>([]);
    const [labTitlesLoading, setLabTitlesLoading] = useState(true);
    const [statusFilter, setStatusFilter] = useState('');
    const [labFilter, setLabFilter] = useState('');
    const [search, setSearch] = useState('');
    const { labId, labTitle, clear } = useLabFilter(items);

    useEffect(() => {
        axiosInstance.get<string[]>('/public/api/v1/teacher/questions/lab-titles')
            .then(r => setLabTitles(r.data))
            .catch(() => {})
            .finally(() => setLabTitlesLoading(false));
    }, []);

    useEffect(() => {
        setLoading(true);
        const params: Record<string, string> = { page: '1', pageSize: '50' };
        if (statusFilter) params.status = statusFilter;
        // Переход из карточки работы фильтрует по её id, а не по названию (у копий на новый период оно совпадает)
        if (labId)        params.laboratoryId = labId;
        else if (labFilter) params.laboratoryTitle = labFilter;
        if (search)       params.search = search;

        // Смена фильтра отменяет прошлый запрос, чтобы поздний ответ не перезаписал свежий список
        const controller = new AbortController();
        axiosInstance.get<PagedResult<TeacherQuestionListItemDto>>('/public/api/v1/teacher/questions', { params, signal: controller.signal })
            .then(r => { setItems(r.data.items); setError(null); })
            .catch(err => {
                const info = parseApiError(err, { fallback: LIST_LOAD_FAILED });
                if (!info.isCancelled) setError(info);
            })
            .finally(() => { if (!controller.signal.aborted) setLoading(false); });
        return () => controller.abort();
    }, [statusFilter, labFilter, labId, search, attempt]);

    return (
        <div className="qst-page">
            <div className="qst-filters">
                <CustomSelect className="qst-filter-dropdown" aria-label={QUESTIONS_TEXT.statusFilterLabel}
                    value={statusFilter} onChange={setStatusFilter} options={STATUS_OPTIONS} />

                {labId ? <LabFilterChip title={labTitle} onClear={clear} /> : labTitlesLoading ? <span className="qst-filter-select qst-filter-dropdown qst-control--skeleton" aria-hidden="true">{QUESTIONS_TEXT.allLabs}</span> : (
                    <CustomSelect className="qst-filter-dropdown" aria-label={QUESTIONS_TEXT.labFilterLabel}
                        value={labFilter} onChange={setLabFilter}
                        options={[{ value: '', label: QUESTIONS_TEXT.allLabs }, ...labTitles.map(t => ({ value: t, label: t }))]} />
                )}

                <input
                    className="qst-filter-input"
                    placeholder={QUESTIONS_TEXT.searchPlaceholder}
                    value={search}
                    onChange={e => setSearch(e.target.value)}
                />
            </div>

            <ErrorBanner className="qst-error-banner" error={error} onRetry={() => { setError(null); setAttempt(value => value + 1); }} />
            {loading && <QuestionCardsSkeleton teacher rows={items.length || QUESTION_SKELETON_ROWS} />}

            {!loading && !error && items.length === 0 && (
                <div className="qst-empty">{labId ? QUESTIONS_TEXT.emptyForLabTeacher : 'Вопросов не найдено'}</div>
            )}

            {!loading && items.length > 0 && (
                <div className="qst-list">
                    {items.map(q => (
                        <Link key={q.id} className="qst-card" to={`/questions/${q.id}`}>
                            <div className="qst-card__header">
                                <p className="qst-card__title">{q.studentFullName}</p>
                                <span className="qst-card__date">{formatDate(q.createdAtUtc)}</span>
                            </div>
                            <div className="qst-card__meta">
                                <StatusBadge status={q.status} />
                                {q.groupName && (
                                    <span className="qst-group-badge">{q.groupName}</span>
                                )}
                                {q.laboratoryTitle && (
                                    <span className="qst-lab-link">{q.laboratoryTitle}</span>
                                )}
                            </div>
                            <p className="qst-card__desc">{q.description}</p>
                        </Link>
                    ))}
                </div>
            )}
        </div>
    );
}


export default function QuestionsPage() {
    const role = localStorage.getItem('user_role');
    const isTeacher = role === 'teacher' || role === 'admin' || role === 'superAdmin';
    return isTeacher ? <TeacherQuestionsList /> : <StudentQuestionsList />;
}
