import { Link } from 'react-router-dom';
import { serverNow } from '../../utils/serverClock';

export type GroupWork = {
    laboratoryId: string;
    title: string;
    deadlineAtUtc: string | null;
    isPublished: boolean;
    assignedToAll: boolean;
    students: number;
    submitted: number;
    accepted: number;
};

const TEXT = {
    columns: ['Работа', 'Срок', 'Сдали', 'Состояние'],
    noDeadline: 'без срока',
    deadlineLabel: 'Срок: ',
    of: (done: number, total: number) => `${done} из ${total}`,
    progress: (title: string, done: number, total: number) => `${title}: сдали ${done} из ${total}`,
    draft: 'Черновик',
    passed: 'Срок прошёл',
    noTerm: 'Без срока',
    inDays: (days: number) => days <= 0 ? 'Сегодня' : `Через ${days} ${plural(days, ['день', 'дня', 'дней'])}`,
    allGroups: 'для всех групп',
    empty: 'Группе пока не назначено работ.',
    assign: 'Назначить работу',
} as const;

function plural(n: number, forms: [string, string, string]) {
    const mod10 = n % 10, mod100 = n % 100;
    if (mod10 === 1 && mod100 !== 11) return forms[0];
    if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return forms[1];
    return forms[2];
}

const SHORT = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short' });
const DAY_MS = 86_400_000;

function state(work: GroupWork, now: Date): { label: string; tone: 'muted' | 'warning' | 'danger' } {
    if (!work.isPublished) return { label: TEXT.draft, tone: 'muted' };
    if (!work.deadlineAtUtc) return { label: TEXT.noTerm, tone: 'muted' };
    const diff = new Date(work.deadlineAtUtc).getTime() - now.getTime();
    if (diff < 0) return { label: TEXT.passed, tone: 'muted' };
    const days = Math.floor(diff / DAY_MS);
    return { label: TEXT.inDays(days), tone: days <= 3 ? 'warning' : 'muted' };
}

/** Назначенные группе работы: срок, доля сдавших и состояние (макет m13). */
export function GroupWorks({ works, assignHref }: { works: GroupWork[]; assignHref: string }) {
    const now = serverNow();
    if (works.length === 0) {
        return <div className="gdp-empty">
            <p>{TEXT.empty}</p>
            <Link className="gdp-btn gdp-btn--primary" to={assignHref}>{TEXT.assign}</Link>
        </div>;
    }
    return <div className="gdp-works-wrap">
        <table className="gdp-works-table">
            <thead><tr>{TEXT.columns.map(title => <th key={title} scope="col">{title}</th>)}</tr></thead>
            <tbody>
                {works.map(work => {
                    const percent = work.students ? Math.round((work.submitted / work.students) * 100) : 0;
                    const current = state(work, now);
                    return <tr key={work.laboratoryId}>
                        <td className="gdp-work__cell gdp-work__cell--title">
                            <Link className="gdp-work__title" to={`/labs/${work.laboratoryId}`}>{work.title}</Link>
                            {work.assignedToAll && <span className="gdp-work__note">{TEXT.allGroups}</span>}
                        </td>
                        <td className="gdp-work__cell gdp-work__cell--date gdp-work__date">
                            {/* В карточке (узкий экран) заголовков колонок нет — подпись видна прямо в ячейке */}
                            <span className="gdp-work__cell-label">{TEXT.deadlineLabel}</span>
                            {work.deadlineAtUtc ? SHORT.format(new Date(work.deadlineAtUtc)) : TEXT.noDeadline}
                        </td>
                        <td className="gdp-work__cell gdp-work__cell--progress">
                            <div className="gdp-progress">
                                <progress max={Math.max(1, work.students)} value={work.submitted}
                                    aria-label={TEXT.progress(work.title, work.submitted, work.students)}
                                    className={percent >= 80 ? 'gdp-progress__bar gdp-progress__bar--good' : 'gdp-progress__bar'} />
                                <span className="gdp-progress__text">{TEXT.of(work.submitted, work.students)}</span>
                            </div>
                        </td>
                        <td className="gdp-work__cell gdp-work__cell--state"><span className={`gdp-chip gdp-chip--${current.tone}`}>{current.label}</span></td>
                    </tr>;
                })}
            </tbody>
        </table>
    </div>;
}
