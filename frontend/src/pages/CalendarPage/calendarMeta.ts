// Типы событий, цвета и строки календаря — общие для страницы и её скелетона (заглушки ленивого чанка)
export type EventType = 0 | 1 | 2 | 3 | 4;

export const EVENT_TYPE_LABELS: Record<EventType, string> = {
    0: 'Лекция',
    1: 'Вебинар',
    2: 'Экзамен',
    3: 'Лабораторная',
    4: 'Другое',
};

export const EVENT_TYPE_COLORS: Record<EventType, string> = {
    0: '#027ef2', // Лекция — синий
    1: '#22c55e', // Вебинар — зелёный
    2: '#ef4444', // Экзамен — красный
    3: '#f97316', // Лабораторная — оранжевый
    4: '#8b5cf6', // Другое — фиолетовый
};

/** Сроки сдачи работ (С11, макет m14) — отдельный тип записи календаря, появляются сами из работ. */
export const DEADLINE_COLOR = '#FACC15';
export const DEADLINE_LABEL = 'Срок сдачи';

export const CALENDAR_TEXT = {
    title: 'Расписание',
    add: '+ Добавить событие',
    loading: 'Загрузка расписания',
    loadError: 'Не удалось загрузить расписание. Проверьте соединение и попробуйте снова.',
    mobileToolbar: 'Календарь',
    today: 'Сегодня',
    previousMonths: 'Показать предыдущие месяцы',
    nextMonths: 'Показать следующие месяцы',
    dayEmpty: 'На этот день событий нет',
    createOnDay: '+ Событие на эту дату',
    onlyDeadlines: 'Только сроки',
    deadlineTitle: (title: string) => `Срок: ${title}`,
    deadlinesError: 'Сроки работ не загрузились. События календаря видны, сроки появятся после повтора.',
    nearestTitle: 'Ближайший срок',
    nearestLoading: 'Загрузка ближайшего срока',
    nearestEmpty: 'Ближайших сроков нет',
    nearestEmptyHint: 'Когда работе назначат срок, он появится здесь и в календаре.',
    openWork: 'Открыть работу',
    explainTitle: 'Сроки сами в календаре',
    explainText: 'Сроки назначенных работ появляются автоматически и меняются вместе с работой. Видны только ваши.',
} as const;

/** Сколько месяцев телефонный календарь показывает сразу (MobileCalendar). */
export const MOBILE_MONTHS = 3;

/** Дни сетки месяца с понедельника, как у DayPicker: 6 недель (fixedWeeks) или только нужные. */
export function monthGrid(month: Date, fixedWeeks: boolean) {
    const first = new Date(month.getFullYear(), month.getMonth(), 1);
    const offset = (first.getDay() + 6) % 7;
    const daysInMonth = new Date(month.getFullYear(), month.getMonth() + 1, 0).getDate();
    const weeks = fixedWeeks ? 6 : Math.ceil((offset + daysInMonth) / 7);
    return Array.from({ length: weeks * 7 }, (_, i) => {
        const date = new Date(first.getFullYear(), first.getMonth(), 1 - offset + i);
        return { date, outside: date.getMonth() !== first.getMonth() };
    });
}

const WEEKDAY_FORMAT = new Intl.DateTimeFormat('ru-RU', { weekday: 'short' });
/** Короткие дни недели с понедельника (пн … вс) в локали ru-RU. */
export const WEEKDAYS = Array.from({ length: 7 }, (_, i) => WEEKDAY_FORMAT.format(new Date(2024, 0, 1 + i)));
