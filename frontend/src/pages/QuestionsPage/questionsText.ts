// Строки списка вопросов, общие для страницы и её скелетона (заглушка ленивого чанка — routes/RouteFallbacks)
export const QUESTIONS_TEXT = {
    loading: 'Загрузка вопросов',
    ask: 'Задать вопрос',
    back: 'Назад к вопросам',
    allStatuses: 'Все статусы',
    allLabs: 'Все лабораторные',
    statusFilterLabel: 'Статус',
    labFilterLabel: 'Лабораторная',
    searchPlaceholder: 'Поиск по студенту или тексту…',
    questionLoading: 'Загрузка вопроса',
    formLoading: 'Загрузка формы',
    createTitle: 'Задать вопрос',
    nameLabel: 'ФИО',
    labLabel: 'Лабораторная работа (необязательно)',
    descriptionLabel: 'Описание вопроса *',
    cancel: 'Отмена',
    send: 'Отправить',
} as const;

/** Карточек в скелетоне, пока длина списка неизвестна. */
export const QUESTION_SKELETON_ROWS = 5;
