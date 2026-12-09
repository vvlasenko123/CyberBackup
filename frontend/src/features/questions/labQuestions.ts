/** Параметр списка вопросов: вопросы по одной работе (`/questions?labId=…`), как у формы создания вопроса. */
export const LAB_QUESTIONS_PARAM = 'labId';

/** Адрес списка вопросов по работе; название передаётся в state, чтобы подписать фильтр до загрузки. */
export function labQuestionsPath(labId: string): string {
    return `/questions?${LAB_QUESTIONS_PARAM}=${encodeURIComponent(labId)}`;
}

export type LabQuestionsState = { labTitle?: string } | null;
