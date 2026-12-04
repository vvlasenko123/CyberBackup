import { Link } from 'react-router-dom';
import { serverNow } from '../../utils/serverClock';
import { CALENDAR_TEXT } from './calendarMeta';
import type { LabDeadline } from './CalendarPage';

const WHEN = new Intl.DateTimeFormat('ru-RU', { weekday: 'short', day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit' });
const DAY_MS = 86_400_000;

function plural(n: number, forms: [string, string, string]) {
    const mod10 = n % 10, mod100 = n % 100;
    if (mod10 === 1 && mod100 !== 11) return forms[0];
    if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return forms[1];
    return forms[2];
}

function inDays(deadline: Date, now: Date) {
    const days = Math.ceil((deadline.getTime() - now.getTime()) / DAY_MS);
    if (days <= 1) return 'меньше суток';
    return `через ${days} ${plural(days, ['день', 'дня', 'дней'])}`;
}

/** Геройская панель «Ближайший срок» (макет m14) и пояснение, откуда в календаре сроки. */
export function NearestDeadline({ deadlines }: { deadlines: LabDeadline[] }) {
    const now = serverNow();
    const next = deadlines
        .filter(item => new Date(item.deadlineAtUtc).getTime() > now.getTime())
        .sort((a, b) => a.deadlineAtUtc.localeCompare(b.deadlineAtUtc))[0];

    return <>
        <section className="hero-panel cal-nearest" aria-labelledby="cal-nearest-title">
            <h2 className="hero-panel__kicker" id="cal-nearest-title">{CALENDAR_TEXT.nearestTitle}</h2>
            {next ? <>
                <p className="hero-panel__title cal-nearest__title">{next.title}</p>
                <p className="hero-panel__sub">
                    {WHEN.format(new Date(next.deadlineAtUtc))} · {inDays(new Date(next.deadlineAtUtc), now)}
                </p>
                <Link className="hero-panel__primary cal-nearest__action" to={`/labs/${next.laboratoryId}`}>{CALENDAR_TEXT.openWork}</Link>
            </> : <>
                <p className="hero-panel__title cal-nearest__title">{CALENDAR_TEXT.nearestEmpty}</p>
                <p className="hero-panel__sub">{CALENDAR_TEXT.nearestEmptyHint}</p>
            </>}
        </section>
        <section className="cal-explain" aria-labelledby="cal-explain-title">
            <h2 className="cal-explain__title" id="cal-explain-title">{CALENDAR_TEXT.explainTitle}</h2>
            <p className="cal-explain__text">{CALENDAR_TEXT.explainText}</p>
        </section>
    </>;
}
