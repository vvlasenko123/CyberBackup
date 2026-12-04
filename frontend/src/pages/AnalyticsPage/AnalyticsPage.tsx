import { useEffect, useId, useMemo, useState, type ReactNode } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import CustomSelect from '../../components/CustomSelect/CustomSelect';
import DateTimeField from '../../components/DateTimeField/DateTimeField';
import {
    fetchGroupAnalytics, fetchTeacherGroups, type GroupAnalytics, type TeacherGroup,
} from '../../features/analytics/analyticsApi';
import {
    formatDate, formatNumber, formatPercent, hasWeeklyActivity, plural, PERIOD_PRESETS, presetPeriod, todayIso,
    validatePeriod,
} from '../../features/analytics/analyticsMath';
import {
    ChartCard, HistogramTable, ScoreHistogram, WeeklyChart, WeeklyLegend, WeeklyTable,
} from './AnalyticsCharts';
import { AnalyticsContentSkeleton, AnalyticsPageSkeleton } from './AnalyticsSkeleton';
import { ProblemLabsTable } from './ProblemLabsTable';
import { ANALYTICS_TEXT as T, STUDENT_FORMS } from './analyticsText';
import { parseApiError, type ApiErrorInfo, type ParseOptions } from '../../utils/apiError';
import './AnalyticsLayout.css';
import './AnalyticsPage.css';

const DEFAULT_WEEKS = 12;
const WIDE_WEEKS = 26;

type GroupsResult = { key: number; groups?: TeacherGroup[]; error?: ApiErrorInfo };
type AnalyticsResult = { key: string; data?: GroupAnalytics; error?: ApiErrorInfo };

/** Тексты экрана поверх общего словаря ошибок (utils/apiError.ts). */
const ANALYTICS_ERRORS: ParseOptions = {
    messages: { 'group.not_found': T.errorNotFound, 'access.forbidden': T.errorForbidden },
    fallback: T.errorServer,
};

/**
 * Аналитика успеваемости группы для преподавателя (CB-22). Группа и период — в адресе страницы
 * (?group=…&from=…&to=…), поэтому ссылкой можно поделиться, а «назад» возвращает прежний выбор.
 */
export default function AnalyticsPage() {
    const role = localStorage.getItem('user_role') ?? 'teacher';
    const [params, setParams] = useSearchParams();
    const today = useMemo(() => todayIso(), []);
    const fallback = useMemo(() => presetPeriod(DEFAULT_WEEKS, today), [today]);

    const urlFrom = params.get('from') ?? fallback.from;
    const urlTo = params.get('to') ?? fallback.to;
    const urlValid = validatePeriod(urlFrom, urlTo) === null;
    const from = urlValid ? urlFrom : fallback.from;
    const to = urlValid ? urlTo : fallback.to;

    // Черновик дат: поле может быть временно неверным, запрос уходит только с верным периодом
    const [draft, setDraft] = useState({ from, to });
    const periodError = validatePeriod(draft.from, draft.to);

    const [groupsReload, setGroupsReload] = useState(0);
    const [groupsResult, setGroupsResult] = useState<GroupsResult | null>(null);
    useEffect(() => {
        const controller = new AbortController();
        fetchTeacherGroups(controller.signal).then(
            groups => setGroupsResult({ key: groupsReload, groups }),
            error => {
                const info = parseApiError(error, { fallback: T.errorServer });
                if (!info.isCancelled) setGroupsResult({ key: groupsReload, error: info });
            },
        );
        return () => controller.abort();
    }, [groupsReload]);
    const groupsLoading = groupsResult?.key !== groupsReload;
    const groups = groupsResult?.groups;

    const urlGroup = params.get('group');
    const groupId = groups?.some(g => g.id === urlGroup) ? urlGroup! : groups?.[0]?.id ?? '';

    const [reload, setReload] = useState(0);
    const requestKey = `${groupId}|${from}|${to}|${reload}`;
    const [result, setResult] = useState<AnalyticsResult | null>(null);
    useEffect(() => {
        if (!groupId) return;
        const controller = new AbortController();
        fetchGroupAnalytics(groupId, { from, to }, controller.signal).then(
            data => setResult({ key: requestKey, data }),
            error => {
                const info = parseApiError(error, ANALYTICS_ERRORS);
                if (!info.isCancelled) setResult({ key: requestKey, error: info });
            },
        );
        return () => controller.abort();
    }, [groupId, from, to, requestKey]);
    const loading = result?.key !== requestKey;
    // Пока идёт новый запрос, прежние данные остаются на экране приглушёнными (без скачка раскладки)
    const data = result?.data;

    const updateParams = (next: { group?: string; from?: string; to?: string }) => {
        const merged = new URLSearchParams(params);
        if (next.group !== undefined) merged.set('group', next.group);
        if (next.from !== undefined) merged.set('from', next.from);
        if (next.to !== undefined) merged.set('to', next.to);
        setParams(merged, { replace: true });
    };

    const changeDate = (field: 'from' | 'to', value: string) => {
        const next = { ...draft, [field]: value };
        setDraft(next);
        if (validatePeriod(next.from, next.to) === null) updateParams(next);
    };

    const applyPreset = (weeks: number) => {
        const next = presetPeriod(weeks, today);
        setDraft(next);
        updateParams(next);
    };

    if (groupsLoading && !groups) return <AnalyticsPageSkeleton />;

    if (groupsResult?.error && !groups) {
        return (
            <div className="anl-page">
                <ErrorState title={T.groupsErrorTitle} error={groupsResult.error}
                    onRetry={() => setGroupsReload(v => v + 1)} />
            </div>
        );
    }

    if (!groups || groups.length === 0) {
        return (
            <div className="anl-page">
                <EmptyState title={T.noGroupsTitle} hint={T.noGroupsHint} hero />
            </div>
        );
    }

    return (
        <div className="anl-page">
            <Toolbar
                groups={groups}
                groupId={groupId}
                onGroupChange={group => updateParams({ group })}
                draft={draft}
                periodError={periodError}
                onDateChange={changeDate}
                activePreset={PERIOD_PRESETS.find(w => presetPeriod(w, today).from === from && to === today)}
                onPreset={applyPreset}
                showGradebookLink={role === 'teacher'}
            />

            <p className="anl-scope">{T.scopeHint}</p>

            {loading && !data ? <AnalyticsContentSkeleton />
                : result?.error && !loading ? (
                    <ErrorState title={T.errorTitle} error={result.error} onRetry={() => setReload(v => v + 1)} />
                ) : data ? (
                    <div className={loading ? 'anl-content anl-content--stale' : 'anl-content'} aria-busy={loading}>
                        {loading && <p className="anl-sr-only" role="status">{T.refreshing}</p>}
                        <AnalyticsContent data={data} role={role} onWiden={() => applyPreset(WIDE_WEEKS)} />
                    </div>
                ) : null}
        </div>
    );
}

function Toolbar({ groups, groupId, onGroupChange, draft, periodError, onDateChange, activePreset, onPreset, showGradebookLink }: {
    groups: TeacherGroup[];
    groupId: string;
    onGroupChange: (id: string) => void;
    draft: { from: string; to: string };
    periodError: ReturnType<typeof validatePeriod>;
    onDateChange: (field: 'from' | 'to', value: string) => void;
    activePreset: number | undefined;
    onPreset: (weeks: number) => void;
    showGradebookLink: boolean;
}) {
    const id = useId();
    const errorId = `${id}-period-error`;
    return (
        <div className="anl-toolbar">
            <div className="anl-field">
                <span className="anl-field__label" id={`${id}-group-label`}>{T.group}</span>
                <CustomSelect id={`${id}-group`} className="anl-select" aria-labelledby={`${id}-group-label`} value={groupId}
                    onChange={onGroupChange} options={groups.map(g => ({ value: g.id, label: g.name }))} />
            </div>

            <fieldset className="anl-period">
                <legend className="anl-field__label">{T.period}</legend>
                <div className="anl-period__dates">
                    {(['from', 'to'] as const).map(field => (
                        <div key={field} className="anl-period__date">
                            <label className="anl-period__prefix" htmlFor={`${id}-${field}`}>{field === 'from' ? T.from : T.to}</label>
                            <DateTimeField id={`${id}-${field}`} mode="date" className="anl-date" inputClassName="anl-input"
                                value={draft[field]}
                                aria-invalid={periodError?.field === field}
                                aria-describedby={periodError?.field === field ? errorId : undefined}
                                onChange={value => onDateChange(field, value)} />
                        </div>
                    ))}
                </div>
                {periodError && <p id={errorId} className="anl-field__error" role="alert">{periodError.message}</p>}
            </fieldset>

            <div className="anl-presets" role="group" aria-label={T.presets}>
                {PERIOD_PRESETS.map(weeks => (
                    <button key={weeks} type="button" className="anl-chip" aria-pressed={activePreset === weeks}
                        onClick={() => onPreset(weeks)}>
                        {T.preset(weeks)}
                    </button>
                ))}
            </div>

            {showGradebookLink && <Link className="anl-btn anl-btn--secondary anl-toolbar__link" to="/statement">{T.openGradebook}</Link>}
        </div>
    );
}

function AnalyticsContent({ data, role, onWiden }: { data: GroupAnalytics; role: string; onWiden: () => void }) {
    const { summary } = data;
    if (summary.studentCount === 0) {
        return <EmptyState title={T.noStudentsTitle} hint={T.noStudentsHint} hero />;
    }

    const weeklyEmpty = !hasWeeklyActivity(data);
    return (
        <>
            <p className="anl-caption">
                <strong>{data.groupName}</strong>
                {` · ${summary.studentCount} ${plural(summary.studentCount, STUDENT_FORMS)} · `}
                {`${formatDate(data.from)} — ${formatDate(data.to)}`}
            </p>

            <ul className="anl-kpis">
                <Kpi label={T.kpiStudents} value={formatNumber(summary.studentCount)} />
                <Kpi label={T.kpiAverage}
                    value={summary.averagePoints === null ? T.noData : formatNumber(summary.averagePoints)}
                    hint={T.kpiAverageOf(formatNumber(summary.maxPossiblePoints))} />
                <Kpi label={T.kpiCompletion}
                    value={summary.completionPercent === null ? T.noData : formatPercent(summary.completionPercent)}
                    hint={T.kpiCompletionHint(summary.laboratoryCount)} />
                <Kpi label={T.kpiAttendance}
                    value={summary.attendancePercent === null ? T.noData : formatPercent(summary.attendancePercent)}
                    hint={summary.attendancePercent === null
                        ? T.kpiAttendanceEmpty
                        : T.kpiAttendanceHint(summary.lessonsAttended, summary.totalLessons)}
                    muted={summary.attendancePercent === null} />
                <Kpi label={T.kpiExam} value={formatNumber(summary.examAllowedCount)}
                    hint={T.kpiExamHint(summary.studentCount)} />
            </ul>

            <div className="anl-charts">
                <ChartCard
                    title={T.distributionTitle}
                    hint={T.distributionHint}
                    summary={T.distributionSummary(summary.maxPossiblePoints)}
                    chart={<ScoreHistogram buckets={data.distribution} />}
                    table={className => <HistogramTable buckets={data.distribution} className={className} />}
                />
                <ChartCard
                    title={T.weeklyTitle}
                    hint={T.weeklyHint}
                    summary={T.weeklySummary(data.weekly.length)}
                    chart={<><WeeklyLegend /><WeeklyChart weeks={data.weekly} /></>}
                    table={className => <WeeklyTable weeks={data.weekly} className={className} />}
                    empty={weeklyEmpty ? (
                        <EmptyState title={T.weeklyEmptyTitle} hint={T.weeklyEmptyHint}
                            action={<button type="button" className="anl-btn anl-btn--secondary" onClick={onWiden}>{T.widenPeriod}</button>} />
                    ) : undefined}
                />
            </div>

            <ProblemLabsTable
                labs={data.laboratories}
                total={summary.laboratoryCount}
                studentCount={summary.studentCount}
                canOpenLab={role === 'teacher'}
                canCreateLab={role === 'teacher'}
            />
        </>
    );
}

function Kpi({ label, value, hint, muted = false }: { label: string; value: string; hint?: string; muted?: boolean }) {
    return (
        <li className="anl-kpi">
            <span className="anl-kpi__label">{label}</span>
            <span className={muted ? 'anl-kpi__value anl-kpi__value--muted' : 'anl-kpi__value'}>{value}</span>
            {hint && <span className="anl-kpi__hint">{hint}</span>}
        </li>
    );
}

function EmptyState({ title, hint, action, hero = false }: { title: string; hint: string; action?: ReactNode; hero?: boolean }) {
    return (
        <div className={hero ? 'anl-empty anl-empty--hero' : 'anl-empty'}>
            <p className="anl-empty__title">{title}</p>
            <p className="anl-empty__hint">{hint}</p>
            {action}
        </div>
    );
}

/** Заголовок экрана над общим ErrorBanner: текст ошибки, код обращения и «Повторить». */
function ErrorState({ title, error, onRetry }: { title: string; error: ApiErrorInfo; onRetry: () => void }) {
    return (
        <section className="anl-error" aria-label={title}>
            <h2 className="anl-card__title">{title}</h2>
            <ErrorBanner error={error} onRetry={onRetry} />
        </section>
    );
}
