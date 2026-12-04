import '../../components/HeroPanel/HeroPanel.css';

/** Режим «Итог» (макет m16): проверенный отчёт показывается итогом, а не пустой формой. */
const SUMMARY_TEXT = {
    title: 'Итог проверки',
    outOf: (max: number) => `из ${max} баллов`,
    accepted: 'Принято',
    revision: 'Нужны правки',
    by: (status: string, teacher: string | null, date: string | null) =>
        [status, teacher, date].filter(Boolean).join(' · '),
    comment: 'Комментарий студенту',
    noComment: 'Комментария нет',
    history: 'История решений',
    historyItem: (date: string, version: number, decision: string, teacher: string | null) =>
        `${date} — версия ${version}: ${decision}${teacher ? ` (${teacher})` : ''}`,
    waitingResubmit: 'Студент может загрузить новую версию — она появится в очереди проверки.',
    noResubmit: 'Повторная загрузка не разрешена.',
    toQueue: 'К очереди',
} as const;

export type SummaryVersion = {
    versionId: string;
    versionNumber: number;
    status: 0 | 1 | 2 | 3 | 4;
    points: number | null;
    checkedByTeacherFullName: string | null;
    checkedDateUtc: string | null;
};

const dateFormat = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });
const formatShort = (iso: string | null) => {
    if (!iso) return null;
    const date = new Date(iso);
    return Number.isNaN(date.getTime()) ? null : dateFormat.format(date);
};

const decisionOf = (version: SummaryVersion) =>
    version.status === 4
        ? `${SUMMARY_TEXT.accepted.toLowerCase()}${version.points !== null ? `, ${version.points}` : ''}`
        : SUMMARY_TEXT.revision.toLowerCase();

type Props = {
    status: 3 | 4;
    points: number | null;
    maxPoints: number;
    comment: string | null;
    allowResubmit: boolean;
    versions: SummaryVersion[];
    nextButton: React.ReactNode;
    onBackToQueue: () => void;
};

export function ReviewSummary({ status, points, maxPoints, comment, allowResubmit, versions, nextButton, onBackToQueue }: Props) {
    const decided = versions
        .filter(version => (version.status === 3 || version.status === 4) && version.checkedDateUtc)
        .sort((a, b) => (b.checkedDateUtc ?? '').localeCompare(a.checkedDateUtc ?? ''));
    const last = decided[0];
    const statusLabel = status === 4 ? SUMMARY_TEXT.accepted : SUMMARY_TEXT.revision;

    return (
        <div className="trp-summary">
            <section className="hero-panel trp-summary-hero" aria-labelledby="trp-summary-title">
                <h3 className="hero-panel__kicker" id="trp-summary-title">{SUMMARY_TEXT.title}</h3>
                {status === 4 && points !== null ? (
                    <p className="trp-summary-score">
                        <span className="trp-summary-points">{points}</span>
                        <span className="trp-summary-max">{SUMMARY_TEXT.outOf(maxPoints)}</span>
                    </p>
                ) : (
                    <p className="trp-summary-score trp-summary-score--revision">{SUMMARY_TEXT.revision}</p>
                )}
                <p className="hero-panel__sub trp-summary-by">
                    {SUMMARY_TEXT.by(statusLabel, last?.checkedByTeacherFullName ?? null, formatShort(last?.checkedDateUtc ?? null))}
                </p>
            </section>

            <section className="trp-summary-card" aria-labelledby="trp-summary-comment">
                <h3 className="trp-summary-card-title" id="trp-summary-comment">{SUMMARY_TEXT.comment}</h3>
                <p className={`trp-summary-comment${comment ? '' : ' trp-summary-comment--empty'}`}>{comment || SUMMARY_TEXT.noComment}</p>
                {status === 3 && <p className="trp-summary-note">{allowResubmit ? SUMMARY_TEXT.waitingResubmit : SUMMARY_TEXT.noResubmit}</p>}
            </section>

            {decided.length > 0 && (
                <section className="trp-summary-card" aria-labelledby="trp-summary-history">
                    <h3 className="trp-summary-card-title" id="trp-summary-history">{SUMMARY_TEXT.history}</h3>
                    <ol className="trp-summary-history">
                        {decided.map(version => (
                            <li key={version.versionId}>
                                {SUMMARY_TEXT.historyItem(formatShort(version.checkedDateUtc) ?? '—', version.versionNumber,
                                    decisionOf(version), version.checkedByTeacherFullName)}
                            </li>
                        ))}
                    </ol>
                </section>
            )}

            <div className="trp-summary-actions">
                <button type="button" className="trp-summary-back" onClick={onBackToQueue}>{SUMMARY_TEXT.toQueue}</button>
                {nextButton}
            </div>
        </div>
    );
}
