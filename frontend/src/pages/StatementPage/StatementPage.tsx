import React, { useEffect, useMemo, useRef, useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import CustomSelect from '../../components/CustomSelect/CustomSelect';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { Dialog } from '../../components/Dialog/Dialog';
import { useApiResource } from '../../hooks/useApiResource';
import { formatRetryAfter, parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import axiosInstance from '../../utils/axiosInstance';
import { downloadProtectedFile } from '../../utils/files';
import type { ReviewQueueState } from '../TeacherReportDetailPage/reviewQueue';
import { MatrixTableSkeleton, StudentGradebookSkeleton } from './StatementSkeleton';
import { STATEMENT_TEXT } from './statementText';
import {
    admissionPlan, CELL_TEXT, cellOf, columnQueue, labStatusOf, shortTitle,
    type CellKind, type MatrixResponse, type MatrixRow, type MyGradebook,
} from './statementLogic';
import '../../components/HeroPanel/HeroPanel.css';
import './StatementPage.css';

const STEP_ICON = { done: '✓', todo: '!', wait: '…', info: '•' } as const;
const PERCENT = new Intl.NumberFormat('ru-RU', { maximumFractionDigits: 0 });

const StudentGradebook: React.FC = () => {
    const { data, error, loading, reload } = useApiResource<MyGradebook>('/public/api/v1/gradebook/my', STATEMENT_TEXT.studentError);

    if (loading) return <StudentGradebookSkeleton />;
    if (!data) return <div className="stmt-page"><ErrorBanner error={error} onRetry={reload} /></div>;

    const plan = admissionPlan(data);
    const labs = data.laboratories ?? [];
    const maxPoints = labs.reduce((sum, lab) => sum + (lab.maxPoints ?? 0), 0);
    const earned = labs.reduce((sum, lab) => sum + (lab.status === 4 ? lab.points ?? 0 : 0), 0);

    return (
        <div className="stmt-page">
            <section className={`hero-panel stmt-hero${plan.allowed ? ' stmt-hero--allowed' : ''}`} aria-labelledby="stmt-hero-title">
                <div className="stmt-hero__main">
                    <p className="hero-panel__kicker">{STATEMENT_TEXT.admissionKicker}</p>
                    <h2 className="hero-panel__title" id="stmt-hero-title">{plan.title}</h2>
                    <p className="hero-panel__sub">{plan.sub}</p>
                    <ul className="stmt-steps">
                        {plan.steps.map(step => (
                            <li key={step.key} className={`stmt-step stmt-step--${step.state}`}>
                                <span className="stmt-step__icon" aria-hidden="true">{STEP_ICON[step.state]}</span>
                                <span className="stmt-step__text">
                                    {step.to ? <Link to={step.to}>{step.text}</Link> : step.text}
                                    {step.hint && <span className="stmt-step__hint">{step.hint}</span>}
                                </span>
                            </li>
                        ))}
                    </ul>
                </div>
                <div className="stmt-hero__stats">
                    <div className="hero-panel__glass stmt-hero__stat">
                        <span className="stmt-hero__value">{PERCENT.format(data.attendancePercent)}%</span>
                        <span className="stmt-hero__label">{STATEMENT_TEXT.attendance}</span>
                    </div>
                    <div className="hero-panel__glass stmt-hero__stat">
                        <span className="stmt-hero__value">{earned}</span>
                        <span className="stmt-hero__label">{STATEMENT_TEXT.pointsOf(maxPoints)}</span>
                    </div>
                    {data.hasAutomaticGrade && (
                        <div className="hero-panel__glass stmt-hero__stat">
                            <span className="stmt-hero__value">{STATEMENT_TEXT.autoYes}</span>
                            <span className="stmt-hero__label">{STATEMENT_TEXT.autoLabel}</span>
                        </div>
                    )}
                </div>
            </section>

            <div className="stmt-table-card">
                <table className="stmt-table stmt-table--labs">
                    <thead>
                        <tr>
                            <th scope="col">{STATEMENT_TEXT.labColumn}</th>
                            <th scope="col">{STATEMENT_TEXT.statusColumn}</th>
                            <th scope="col" className="stmt-num">{STATEMENT_TEXT.pointsColumn}</th>
                        </tr>
                    </thead>
                    <tbody>
                        {labs.map(lab => {
                            const status = labStatusOf(lab);
                            return (
                                <tr key={lab.laboratoryId}>
                                    <td className="stmt-table__name">
                                        <Link className="stmt-lab-link" to={`/labs/${lab.laboratoryId}`}>{lab.title}</Link>
                                        {lab.status === 3 && lab.teacherComment && <span className="stmt-lab-comment">«{lab.teacherComment}»</span>}
                                    </td>
                                    <td><span className={`stmt-chip stmt-chip--${status.tone}`}>{status.label}</span></td>
                                    <td className="stmt-num">{lab.status === 4 && lab.points != null ? lab.points : '—'} / {lab.maxPoints}</td>
                                </tr>
                            );
                        })}
                    </tbody>
                </table>
                {labs.length === 0 && <div className="stmt-empty">{STATEMENT_TEXT.noLabs}</div>}
            </div>
        </div>
    );
};


interface EditForm {
    studentId: string;
    fullName: string;
    lessonsAttended: number;
    totalLessons: number;
    isExamAllowed: boolean;
    hasAutomaticGrade: boolean;
}

interface TeacherGroup { id: string; name: string }

const MATRIX_PAGE_SIZE = 100;
const LEGEND: CellKind[] = ['accepted', 'pending', 'flag', 'revision', 'empty'];
const LEGEND_TEXT: Record<CellKind, string> = { ...CELL_TEXT, accepted: 'Принят, баллы' };
const TABS_LIMIT = 5;

// Выгрузок одновременно не больше двух на экземпляр API (429 auth.rate_limited + Retry-After)
const exportBusyText = (error: ApiErrorInfo) => error.retryAfterSeconds
    ? STATEMENT_TEXT.exportBusyIn(formatRetryAfter(error.retryAfterSeconds))
    : STATEMENT_TEXT.exportBusy;

const TeacherGradebook: React.FC = () => {
    const navigate = useNavigate();
    const [searchParams, setSearchParams] = useSearchParams();
    const groupParam = searchParams.get('group') ?? '';
    const appliedSearch = searchParams.get('q') ?? '';
    const [search, setSearch] = useState(appliedSearch);
    const [editForm, setEditForm] = useState<EditForm | null>(null);
    const [saving, setSaving] = useState(false);
    const [saveError, setSaveError] = useState<ApiErrorInfo | null>(null);
    const [exporting, setExporting] = useState(false);
    const [exportError, setExportError] = useState<ApiErrorInfo | null>(null);
    const exportAbort = useRef<AbortController | null>(null);
    useEffect(() => () => exportAbort.current?.abort(), []);
    // Страница матрицы сбрасывается при смене группы или поиска (без эффекта: сравнение ключа при отрисовке)
    const [paging, setPaging] = useState({ key: '', page: 1 });

    const groups = useApiResource<TeacherGroup[]>('/public/api/v1/teacher/groups', STATEMENT_TEXT.groupsError);
    const groupList = useMemo(() => groups.data ?? [], [groups.data]);
    // Без группы в адресе — первая группа преподавателя: столбцы матрицы — работы, назначенные группе
    const group = groupParam || groupList[0]?.name || '';

    const setParam = (key: string, value: string) => setSearchParams(current => {
        const next = new URLSearchParams(current);
        if (value) next.set(key, value); else next.delete(key);
        return next;
    }, { replace: true });

    const pagingKey = `${group}|${appliedSearch}`;
    const page = paging.key === pagingKey ? paging.page : 1;
    const setPage = (next: number) => setPaging({ key: pagingKey, page: next });
    const params = new URLSearchParams({ page: String(page), pageSize: String(MATRIX_PAGE_SIZE) });
    if (group) params.set('groupName', group);
    if (appliedSearch) params.set('search', appliedSearch);
    // Ждём список групп, чтобы не запрашивать матрицу «всех групп» перед выбором первой
    const matrixUrl = groups.loading ? null : `/public/api/v1/teacher/gradebook/matrix?${params.toString()}`;
    const matrix = useApiResource<MatrixResponse>(matrixUrl, STATEMENT_TEXT.teacherError);
    const rows = matrix.data?.items ?? [];
    const labs = matrix.data?.laboratories ?? [];

    const applySearch = () => setParam('q', search.trim());

    const handleExport = async () => {
        if (exporting) return;
        const controller = new AbortController();
        exportAbort.current = controller;
        setExporting(true);
        setExportError(null);
        try {
            // Общий загрузчик: тело ошибки (429, 500) читается и разбирается так же, как у других файлов
            await downloadProtectedFile('/public/api/v1/teacher/gradebook/export', `Ведомость_${new Date().toISOString().slice(0, 10)}.xlsx`, controller.signal);
        } catch (err) {
            // 429 (лимит выгрузок на экземпляр) — со временем ожидания; 5xx и обрыв связи — с повтором; 403 — без
            const info = parseApiError(err, { fallback: STATEMENT_TEXT.exportError, messages: { 'auth.rate_limited': exportBusyText } });
            if (!info.isCancelled) setExportError(info);
        } finally {
            if (exportAbort.current === controller) exportAbort.current = null;
            if (!controller.signal.aborted) setExporting(false);
        }
    };

    const openEdit = (item: MatrixRow) => {
        setEditForm({
            studentId: item.studentId,
            fullName: item.fullName,
            lessonsAttended: item.lessonsAttended,
            totalLessons: item.totalLessons,
            isExamAllowed: item.isExamAllowed,
            hasAutomaticGrade: item.hasAutomaticGrade,
        });
        setSaveError(null);
    };

    const handleSave = async () => {
        if (!editForm || saving) return;
        setSaving(true);
        setSaveError(null);
        try {
            await axiosInstance.put(`/public/api/v1/teacher/gradebook/${editForm.studentId}`, {
                lessonsAttended: editForm.lessonsAttended,
                totalLessons: editForm.totalLessons,
                isExamAllowed: editForm.isExamAllowed,
                hasAutomaticGrade: editForm.hasAutomaticGrade,
            });
            setEditForm(null);
            matrix.reload();
        } catch (err) {
            setSaveError(parseApiError(err, { fallback: STATEMENT_TEXT.saveError }));
        } finally {
            setSaving(false);
        }
    };

    const openReport = (reportId: string, laboratoryId: string) => {
        const state: ReviewQueueState = { queue: columnQueue(rows, laboratoryId), from: `/statement${searchParams.toString() ? `?${searchParams}` : ''}` };
        navigate(`/teacher/reports/${reportId}`, { state });
    };

    const groupPicker = groupList.length > TABS_LIMIT ? (
        <CustomSelect className="stmt-group-select" aria-label={STATEMENT_TEXT.groupLabel} value={group}
            onChange={value => setParam('group', value)} options={groupList.map(g => ({ value: g.name, label: g.name }))} />
    ) : groupList.length > 0 ? (
        <div className="stmt-group-tabs" role="group" aria-label={STATEMENT_TEXT.groupLabel}>
            {groupList.map(g => (
                <button key={g.id} type="button" aria-pressed={g.name === group}
                    className={`stmt-group-tab${g.name === group ? ' stmt-group-tab--active' : ''}`}
                    onClick={() => setParam('group', g.name)}>{g.name}</button>
            ))}
        </div>
    ) : null;

    return (
        <div className="stmt-page">
            <div className="stmt-toolbar">
                <div className="stmt-filters">
                    {groupPicker}
                    <input
                        className="stmt-filter-input"
                        type="search"
                        placeholder={STATEMENT_TEXT.searchPlaceholder}
                        aria-label={STATEMENT_TEXT.searchLabel}
                        enterKeyHint="search"
                        value={search}
                        onChange={e => setSearch(e.target.value)}
                        onKeyDown={e => { if (e.key === 'Enter') applySearch(); }}
                        onBlur={applySearch}
                    />
                </div>
                <button className="stmt-export-btn" onClick={() => void handleExport()} disabled={exporting}>
                    {exporting ? STATEMENT_TEXT.exporting : STATEMENT_TEXT.exportLabel}
                </button>
            </div>
            <ErrorBanner error={exportError} onRetry={exportError?.retryable ? () => void handleExport() : undefined} retrying={exporting} />

            <ul className="stmt-legend" aria-label={STATEMENT_TEXT.legendLabel}>
                {LEGEND.map(kind => (
                    <li key={kind}><span className={`stmt-cell stmt-cell--${kind} stmt-cell--dot`} aria-hidden="true" />{LEGEND_TEXT[kind]}</li>
                ))}
            </ul>

            {groups.error && !groups.data ? (
                <ErrorBanner error={groups.error} onRetry={groups.reload} />
            ) : groups.loading || (matrix.loading && !matrix.data) ? (
                <MatrixTableSkeleton rows={rows.length || 8} columns={labs.length || 5} />
            ) : matrix.error && !matrix.data ? (
                <ErrorBanner error={matrix.error} onRetry={matrix.reload} />
            ) : groupList.length === 0 && rows.length === 0 ? (
                <div className="stmt-empty">{STATEMENT_TEXT.noGroups}</div>
            ) : (
                <>
                    {matrix.data?.laboratoriesTruncated && <p className="stmt-note">{STATEMENT_TEXT.truncated(matrix.data.maxColumns)}</p>}
                    <div className="stmt-matrix-wrap" aria-busy={matrix.loading || undefined}>
                        <table className="stmt-matrix">
                            <caption className="stmt-visually-hidden">{STATEMENT_TEXT.matrixCaption(group)}</caption>
                            <thead>
                                <tr>
                                    <th scope="col" className="stmt-matrix__student">{STATEMENT_TEXT.studentColumn}</th>
                                    <th scope="col" className="stmt-num">{STATEMENT_TEXT.attendanceShort}</th>
                                    {labs.map(lab => (
                                        <th key={lab.laboratoryId} scope="col" className="stmt-matrix__lab" title={lab.title}>
                                            <span aria-hidden="true">{shortTitle(lab.title)}</span>
                                            <span className="stmt-visually-hidden">{lab.title}</span>
                                        </th>
                                    ))}
                                    <th scope="col" className="stmt-num">{STATEMENT_TEXT.pointsColumn}</th>
                                    <th scope="col">{STATEMENT_TEXT.admissionColumn}</th>
                                </tr>
                            </thead>
                            <tbody>
                                {rows.map(row => {
                                    const byLab = new Map(row.cells.map(cell => [cell.laboratoryId, cell]));
                                    return (
                                        <tr key={row.studentId}>
                                            <th scope="row" className="stmt-matrix__student">{row.fullName}</th>
                                            <td className="stmt-num stmt-muted">{row.totalLessons > 0 ? `${PERCENT.format(row.attendancePercent)}%` : '—'}</td>
                                            {labs.map(lab => {
                                                const raw = byLab.get(lab.laboratoryId);
                                                const cell = cellOf(raw);
                                                const label = `${lab.title}: ${cell.label}${cell.kind === 'accepted' && raw?.points != null ? `, ${raw.points} из ${lab.maxPoints}` : ''}`;
                                                return (
                                                    <td key={lab.laboratoryId} className="stmt-matrix__cell">
                                                        {raw?.reportId ? (
                                                            <button type="button" className={`stmt-cell stmt-cell--${cell.kind}`} aria-label={`${label}. ${STATEMENT_TEXT.openReport}`}
                                                                title={label} onClick={() => openReport(raw.reportId!, lab.laboratoryId)}>
                                                                {cell.text}
                                                            </button>
                                                        ) : (
                                                            <span className={`stmt-cell stmt-cell--${cell.kind}`} title={label}>
                                                                <span aria-hidden="true">{cell.text}</span>
                                                                <span className="stmt-visually-hidden">{label}</span>
                                                            </span>
                                                        )}
                                                    </td>
                                                );
                                            })}
                                            <td className="stmt-num stmt-matrix__total">{row.totalPoints}</td>
                                            <td>
                                                <button type="button" className={`stmt-admission stmt-admission--${row.isExamAllowed ? 'yes' : 'unset'}`}
                                                    aria-label={`${row.isExamAllowed ? STATEMENT_TEXT.allowed : STATEMENT_TEXT.unset}. ${STATEMENT_TEXT.editFor(row.fullName)}`}
                                                    onClick={() => openEdit(row)}>
                                                    {row.isExamAllowed ? STATEMENT_TEXT.allowed : STATEMENT_TEXT.unset}
                                                </button>
                                            </td>
                                        </tr>
                                    );
                                })}
                            </tbody>
                        </table>
                        {rows.length === 0 && <div className="stmt-empty">{STATEMENT_TEXT.noStudents}</div>}
                    </div>
                    {matrix.data && matrix.data.totalCount > MATRIX_PAGE_SIZE && (
                        <nav className="stmt-more" aria-label={STATEMENT_TEXT.pagesLabel}>
                            <button type="button" className="stmt-edit-btn" disabled={matrix.loading || page <= 1} onClick={() => setPage(page - 1)}>
                                {STATEMENT_TEXT.prev}
                            </button>
                            <span className="stmt-muted">{STATEMENT_TEXT.range((page - 1) * MATRIX_PAGE_SIZE + 1, (page - 1) * MATRIX_PAGE_SIZE + rows.length, matrix.data.totalCount)}</span>
                            <button type="button" className="stmt-edit-btn" disabled={matrix.loading || page * MATRIX_PAGE_SIZE >= matrix.data.totalCount} onClick={() => setPage(page + 1)}>
                                {STATEMENT_TEXT.next}
                            </button>
                        </nav>
                    )}
                    <p className="stmt-note">{STATEMENT_TEXT.matrixHint}</p>
                </>
            )}

            {editForm && (
                <Dialog title={editForm.fullName} onClose={() => setEditForm(null)} busy={saving} size="sm"
                    footer={<>
                        <button className="stmt-modal__cancel" onClick={() => setEditForm(null)} disabled={saving}>{STATEMENT_TEXT.cancel}</button>
                        <button className="stmt-modal__submit" onClick={() => void handleSave()} disabled={saving}>
                            {saving ? STATEMENT_TEXT.saving : STATEMENT_TEXT.save}
                        </button>
                    </>}>
                    <div className="stmt-modal__body">
                        <div className="stmt-modal__field">
                            <div className="stmt-modal__label-row">
                                <span className="stmt-modal__label">{STATEMENT_TEXT.attendance}</span>
                                <span className="stmt-modal__pct-value">
                                    {editForm.totalLessons > 0 && editForm.lessonsAttended <= editForm.totalLessons
                                        ? `${Math.round(editForm.lessonsAttended / editForm.totalLessons * 100)}%`
                                        : '—'}
                                </span>
                            </div>
                            <div className="stmt-modal__counters">
                                <div className="stmt-modal__counter">
                                    <span className="stmt-modal__counter-label" id="stmt-attended">{STATEMENT_TEXT.attended}</span>
                                    <div className="stmt-modal__counter-row">
                                        <button type="button" className="stmt-modal__counter-btn" aria-label={STATEMENT_TEXT.less}
                                            onClick={() => setEditForm(f => f && f.lessonsAttended > 0 ? { ...f, lessonsAttended: f.lessonsAttended - 1 } : f)}>−</button>
                                        <input
                                            className="stmt-modal__counter-input"
                                            type="text"
                                            inputMode="numeric"
                                            aria-labelledby="stmt-attended"
                                            value={editForm.lessonsAttended}
                                            onChange={e => {
                                                const digits = e.target.value.replace(/\D/g, '');
                                                const v = digits === '' ? 0 : Math.min(editForm.totalLessons, Math.max(0, parseInt(digits, 10)));
                                                setEditForm(f => f ? { ...f, lessonsAttended: v } : f);
                                            }}
                                        />
                                        <button type="button" className="stmt-modal__counter-btn" aria-label={STATEMENT_TEXT.more1}
                                            onClick={() => setEditForm(f => f && f.lessonsAttended < f.totalLessons ? { ...f, lessonsAttended: f.lessonsAttended + 1 } : f)}>+</button>
                                    </div>
                                </div>
                                <span className="stmt-modal__counter-sep">{STATEMENT_TEXT.of}</span>
                                <div className="stmt-modal__counter">
                                    <span className="stmt-modal__counter-label" id="stmt-total">{STATEMENT_TEXT.totalLessons}</span>
                                    <div className="stmt-modal__counter-row">
                                        <button type="button" className="stmt-modal__counter-btn" aria-label={STATEMENT_TEXT.less}
                                            onClick={() => setEditForm(f => f && f.totalLessons > 0 ? { ...f, totalLessons: f.totalLessons - 1, lessonsAttended: Math.min(f.lessonsAttended, f.totalLessons - 1) } : f)}>−</button>
                                        <input
                                            className="stmt-modal__counter-input"
                                            type="text"
                                            inputMode="numeric"
                                            aria-labelledby="stmt-total"
                                            value={editForm.totalLessons}
                                            onChange={e => {
                                                const digits = e.target.value.replace(/\D/g, '');
                                                const v = digits === '' ? 0 : Math.max(0, parseInt(digits, 10));
                                                setEditForm(f => f ? { ...f, totalLessons: v } : f);
                                            }}
                                            onBlur={() => setEditForm(f => f ? { ...f, lessonsAttended: Math.min(f.lessonsAttended, f.totalLessons) } : f)}
                                        />
                                        <button type="button" className="stmt-modal__counter-btn" aria-label={STATEMENT_TEXT.more1}
                                            onClick={() => setEditForm(f => f ? { ...f, totalLessons: f.totalLessons + 1 } : f)}>+</button>
                                    </div>
                                </div>
                            </div>
                        </div>

                        <div className="stmt-modal__field stmt-modal__field--toggle">
                            <span className="stmt-modal__label">{STATEMENT_TEXT.admissionLabel}</span>
                            <label className="stmt-toggle">
                                <input type="checkbox" className="stmt-toggle__input"
                                    checked={editForm.isExamAllowed}
                                    onChange={e => setEditForm(f => f ? { ...f, isExamAllowed: e.target.checked } : f)} />
                                <span className="stmt-toggle__track"><span className="stmt-toggle__thumb" /></span>
                                <span className="stmt-toggle__text">{editForm.isExamAllowed ? STATEMENT_TEXT.allowed : STATEMENT_TEXT.unset}</span>
                            </label>
                        </div>

                        <div className="stmt-modal__field stmt-modal__field--toggle">
                            <span className="stmt-modal__label">{STATEMENT_TEXT.autoLabel}</span>
                            <label className="stmt-toggle">
                                <input type="checkbox" className="stmt-toggle__input"
                                    checked={editForm.hasAutomaticGrade}
                                    onChange={e => setEditForm(f => f ? { ...f, hasAutomaticGrade: e.target.checked } : f)} />
                                <span className="stmt-toggle__track"><span className="stmt-toggle__thumb" /></span>
                                <span className="stmt-toggle__text">{editForm.hasAutomaticGrade ? STATEMENT_TEXT.autoYes : STATEMENT_TEXT.autoNo}</span>
                            </label>
                        </div>
                        <ErrorBanner error={saveError} />
                    </div>
                </Dialog>
            )}
        </div>
    );
};


const StatementPage: React.FC = () => {
    const role = localStorage.getItem('user_role') || 'student';
    return role === 'teacher' || role === 'admin'
        ? <TeacherGradebook />
        : <StudentGradebook />;
};

export default StatementPage;
