export const FOREIGN_TEXT = {
    title: 'Сдачи чужого флага',
    hint: 'Студент прислал персональный флаг другого студента этой работы. Попытка отклонена как неверная.',
    loading: 'Загружаем сдачи чужого флага…',
    empty: 'Чужих флагов не сдавали.',
    error: 'Не удалось загрузить сдачи чужого флага.',
    retry: 'Повторить',
    more: 'Показать ещё',
    loadingMore: 'Загружаем…',
    submitted: 'сдал(а) флаг студента',
    unknownOwner: 'удалённого пользователя',
} as const;

const dateFormat = new Intl.DateTimeFormat('ru-RU', { dateStyle: 'medium', timeStyle: 'short' });

export const formatAttemptDate = (iso: string) => dateFormat.format(new Date(iso));
