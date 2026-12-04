import { AuthorRole } from '../../features/forum/forumApi';

/** Строки интерфейса форума. */
export const FORUM_TEXT = {
    lead: 'Вопросы и разборы для всех: студенты и преподаватели отвечают вместе.',
    listLoading: 'Загружаем темы',
    newTopic: 'Новая тема',
    searchLabel: 'Поиск по заголовку',
    searchPlaceholder: 'Найти тему…',
    labFilterLabel: 'Лабораторная',
    allLabs: 'Все лабораторные',
    mine: 'Мои темы',
    statusLabel: 'Статус тем',
    statuses: { All: 'Все', Open: 'Без решения', Solved: 'Решённые' },
    listError: 'Не удалось загрузить темы. Проверьте соединение и попробуйте снова.',
    moreError: 'Не удалось загрузить следующие темы. Попробуйте снова.',
    more: 'Показать ещё',
    moreLoading: 'Загружаем…',
    emptyTitle: 'Здесь пока тихо',
    emptyText: 'Задайте вопрос по лабораторной или поделитесь находкой — ответят студенты и преподаватели.',
    emptyFilteredTitle: 'Ничего не нашлось',
    emptyFilteredText: 'Измените запрос или сбросьте фильтры.',
    resetFilters: 'Сбросить фильтры',
    solved: 'Решено',
    hidden: 'Скрыта',
    replies: (n: number) => `${n} ${plural(n, 'ответ', 'ответа', 'ответов')}`,
    labsUnavailable: 'Список лабораторных не загрузился — фильтр по работе пока недоступен.',
    backToList: 'Ко всем темам',
    topicError: 'Не удалось открыть тему. Проверьте соединение и попробуйте снова.',
    topicGone: 'Тема не найдена: её удалили или скрыли.',
    repliesTitle: 'Ответы',
    noReplies: 'Ответов пока нет — станьте первым.',
    repliesError: 'Не удалось загрузить ответы. Попробуйте снова.',
    moreReplies: 'Показать ещё ответы',
    acceptedTitle: 'Решение',
    accept: 'Отметить решением',
    unaccept: 'Снять отметку',
    hide: 'Скрыть',
    unhide: 'Вернуть',
    remove: 'Удалить',
    hiddenTopicNotice: 'Тема скрыта модератором: её видят только автор и модераторы, отвечать нельзя.',
    hiddenReply: 'Ответ скрыт модератором.',
    spoilerLocked: 'Спойлер: откроется после сдачи флага или окончания срока работы.',
    spoilerShow: 'Показать спойлер',
    spoilerHide: 'Скрыть спойлер',
    spoilerBadge: 'Спойлер',
    replyLabel: 'Ваш ответ',
    replyPlaceholder: 'Подскажите, как продвинуться, не раскрывая готовый флаг…',
    spoilerCheckbox: 'Ответ раскрывает решение — скрыть под спойлер',
    spoilerHint: 'Строка в формате флага всегда уходит под спойлер.',
    send: 'Ответить',
    sending: 'Отправляем…',
    replyEmpty: 'Напишите ответ.',
    replyError: 'Не удалось отправить ответ. Текст сохранён — попробуйте снова.',
    actionError: 'Не удалось выполнить действие. Попробуйте снова.',
    draftRestored: 'Восстановлен черновик.',
    confirmTitleTopic: 'Удалить тему?',
    confirmTitleReply: 'Удалить ответ?',
    confirmText: 'Её больше никто не увидит. Запись останется в журнале модерации.',
    confirmReplyText: 'Его больше никто не увидит. Запись останется в журнале модерации.',
    cancel: 'Отмена',
    createTitle: 'Новая тема',
    titleLabel: 'Заголовок',
    titlePlaceholder: 'Коротко: что не получается?',
    bodyLabel: 'Описание',
    bodyPlaceholder: 'Что делали, что ожидали и что получили. Без готовых флагов.',
    labLabel: 'Лабораторная (необязательно)',
    noLab: 'Без лабораторной',
    publish: 'Опубликовать',
    publishing: 'Публикуем…',
    createError: 'Не удалось создать тему. Текст сохранён — попробуйте снова.',
    titleTooShort: 'Заголовок — от 3 до 200 символов.',
    bodyRequired: 'Опишите вопрос.',
    flagInText: 'Уберите флаг: тему видят все. Решение можно дать ответом со спойлером.',
    publicNotice: 'Тему увидят все пользователи платформы. Личный вопрос преподавателю задайте в разделе «Вопросы».',
    counter: (n: number, max: number) => `${n.toLocaleString('ru-RU')} / ${max.toLocaleString('ru-RU')}`,
} as const;

function plural(n: number, one: string, few: string, many: string) {
    const rule = new Intl.PluralRules('ru-RU').select(n);
    return rule === 'one' ? one : rule === 'few' ? few : many;
}

const DATE_TIME = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });
const DATE_TIME_YEAR = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' });

export function formatForumDate(iso: string) {
    const date = new Date(iso);
    if (Number.isNaN(date.getTime())) return '';
    return date.getFullYear() === new Date().getFullYear() ? DATE_TIME.format(date) : DATE_TIME_YEAR.format(date);
}

export function roleLabel(role: AuthorRole): string | null {
    if (role === AuthorRole.Teacher) return 'Преподаватель';
    if (role === AuthorRole.Admin || role === AuthorRole.SuperAdmin) return 'Администратор';
    return null;
}

/** Черновики форума в localStorage: сбой хранилища (приватный режим Safari) не ломает форму. */
export const drafts = {
    read(key: string): string {
        try { return localStorage.getItem(key) ?? ''; } catch { return ''; }
    },
    write(key: string, value: string) {
        try {
            if (value) localStorage.setItem(key, value);
            else localStorage.removeItem(key);
        } catch { /* хранилище недоступно — черновик просто не сохраняется */ }
    },
};

export const replyDraftKey = (topicId: string) => `forum:reply-draft:${topicId}`;
export const TOPIC_DRAFT_KEY = 'forum:topic-draft';
