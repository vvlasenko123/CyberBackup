/** Строки экрана профиля и модалки редактирования. */
export const PROFILE_TEXT = {
    pageLabel: 'Профиль',
    fallbackName: 'Пользователь',
    avatarAlt: (name: string) => `Фото: ${name}`,
    since: (date: string) => `На платформе с ${date}`,
    edit: 'Редактировать',
    loadErrorTitle: 'Не удалось загрузить профиль',
    loadErrorHint: 'Проверьте подключение к интернету и повторите.',
    retry: 'Повторить',
    saved: 'Профиль сохранён',

    statsTitle: 'Статистика',
    statsLoading: 'Загрузка статистики',
    demoChip: 'Демо-данные',
    demoHint: 'Сервер недоступен — показан пример данных',
    points: 'Баллы',
    labs: 'Лабораторные',
    labsDone: 'выполнено',
    rank: 'Место в группе',
    rankUnavailable: 'рейтинг недоступен',
    courseProgress: 'Прогресс курса',
    noData: 'нет данных',
    outOf: (total: number) => `из ${total}`,

    recentTitle: 'Последние работы',
    recentLoading: 'Загрузка работ',
    allProgress: 'Весь прогресс',
    noLabs: 'Пока нет начатых лабораторных',

    aboutTitle: 'О себе',
    aboutEmpty: 'Расскажите о себе — это увидят преподаватели и одногруппники',
    profileLoading: 'Загрузка профиля',

    contactsTitle: 'Контакты',
    contactsLoading: 'Загрузка контактов',
    email: 'Email',
    telegram: 'Telegram',
    phone: 'Телефон',
    notSet: 'Не указан',

    securityTitle: 'Безопасность',
    password: 'Пароль',
    changePassword: 'Сменить',

    modalTitle: 'Редактирование профиля',
    close: 'Закрыть',
    uploadPhoto: 'Загрузить фото',
    replacePhoto: 'Заменить фото',
    deletePhoto: 'Удалить фото',
    photoFileLabel: 'Файл фото профиля',
    photoSavedImmediately: 'Фото сохраняется сразу',
    photoUploading: (percent: number) => `Загрузка… ${percent}%`,
    photoUploadingLabel: 'Загрузка фото',
    photoDeleting: 'Удаление…',
    photoUpdated: 'Фото обновлено',
    photoDeleted: 'Фото удалено',
    fullName: 'ФИО',
    fullNameHint: 'Меняет администратор',
    emailHint: 'Используется для входа',
    phonePlaceholder: '+7 (900) 123-45-67',
    telegramPlaceholder: '@username',
    aboutPlaceholder: 'Чем занимаетесь, что интересно в кибербезопасности',
    aboutCounter: (count: number, max: number) => `${count} из ${max} символов`,
    fixField: 'Исправьте отмеченное поле и сохраните ещё раз',
    saveFailed: (reason: string) => `Не удалось сохранить: ${reason.charAt(0).toLowerCase()}${reason.slice(1)}. Введённые данные не потеряны`,
    cancel: 'Отмена',
    save: 'Сохранить',
    saving: 'Сохранение…',
} as const;

export const ROLE_LABEL: Record<string, string> = {
    student: 'Студент',
    teacher: 'Преподаватель',
    admin: 'Администратор',
};

/** Инициалы для аватара без фото: первые буквы двух первых слов имени. */
export const getInitials = (name: string) =>
    name
        .split(/\s+/)
        .filter(Boolean)
        .slice(0, 2)
        .map(part => part[0].toUpperCase())
        .join('') || '?';
