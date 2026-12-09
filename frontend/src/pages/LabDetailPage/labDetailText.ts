import { plural } from '../../features/labs/labStatus';

/** Строки мобильной карточки работы и подтверждения подсказки (CB-23, макет 121; разбор концепции С5). */
export const LAB_MOBILE_TEXT = {
    back: 'Лабораторные',
    points: (n: number) => `${n} ${plural(n, ['балл', 'балла', 'баллов'])}`,
    block: (name: string) => `Блок ${name}`,
    flagAccepted: 'Флаг принят',
    pointsEarned: (n: number) => `${n} ${plural(n, ['балл', 'балла', 'баллов'])} начислено`,
    reportPending: 'Отчёт на проверке',
    reportPendingHint: 'Результат появится после проверки преподавателем.',
    reportRevision: 'Нужны правки',
    teacherComment: 'Комментарий преподавателя',
    reportRevisionHint: 'Комментарий преподавателя — на странице отчёта: откройте её кнопкой внизу экрана.',
    reportAccepted: 'Отчёт принят',
    task: 'Задание',
    goal: 'Цель',
    legend: 'Легенда',
    stand: 'Учебный стенд',
    standUrl: 'Адрес стенда',
    login: 'Логин',
    password: 'Пароль',
    credentials: 'Учётные данные',
    hints: 'Подсказки',
    openHint: (n: number) => `Открыть подсказку ${n}`,
    hintTitle: (n: number, title: string | null) => (title ? `Подсказка ${n}. ${title}` : `Подсказка ${n}`),
    hintFree: 'бесплатно',
    hintPenalty: (n: number) => `−${n} ${plural(n, ['балл', 'балла', 'баллов'])}`,
    opening: 'Открываем…',
    flag: 'Сдача флага',
    ask: 'Задать вопрос преподавателю',
    myQuestions: 'Мои вопросы по этой работе',
    upload: 'Загрузить отчёт',
    uploadFix: 'Загрузить исправленную версию',
    openReport: 'Открыть отчёт',
    deadlinePassed: (date: string) => `Срок сдачи прошёл ${date}. Напишите преподавателю.`,
} as const;

export const HINT_CONFIRM_TEXT = {
    title: 'Открыть подсказку?',
    body: (n: number, penalty: number) =>
        `Подсказка ${n} снимет ${penalty} ${plural(penalty, ['балл', 'балла', 'баллов'])} с результата за эту работу. Вернуть баллы будет нельзя.`,
    confirm: (penalty: number) => `Открыть за −${penalty}`,
    cancel: 'Не открывать',
    busy: 'Открываем…',
    failed: 'Не удалось открыть подсказку. Проверьте соединение и попробуйте ещё раз.',
} as const;

/**
 * Логин и пароль из свободного поля «Учётные данные»: «guest / guest», «guest:guest»,
 * «логин: guest, пароль: guest». Если формат не узнан — показываем строку целиком.
 */
export function parseCredentials(raw: string): { login: string; password: string } | null {
    const text = raw.trim();
    const labelled = text.match(/(?:логин|login|user(?:name)?)\s*[:=]?\s*(\S+?)[,;]?\s+(?:пароль|password|pass)\s*[:=]?\s*(\S+)$/i);
    if (labelled) return { login: labelled[1], password: labelled[2] };
    const pair = text.match(/^([^\s/:]+)\s*[/:]\s*([^\s/]\S*)$/);
    if (pair) return { login: pair[1], password: pair[2] };
    return null;
}

/** Комментарий к правкам: показывается на карточке работы, пока отчёт ждёт исправления (reportStatus 3). */
export function revisionCommentOf(lab: { reportStatus: number; report?: { teacherComment?: string | null } | null }): string | null {
    const comment = lab.report?.teacherComment?.trim();
    return lab.reportStatus === 3 && comment ? comment : null;
}
