import { useState, useEffect } from 'react';
import { useNavigate } from 'react-router-dom';
import axiosInstance from '../../utils/axiosInstance';
import { Icon } from '../../components/Icon';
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
    laboratoryTitle: string | null;
    description: string;
    status: QuestionStatus;
    createdAtUtc: string;
}

interface TeacherQuestionListItemDto {
    id: string;
    studentFullName: string;
    groupName: string | null;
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

    return (
        <div className="qst-page">
            <div className="qst-header qst-header--end">
                <button className="qst-new-btn" onClick={() => navigate('/questions/new')}>
                    <Icon name="plus" size={14} />
                    {QUESTIONS_TEXT.ask}
                </button>
            </div>

            <ErrorBanner className="qst-error-banner" error={error} onRetry={retry} />
            {loading && <QuestionCardsSkeleton rows={items.length || QUESTION_SKELETON_ROWS} />}

            {!loading && !error && items.length === 0 && (
                <div className="qst-empty">У вас пока нет вопросов</div>
            )}

            {!loading && items.length > 0 && (
                <div className="qst-list">
                    {items.map(q => (
                        <div key={q.id} className="qst-card" onClick={() => navigate(`/questions/${q.id}`)}>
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
                        </div>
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
    const navigate = useNavigate();
    const [items, setItems] = useState<TeacherQuestionListItemDto[]>([]);
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState<ApiErrorInfo | null>(null);
    const [attempt, setAttempt] = useState(0);
    const [labTitles, setLabTitles] = useState<string[]>([]);
    const [labTitlesLoading, setLabTitlesLoading] = useState(true);
    const [statusFilter, setStatusFilter] = useState('');
    const [labFilter, setLabFilter] = useState('');
    const [search, setSearch] = useState('');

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
        if (labFilter)    params.laboratoryTitle = labFilter;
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
    }, [statusFilter, labFilter, search, attempt]);

    return (
        <div className="qst-page">
            <div className="qst-filters">
                <select
                    className="qst-filter-select"
                    value={statusFilter}
                    onChange={e => setStatusFilter(e.target.value)}
                >
                    {STATUS_OPTIONS.map(o => (
                        <option key={o.value} value={o.value}>{o.label}</option>
                    ))}
                </select>

                {labTitlesLoading ? <span className="qst-filter-select qst-control--skeleton" aria-hidden="true">{QUESTIONS_TEXT.allLabs}</span> : (
                    <select
                        className="qst-filter-select"
                        value={labFilter}
                        onChange={e => setLabFilter(e.target.value)}
                    >
                        <option value="">{QUESTIONS_TEXT.allLabs}</option>
                        {labTitles.map(t => (
                            <option key={t} value={t}>{t}</option>
                        ))}
                    </select>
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
                <div className="qst-empty">Вопросов не найдено</div>
            )}

            {!loading && items.length > 0 && (
                <div className="qst-list">
                    {items.map(q => (
                        <div key={q.id} className="qst-card" onClick={() => navigate(`/questions/${q.id}`)}>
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
                        </div>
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
