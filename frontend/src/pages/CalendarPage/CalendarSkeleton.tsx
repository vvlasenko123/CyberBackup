import type { ReactNode } from 'react';
import { Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import {
    CALENDAR_TEXT, DEADLINE_COLOR, DEADLINE_LABEL, EVENT_TYPE_COLORS, EVENT_TYPE_LABELS, MOBILE_MONTHS, WEEKDAYS, monthGrid,
    type EventType,
} from './calendarMeta';
import '../../components/HeroPanel/HeroPanel.css';
import './CalendarPage.css';
import './DesktopCalendar.css';
import './MobileCalendar.css';

// Шапка, легенда и скелетоны календаря. Шапку и легенду рисуют и страница, и заглушка ленивого
// чанка (routes/RouteFallbacks), поэтому при подмене заглушки страницей они не сдвигаются.

const sameDay = (a: Date, b: Date) => a.toDateString() === b.toDateString();

export function CalendarHeader({ canCreate, onCreate }: { canCreate: boolean; onCreate?: () => void }) {
    return <div className="cal-page__header">
        <h2 className="cal-page__title">{CALENDAR_TEXT.title}</h2>
        {canCreate && (onCreate
            ? <button className="cal-page__add-btn" onClick={onCreate}>{CALENDAR_TEXT.add}</button>
            : <span className="cal-page__add-btn cal-control--skeleton" aria-hidden="true">{CALENDAR_TEXT.add}</span>)}
    </div>;
}

/** Легенда типов и фильтр «Только сроки»; в заглушке чанка фильтр — неактивная копия того же размера. */
export function CalendarLegend({ onlyDeadlines = false, onToggleDeadlines }: {
    onlyDeadlines?: boolean;
    onToggleDeadlines?: () => void;
}) {
    return <div className="cal-legend">
        <span className="cal-legend__item">
            <span className="cal-legend__dot cal-legend__dot--deadline" style={{ background: DEADLINE_COLOR }} />
            {DEADLINE_LABEL}
        </span>
        {(Object.entries(EVENT_TYPE_LABELS) as [string, string][]).map(([key, label]) => (
            <span key={key} className="cal-legend__item">
                <span className="cal-legend__dot" style={{ background: EVENT_TYPE_COLORS[Number(key) as EventType] }} />
                {label}
            </span>
        ))}
        {onToggleDeadlines
            ? <button type="button" className="cal-legend__filter" aria-pressed={onlyDeadlines} onClick={onToggleDeadlines}>
                {CALENDAR_TEXT.onlyDeadlines}
            </button>
            : <span className="cal-legend__filter cal-control--skeleton" aria-hidden="true">{CALENDAR_TEXT.onlyDeadlines}</span>}
    </div>;
}

/** Календарь и боковая колонка (ближайший срок): на широком экране рядом, на узком колонка сверху. */
export function CalendarLayout({ aside, children }: { aside: ReactNode; children: ReactNode }) {
    return <div className="cal-layout">
        <div className="cal-layout__main">{children}</div>
        <aside className="cal-layout__aside" aria-label={CALENDAR_TEXT.nearestTitle}>{aside}</aside>
    </div>;
}

/** Ближайший срок до загрузки: та же геройская панель с местом под название, дату и кнопку. */
export function NearestDeadlineSkeleton() {
    return <SkeletonRegion className="hero-panel cal-nearest" label={CALENDAR_TEXT.nearestLoading}>
        <p className="hero-panel__kicker">{CALENDAR_TEXT.nearestTitle}</p>
        <p className="hero-panel__title cal-nearest__title"><Skeleton text width="70%" /></p>
        <p className="hero-panel__sub"><Skeleton text width="55%" /></p>
        <span className="hero-panel__primary cal-nearest__action cal-control--skeleton" aria-hidden="true">{CALENDAR_TEXT.openWork}</span>
    </SkeletonRegion>;
}

/** Месяц на компьютере до загрузки чанка с DayPicker: подпись, дни недели и 6 недель тех же размеров. */
export function DesktopCalendarSkeleton() {
    const today = new Date();
    return <SkeletonRegion className="cal-card desktop-calendar" label={CALENDAR_TEXT.loading}>
        <div className="cal-skeleton__caption"><Skeleton text width={120} /></div>
        <div className="cal-skeleton__weekdays">{WEEKDAYS.map(day => <span key={day}>{day}</span>)}</div>
        <div className="cal-skeleton__grid">
            {monthGrid(today, true).map(({ date, outside }) => (
                <div key={date.toISOString()}
                    className={`cal-day cal-skeleton__cell${outside ? ' cal-day--out' : ''}${sameDay(date, today) ? ' cal-day--today' : ''}`}>
                    <div className="cal-day__content">
                        <span className="cal-day__num">{date.getDate()}</span>
                        <Skeleton height={20} />
                    </div>
                </div>
            ))}
        </div>
    </SkeletonRegion>;
}

/** Телефонный календарь до загрузки чанка: панель, кнопки и три месяца с тем же числом недель. */
export function MobileCalendarSkeleton() {
    const first = new Date();
    return <SkeletonRegion className="mobile-calendar" label={CALENDAR_TEXT.loading}>
        <div className="mobile-calendar__toolbar">
            <h3>{CALENDAR_TEXT.mobileToolbar}</h3>
            <span className="mobile-calendar__ghost">{CALENDAR_TEXT.today}</span>
        </div>
        <span className="mobile-calendar__more mobile-calendar__ghost-block">{CALENDAR_TEXT.previousMonths}</span>
        <div className="mobile-calendar__skeleton-months">
            {Array.from({ length: MOBILE_MONTHS }, (_, i) => {
                const month = new Date(first.getFullYear(), first.getMonth() + i, 1);
                return <div key={i} className="mobile-calendar__skeleton-month">
                    <div className="mobile-calendar__skeleton-caption"><Skeleton text width={130} /></div>
                    <div className="mobile-calendar__skeleton-grid">
                        {WEEKDAYS.map(day => <span key={day} className="mobile-calendar__skeleton-weekday">{day}</span>)}
                        {monthGrid(month, false).map(({ date, outside }) => (
                            <span key={date.toISOString()} className="mobile-calendar__skeleton-day">{outside ? '' : date.getDate()}</span>
                        ))}
                    </div>
                </div>;
            })}
        </div>
        <span className="mobile-calendar__more mobile-calendar__ghost-block">{CALENDAR_TEXT.nextMonths}</span>
    </SkeletonRegion>;
}
