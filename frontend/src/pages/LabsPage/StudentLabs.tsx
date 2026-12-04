import { useEffect, useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import axiosInstance from '../../utils/axiosInstance';
import { parseApiError } from '../../utils/apiError';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import StudentLabsSkeleton from './StudentLabsSkeleton';
import { Icon } from '../../components/Icon';
import { describeDeadline, labStatusMeta, plural, type StudentLabStatus } from '../../features/labs/labStatus';
import { serverNow } from '../../utils/serverClock';

type LabDifficulty = 1 | 2 | 3;

type StudentLabListItem = {
    id: string;
    title: string;
    shortDescription: string;
    difficulty: LabDifficulty;
    block: string;
    maxPoints: number;
    earnedPoints: number;
    status: StudentLabStatus;
    isCompleted: boolean;
    sortOrder: number;
    /** CB-23: срок сдачи и сдан ли флаг — приходят в списке, без запроса карточки каждой работы. */
    deadlineAtUtc?: string | null;
    flagSubmitted?: boolean;
};

type ProgressSummary = { totalLaboratories: number; completedLaboratories: number };

const STUDENT_LABS_TEXT = {
    summary: (total: number, done: number) => `${total} ${plural(total, ['работа', 'работы', 'работ'])} · ${done} выполнено`,
    searchLabel: 'Найти лабораторную',
    searchPlaceholder: 'Найти лабораторную',
    empty: 'Лабораторные работы не найдены',
    emptyHint: 'Когда преподаватель откроет работу для вашей группы, она появится здесь.',
    noMatches: (query: string) => `По запросу «${query}» ничего не нашлось`,
    noMatchesHint: 'Проверьте написание или поищите по названию блока.',
    resetSearch: 'Сбросить поиск',
    labsFailed: 'Не удалось загрузить список работ. Проверьте соединение и попробуйте ещё раз.',
    progressFailed: 'Не удалось загрузить сводку прогресса. Список работ ниже актуален.',
    retry: 'Повторить',
    noBlock: 'Без блока',
    points: (n: number) => `${n} ${plural(n, ['балл', 'балла', 'баллов'])}`,
    earned: (earned: number, max: number) => `${earned} / ${max} ${plural(max, ['балл', 'балла', 'баллов'])}`,
} as const;

const DIFFICULTY_LABEL: Record<LabDifficulty, string> = { 1: 'Лёгкая', 2: 'Средняя', 3: 'Сложная' };
const DIFFICULTY_CLASS: Record<LabDifficulty, string> = { 1: 'easy', 2: 'medium', 3: 'hard' };

const StatusIcon = ({ status }: { status: StudentLabStatus }) => {
    if (status === 3) {
        return (
            <svg width="24" height="24" viewBox="0 0 24 24" fill="none" aria-hidden="true">
                <circle cx="12" cy="12" r="11" fill="#22C55E" />
                <polyline points="7,12.5 10.5,16 17,9" stroke="white" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" fill="none" />
            </svg>
        );
    }
    if (status === 1) return <span className="labs-item-spinner" aria-hidden="true" />;
    if (status === 2 || status === 4) {
        const color = status === 2 ? '#F59E0B' : '#EF4444';
        return (
            <svg width="24" height="24" viewBox="0 0 24 24" fill="none" aria-hidden="true">
                <circle cx="12" cy="12" r="11" stroke={color} strokeWidth="2" />
                <line x1="12" y1="7.5" x2="12" y2="13" stroke={color} strokeWidth="2" strokeLinecap="round" />
                <circle cx="12" cy="16.5" r="1" fill={color} />
            </svg>
        );
    }
    return (
        <svg width="24" height="24" viewBox="0 0 24 24" fill="none" aria-hidden="true">
            <circle cx="12" cy="12" r="11" stroke="#4B5563" strokeWidth="2" />
        </svg>
    );
};

const normalize = (value: string) => value.toLocaleLowerCase('ru-RU').replace(/ё/g, 'е').trim();

/**
 * Список работ студента (CB-23, макет 120): поиск, блоки, статус, сложность и баллы, срок с «осталось N дней».
 * На широком экране — прежние строки в рамке блока, на телефоне — отдельные карточки с подробностями в две строки.
 */
export default function StudentLabs() {
    const [labs, setLabs] = useState<StudentLabListItem[] | null>(null);
    const [progress, setProgress] = useState<ProgressSummary | null>(null);
    const [labsError, setLabsError] = useState<{ message: string; traceId: string | null } | null>(null);
    const [progressFailed, setProgressFailed] = useState(false);
    const [attempt, setAttempt] = useState(0);
    const [loading, setLoading] = useState(true);
    const [searchParams, setSearchParams] = useSearchParams();
    const query = searchParams.get('q') ?? '';

    useEffect(() => {
        const controller = new AbortController();
        const { signal } = controller;
        Promise.allSettled([
            axiosInstance.get<{ items: StudentLabListItem[] }>('/public/api/v1/laboratories', { params: { page: 1, pageSize: 100 }, signal }),
            axiosInstance.get<ProgressSummary>('/public/api/v1/laboratories/progress/my', { signal }),
        ]).then(([labsRes, progressRes]) => {
            if (signal.aborted) return;
            if (labsRes.status === 'fulfilled') {
                setLabs(labsRes.value.data.items ?? []);
                setLabsError(null);
            } else {
                const info = parseApiError(labsRes.reason, { fallback: STUDENT_LABS_TEXT.labsFailed });
                setLabsError({ message: STUDENT_LABS_TEXT.labsFailed, traceId: info.traceId });
            }
            if (progressRes.status === 'fulfilled') setProgress(progressRes.value.data);
            setProgressFailed(progressRes.status === 'rejected');
            setLoading(false);
        });
        return () => controller.abort();
    }, [attempt]);

    const setQuery = (value: string) => setSearchParams(current => {
        const next = new URLSearchParams(current);
        if (value) next.set('q', value); else next.delete('q');
        return next;
    }, { replace: true });

    const blocks = useMemo(() => {
        const needle = normalize(query);
        const visible = (labs ?? []).filter(lab => !needle
            || normalize(lab.title).includes(needle) || normalize(lab.block || '').includes(needle));
        const grouped = new Map<string, StudentLabListItem[]>();
        for (const lab of visible) {
            const key = lab.block || STUDENT_LABS_TEXT.noBlock;
            grouped.set(key, [...(grouped.get(key) ?? []), lab]);
        }
        return [...grouped.entries()]
            .sort(([a], [b]) => a.localeCompare(b, 'ru'))
            .map(([block, items]) => ({ block, items: items.slice().sort((a, b) => a.sortOrder - b.sortOrder) }));
    }, [labs, query]);

    if (loading) return <StudentLabsSkeleton />;

    const now = serverNow();
    const hasLabs = (labs?.length ?? 0) > 0;

    return (
        <div className="labs-page labs-page--student">
            {progress && (
                <p className="labs-page-subtitle">{STUDENT_LABS_TEXT.summary(progress.totalLaboratories, progress.completedLaboratories)}</p>
            )}

            <ErrorBanner error={labsError} onRetry={() => { setLoading(true); setAttempt(value => value + 1); }}
                retryLabel={STUDENT_LABS_TEXT.retry} />
            {progressFailed && !labsError && <p className="labs-page-note" role="status">{STUDENT_LABS_TEXT.progressFailed}</p>}

            {hasLabs && (
                <div className="labs-search" role="search">
                    <label className="labs-search-label" htmlFor="labs-search-input">{STUDENT_LABS_TEXT.searchLabel}</label>
                    <Icon name="search" size={20} />
                    <input id="labs-search-input" className="labs-search-input" type="search" value={query}
                        placeholder={STUDENT_LABS_TEXT.searchPlaceholder} autoComplete="off" enterKeyHint="search"
                        onChange={event => setQuery(event.target.value)} />
                </div>
            )}

            {labs && !hasLabs && (
                <div className="labs-empty labs-empty--student">
                    <p className="labs-empty-title">{STUDENT_LABS_TEXT.empty}</p>
                    <p className="labs-empty-hint">{STUDENT_LABS_TEXT.emptyHint}</p>
                </div>
            )}

            {hasLabs && blocks.length === 0 && (
                <div className="labs-empty labs-empty--student" role="status">
                    <p className="labs-empty-title">{STUDENT_LABS_TEXT.noMatches(query)}</p>
                    <p className="labs-empty-hint">{STUDENT_LABS_TEXT.noMatchesHint}</p>
                    <button type="button" className="labs-empty-action" onClick={() => setQuery('')}>{STUDENT_LABS_TEXT.resetSearch}</button>
                </div>
            )}

            {blocks.map(({ block, items }) => (
                <section key={block} className="labs-block" aria-label={block}>
                    <h3 className="labs-block-title">{block}</h3>
                    <ul className="labs-block-list">
                        {items.map(lab => {
                            const status = labStatusMeta(lab.status, lab.flagSubmitted);
                            const deadline = describeDeadline(lab.deadlineAtUtc, lab.status, now);
                            return (
                                <li key={lab.id}>
                                    <Link to={`/labs/${lab.id}`} className={`labs-item${deadline?.overdue ? ' labs-item--overdue' : ''}`}>
                                        <span className="labs-item-status"><StatusIcon status={lab.status} /></span>
                                        <span className="labs-item-info">
                                            <span className="labs-item-main">
                                                <span className="labs-item-title">{lab.title}</span>
                                                <span className="labs-item-state">
                                                    <span className={`labs-item-status-text labs-tone--${status.tone}`}>{status.label}</span>
                                                    {deadline && (
                                                        <time className={`labs-item-deadline labs-tone--${deadline.tone}`} dateTime={deadline.dateTime}>
                                                            {deadline.label}
                                                        </time>
                                                    )}
                                                </span>
                                            </span>
                                            <span className="labs-item-meta">
                                                <span className={`labs-item-difficulty labs-item-difficulty--${DIFFICULTY_CLASS[lab.difficulty]}`}>
                                                    {DIFFICULTY_LABEL[lab.difficulty]}
                                                </span>
                                                {lab.isCompleted ? (
                                                    <span className="labs-item-points labs-item-points--earned">
                                                        {lab.earnedPoints} <span className="labs-item-points-max">/ {STUDENT_LABS_TEXT.points(lab.maxPoints)}</span>
                                                    </span>
                                                ) : (
                                                    <span className="labs-item-points">{STUDENT_LABS_TEXT.points(lab.maxPoints)}</span>
                                                )}
                                            </span>
                                        </span>
                                        <span className="labs-item-chevron" aria-hidden="true"><Icon name="chevronRight" size={20} /></span>
                                    </Link>
                                </li>
                            );
                        })}
                    </ul>
                </section>
            ))}
        </div>
    );
}
