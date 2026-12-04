import { COPY_LIMITS } from './labLifecycleApi';

export type LabAction = 'archive' | 'unarchive' | 'delete';

/** Тексты модалок переноса и архива (CB-21). */
export const COPY_TEXT = {
    titleSingle: 'Скопировать в новый период',
    titleBulk: (count: number) => `Скопировать работы: ${count}`,
    description: 'Перенесутся условие, подсказки, баллы, стенд и настройки флага. Сдачи, попытки и оценки останутся в исходной работе.',
    name: 'Название копии',
    namePlaceholder: (title: string, label: string) => `${title} (${label.trim() || 'копия'})`,
    period: 'Подпись периода',
    periodHint: 'Например, 2027/28 — добавится к названию в скобках',
    deadline: 'Срок сдачи',
    deadlineShift: 'Сдвинуть срок',
    deadlineDate: 'Новая дата',
    deadlineNone: 'Без срока',
    shiftDays: 'На сколько дней',
    shiftHalfYear: '+ полгода',
    shiftYear: '+ год',
    shiftHint: 'Работы без срока останутся без срока',
    date: 'Дата и время',
    publish: 'Опубликовать сразу',
    publishHint: 'Иначе копии появятся черновиками — студенты их не увидят',
    secret: 'Секрет персонального флага',
    secretNew: 'Новый — флаги прошлого периода не подойдут',
    secretKeep: 'Тот же — стенд не нужно перенастраивать',
    cancel: 'Отмена',
    submit: 'Скопировать',
    submitting: 'Копируем…',
    done: 'Готово',
    openCopy: 'Открыть копию',
    fallback: 'Не удалось скопировать. Повторите попытку',
    successSingle: (title: string) => `Создана копия «${title}»`,
    published: 'Опубликована — студенты выбранных групп её видят',
    draft: 'Сохранена черновиком — опубликуйте, когда будете готовы',
    deadlineValue: (value: string) => `Срок: ${value}`,
    noDeadline: 'Без срока сдачи',
    bulkSummary: (copied: number, failed: number) => `Скопировано: ${copied}. Ошибок: ${failed}`,
    bulkFailedTitle: 'Не скопированы',
    unknownSource: 'Работа недоступна',
    errors: {
        shift: `Сдвиг — целое число от 1 до ${COPY_LIMITS.maxShiftDays} дней`,
        dateRequired: 'Выберите дату',
        datePast: 'Дата уже прошла — выберите будущую',
        period: `Подпись — до ${COPY_LIMITS.maxPeriodLabel} символов`,
        name: `Название — до ${COPY_LIMITS.maxTitle} символов`,
        groups: 'Выберите хотя бы одну группу или «Все группы»',
    },
} as const;

export const LAB_ACTION_TEXT: Record<LabAction, { title: string; body: (title: string) => string; confirm: string; busy: string; fallback: string }> = {
    archive: {
        title: 'Отправить в архив?',
        body: title => `«${title}» пропадёт у студентов и из новых назначений. Отчёты, оценки и ведомость сохранятся. Вернуть работу можно в любой момент.`,
        confirm: 'В архив',
        busy: 'Архивируем…',
        fallback: 'Не удалось отправить работу в архив. Повторите попытку',
    },
    unarchive: {
        title: 'Вернуть из архива?',
        body: title => `«${title}» снова появится в списке. Если работа опубликована, её увидят студенты назначенных групп.`,
        confirm: 'Вернуть',
        busy: 'Возвращаем…',
        fallback: 'Не удалось вернуть работу из архива. Повторите попытку',
    },
    delete: {
        title: 'Удалить работу?',
        body: title => `Если по «${title}» нет сдач и попыток, она удалится навсегда. Если есть — останется в архиве, а отчёты и оценки сохранятся.`,
        confirm: 'Удалить',
        busy: 'Удаляем…',
        fallback: 'Не удалось удалить работу. Повторите попытку',
    },
};

const dateFormat = new Intl.DateTimeFormat('ru-RU', { dateStyle: 'medium', timeStyle: 'short' });
export const formatDeadline = (iso: string) => dateFormat.format(new Date(iso));
