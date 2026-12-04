import { useId, useState } from 'react';
import { Link } from 'react-router-dom';
import type { LaboratoryAnalytics } from '../../features/analytics/analyticsApi';
import { formatNumber, formatPercent, isProblemLaboratory } from '../../features/analytics/analyticsMath';
import { ANALYTICS_TEXT as T } from './analyticsText';

const COLLAPSED_ROWS = 5;

/**
 * Работы группы, сначала проблемные (порядок задаёт сервер). На телефоне строки превращаются в карточки.
 * Название ведёт к работе, если роль может её открыть.
 */
export function ProblemLabsTable({ labs, total, studentCount, canOpenLab, canCreateLab }: {
    labs: LaboratoryAnalytics[];
    total: number;
    studentCount: number;
    canOpenLab: boolean;
    canCreateLab: boolean;
}) {
    const [expanded, setExpanded] = useState(false);
    const id = useId();
    const visible = expanded ? labs : labs.slice(0, COLLAPSED_ROWS);

    return (
        <section className="anl-card anl-card--wide" aria-labelledby={`${id}-title`}>
            <div className="anl-card__head">
                <div className="anl-card__titles">
                    <h2 id={`${id}-title`} className="anl-card__title">{T.labsTitle}</h2>
                    <p className="anl-card__hint">{T.labsHint}</p>
                </div>
            </div>

            {labs.length === 0 ? (
                <div className="anl-empty anl-empty--inline">
                    <p className="anl-empty__title">{T.labsEmptyTitle}</p>
                    <p className="anl-empty__hint">{T.labsEmptyHint}</p>
                    {canCreateLab && <Link className="anl-btn anl-btn--secondary" to="/labs/create">{T.createLab}</Link>}
                </div>
            ) : (
                <>
                    <table className="anl-labs" id={`${id}-table`}>
                        <thead>
                            <tr>
                                <th scope="col">{T.labsColumnTitle}</th>
                                <th scope="col">{T.labsColumnCompletion}</th>
                                <th scope="col">{T.labsColumnSubmitted}</th>
                                <th scope="col">{T.labsColumnRevision}</th>
                                <th scope="col">{T.labsColumnAttempts}</th>
                                <th scope="col">{T.labsColumnHints}</th>
                            </tr>
                        </thead>
                        <tbody>
                            {visible.map(lab => (
                                <LabRow key={lab.laboratoryId} lab={lab} studentCount={studentCount} canOpenLab={canOpenLab} />
                            ))}
                        </tbody>
                    </table>
                    <div className="anl-labs__footer">
                        {labs.length < total && <p className="anl-card__hint">{T.labsTruncated(labs.length, total)}</p>}
                        {labs.length > COLLAPSED_ROWS && (
                            <button type="button" className="anl-btn anl-btn--ghost" aria-expanded={expanded}
                                aria-controls={`${id}-table`} onClick={() => setExpanded(v => !v)}>
                                {expanded ? T.labsShowProblems : T.labsShowAll(labs.length)}
                            </button>
                        )}
                    </div>
                </>
            )}
        </section>
    );
}

function LabRow({ lab, studentCount, canOpenLab }: {
    lab: LaboratoryAnalytics;
    studentCount: number;
    canOpenLab: boolean;
}) {
    const problem = isProblemLaboratory(lab);
    const completion = lab.completionPercent ?? 0;
    return (
        <tr className={problem ? 'anl-labs__row anl-labs__row--problem' : 'anl-labs__row'}>
            <th scope="row" data-label={T.labsColumnTitle}>
                <span className="anl-labs__title">
                    {canOpenLab
                        ? <Link to={`/labs/${lab.laboratoryId}`}>{lab.title}</Link>
                        : lab.title}
                </span>
                <span className="anl-labs__meta">
                    {lab.block}
                    {problem && <span className="anl-badge anl-badge--problem">{T.labsProblem}</span>}
                </span>
            </th>
            <td data-label={T.labsColumnCompletion}>
                <span className="anl-labs__value">
                    {lab.acceptedCount} / {studentCount}
                    {lab.completionPercent !== null && <span className="anl-labs__muted"> · {formatPercent(lab.completionPercent)}</span>}
                </span>
                <span className="anl-progress" aria-hidden="true">
                    <span className="anl-progress__fill" style={{ width: `${Math.min(100, completion)}%` }} />
                </span>
            </td>
            <td data-label={T.labsColumnSubmitted}>{lab.submittedCount}</td>
            <td data-label={T.labsColumnRevision}>
                <span className="anl-labs__value">{lab.revisionRequiredCount}</span>
                {lab.revisionRoundCount > 0 && <span className="anl-labs__muted anl-labs__sub">{T.labsRevisionRounds(lab.revisionRoundCount)}</span>}
            </td>
            <td data-label={T.labsColumnAttempts}>
                {!lab.hasFlag
                    ? <span className="anl-labs__muted">{T.labsNoFlag}</span>
                    : lab.averageFlagAttempts === null
                        ? <span className="anl-labs__muted">—</span>
                        : <>
                            <span className="anl-labs__value">{formatNumber(lab.averageFlagAttempts)}</span>
                            <span className="anl-labs__muted anl-labs__sub">{T.labsAttemptsHint}</span>
                        </>}
            </td>
            <td data-label={T.labsColumnHints}>
                <span className="anl-labs__value">{lab.hintOpenCount}</span>
                {lab.hintStudentCount > 0 && <span className="anl-labs__muted anl-labs__sub">{T.labsHintStudents(lab.hintStudentCount)}</span>}
            </td>
        </tr>
    );
}
