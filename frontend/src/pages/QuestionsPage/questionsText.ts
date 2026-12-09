// Строки списка вопросов, общие для страницы и её скелетона (заглушка ленивого чанка — routes/RouteFallbacks)
export const QUESTIONS_TEXT = {
    loading: 'Загрузка вопросов',
    ask: 'Задать вопрос',
    back: 'Назад к вопросам',
    allStatuses: 'Все статусы',
    allLabs: 'Все лабораторные',
    statusFilterLabel: 'Статус',
    labFilterLabel: 'Лабораторная',
    labFilterOn: (title: string) => `Вопросы по работе «${title}»`,
    labFilterOnUnknown: 'Вопросы по выбранной работе',
    showAll: 'Показать все',
    emptyForLab: 'По этой работе вопросов пока нет. Задайте первый.',
    emptyForLabTeacher: 'По этой работе студенты пока ничего не спрашивали.',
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
