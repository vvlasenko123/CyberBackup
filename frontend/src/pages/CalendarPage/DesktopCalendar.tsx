import { createContext, useContext, useEffect, useRef, useState } from 'react';
import type { MouseEvent } from 'react';
import { Day, DayPicker } from 'react-day-picker';
import type { DayProps } from 'react-day-picker';
import { ru } from 'react-day-picker/locale';
import { Link } from 'react-router-dom';
import { Skeleton } from '../../components/Skeleton/Skeleton';
import { plural } from '../../features/labs/labStatus';
import { CALENDAR_TEXT, DEADLINE_COLOR, DEADLINE_LABEL, EVENT_TYPE_LABELS } from './calendarMeta';
import type { CalendarEvent } from './CalendarPage';
import 'react-day-picker/style.css';
import './DesktopCalendar.css';

type Props = {
    events: CalendarEvent[];
    loading: boolean;
    canDelete: (event: CalendarEvent) => boolean;
    onDelete: (id: string, event: MouseEvent) => void;
    colors: Record<CalendarEvent['eventType'], string>;
};

type DayContext = Props & { onOpenDay: (date: Date) => void };

const EventsContext = createContext<DayContext | null>(null);

const MAX_DOTS = 3;
const time = (value: string) => new Date(value).toLocaleTimeString('ru-RU', { hour: '2-digit', minute: '2-digit' });
const dayTitle = (date: Date) => date.toLocaleDateString('ru-RU', { weekday: 'long', day: 'numeric', month: 'long' });
const sameDay = (value: string, date: Date) => new Date(value).toDateString() === date.toDateString();
const eventLabel = (event: CalendarEvent) => event.laboratoryId
    ? CALENDAR_TEXT.deadlineTitle(event.title)
    : `${time(event.startsAtUtc)} ${event.title}`;
const eventsOn = (events: CalendarEvent[], date: Date) => events
    .filter(event => sameDay(event.startsAtUtc, date))
    .sort((a, b) => Date.parse(a.startsAtUtc) - Date.parse(b.startsAtUtc));

const TEXT = {
    marker: (date: Date, count: number) =>
        `${date.toLocaleDateString('ru-RU', { day: 'numeric', month: 'long' })}: ${count} ${plural(count, ['событие', 'события', 'событий'])}, показать список`,
    dayList: (date: Date) => `События ${date.toLocaleDateString('ru-RU', { day: 'numeric', month: 'long' })}`,
    close: 'Закрыть список дня',
};

function EventDay(props: DayProps) {
    const context = useContext(EventsContext);
    if (!context) throw new Error('EventDay must be rendered inside DesktopCalendar');
    const { events, loading, canDelete, onDelete, colors, onOpenDay } = context;
    const dayEvents = eventsOn(events, props.day.date);
    const colorOf = (event: CalendarEvent) => event.laboratoryId ? DEADLINE_COLOR : colors[event.eventType];

    return <Day {...props}>
        <div className="cal-day__content">
            <span className="cal-day__num">{props.children}</span>
            {loading ? <Skeleton height={20} /> : <>
                <div className="cal-day__events">
                    {dayEvents.map(event => event.laboratoryId
                        ? <Link className="cal-event cal-event--deadline" key={event.id} to={`/labs/${event.laboratoryId}`}
                            style={{ borderLeftColor: DEADLINE_COLOR }}>
                            <span className="cal-event__text" title={CALENDAR_TEXT.deadlineTitle(event.title)}>
                                {CALENDAR_TEXT.deadlineTitle(event.title)}
                            </span>
                        </Link>
                        : <div className="cal-event" key={event.id} style={{ borderLeftColor: colors[event.eventType] }}>
                        <span className="cal-event__text" title={event.title}>
                            {time(event.startsAtUtc)} {event.title}
                        </span>
                        {canDelete(event) && <button
                            type="button"
                            className="cal-event__delete"
                            title="Удалить"
                            aria-label={`Удалить ${event.title}`}
                            onClick={e => onDelete(event.id, e)}
                        >×</button>}
                    </div>)}
                </div>
                {/* Узкая сетка (UI-28): вместо обрезанных подписей — цветные точки и число, полный список — по щелчку */}
                {dayEvents.length > 0 && (
                    <button type="button" className="cal-day__marker" title={dayEvents.map(eventLabel).join('\n')}
                        aria-label={TEXT.marker(props.day.date, dayEvents.length)} onClick={() => onOpenDay(props.day.date)}>
                        <span className="cal-day__dots" aria-hidden="true">
                            {dayEvents.slice(0, MAX_DOTS).map(event => (
                                <span key={event.id} className="cal-day__dot" style={{ background: colorOf(event) }} />
                            ))}
                        </span>
                        <span className="cal-day__count" aria-hidden="true">{dayEvents.length}</span>
                    </button>
                )}
            </>}
        </div>
    </Day>;
}

/** Список событий выбранного дня под сеткой — для узкой сетки, где в ячейке только маркер. */
function DayList({ date, events, canDelete, onDelete, colors, onClose }: Omit<Props, 'loading'> & { date: Date; onClose: () => void }) {
    const heading = useRef<HTMLHeadingElement>(null);
    useEffect(() => heading.current?.focus(), [date]);
    const dayEvents = eventsOn(events, date);
    return (
        <section className="cal-daylist" aria-labelledby="cal-daylist-title">
            <div className="cal-daylist__head">
                <h3 className="cal-daylist__title" id="cal-daylist-title" ref={heading} tabIndex={-1}>{dayTitle(date)}</h3>
                <button type="button" className="cal-daylist__close" aria-label={TEXT.close} onClick={onClose}>×</button>
            </div>
            {dayEvents.length === 0 ? <p className="cal-daylist__empty">{CALENDAR_TEXT.dayEmpty}</p> : (
                <ul className="cal-daylist__list" aria-label={TEXT.dayList(date)}>
                    {dayEvents.map(event => (
                        <li key={event.id} className="cal-daylist__item"
                            style={{ borderLeftColor: event.laboratoryId ? DEADLINE_COLOR : colors[event.eventType] }}>
                            <time className="cal-daylist__time" dateTime={event.startsAtUtc}>{time(event.startsAtUtc)}</time>
                            {event.laboratoryId
                                ? <Link className="cal-daylist__name cal-daylist__name--link" to={`/labs/${event.laboratoryId}`}>
                                    {CALENDAR_TEXT.deadlineTitle(event.title)}
                                </Link>
                                : <span className="cal-daylist__name">{event.title}</span>}
                            <span className="cal-daylist__type">{event.laboratoryId ? DEADLINE_LABEL : EVENT_TYPE_LABELS[event.eventType]}</span>
                            {canDelete(event) && <button type="button" className="cal-daylist__delete" aria-label={`Удалить ${event.title}`}
                                onClick={e => onDelete(event.id, e)}>×</button>}
                        </li>
                    ))}
                </ul>
            )}
        </section>
    );
}

export function DesktopCalendar(props: Props) {
    const [openDay, setOpenDay] = useState<Date | null>(null);
    return <EventsContext.Provider value={{ ...props, onOpenDay: setOpenDay }}>
        <div className="cal-card desktop-calendar" role={props.loading ? 'status' : undefined} aria-busy={props.loading || undefined} aria-label={props.loading ? 'Загрузка расписания' : undefined}>
            <DayPicker
                locale={ru}
                weekStartsOn={1}
                fixedWeeks
                showOutsideDays
                navLayout="around"
                components={{ Day: EventDay }}
                classNames={{ day: 'rdp-day cal-day', outside: 'cal-day--out', today: 'cal-day--today' }}
                labels={{ labelPrevious: () => 'Предыдущий месяц', labelNext: () => 'Следующий месяц' }}
            />
            {openDay && !props.loading && (
                <DayList date={openDay} events={props.events} canDelete={props.canDelete} onDelete={props.onDelete}
                    colors={props.colors} onClose={() => setOpenDay(null)} />
            )}
        </div>
    </EventsContext.Provider>;
}
