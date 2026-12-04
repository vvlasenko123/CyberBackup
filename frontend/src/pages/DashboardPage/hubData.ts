import { useApiResource, type ApiResource } from '../../hooks/useApiResource';
import type { HubLab, TeacherLab } from '../../features/dashboard/nextSteps';
import { REVIEW_SUMMARY_URL, type ReviewSummary } from '../../features/review/reviewApi';

/**
 * Данные главной: каждый блок грузится один раз и независимо (свои загрузка, ошибка, повтор),
 * запросы идут параллельно и отменяются при уходе со страницы (useApiResource).
 */
export interface Paged<T> { items: T[]; totalCount: number }

export interface TeacherQuestion {
    id: string;
    studentFullName: string;
    groupName?: string | null;
    laboratoryTitle?: string | null;
    description: string;
    createdAtUtc: string;
}

export const HUB_ERRORS = {
    labs: 'Не удалось загрузить ваши работы. Проверьте соединение и попробуйте снова.',
    summary: 'Не удалось посчитать работы в очереди. Проверьте соединение и попробуйте снова.',
    questions: 'Не удалось загрузить вопросы. Попробуйте снова.',
    teacherLabs: 'Не удалось загрузить ваши работы. Попробуйте снова.',
} as const;

/** Сроки и статусы работ студента: один запрос для «Дальше» и колонки сроков. */
export const useStudentHubLabs = () => useApiResource<Paged<HubLab>>('/public/api/v1/laboratories?page=1&pageSize=100', HUB_ERRORS.labs);

export interface TeacherHubData {
    summary: ApiResource<ReviewSummary>;
    questions: ApiResource<Paged<TeacherQuestion>>;
    labs: ApiResource<Paged<TeacherLab>>;
}

export function useTeacherHubData(): TeacherHubData {
    return {
        summary: useApiResource<ReviewSummary>(REVIEW_SUMMARY_URL, HUB_ERRORS.summary),
        questions: useApiResource<Paged<TeacherQuestion>>('/public/api/v1/teacher/questions?status=0&page=1&pageSize=5', HUB_ERRORS.questions),
        labs: useApiResource<Paged<TeacherLab>>('/public/api/v1/teacher/laboratories?page=1&pageSize=100', HUB_ERRORS.teacherLabs),
    };
}
