namespace Infrastructure.Repositories;

/// <summary>
/// Одно правило видимости работы для студента. Работа, назначенная группам, видна студентам этих групп;
/// работа «для всех групп» видна только студентам групп, которые ведёт её автор. Правило используют список,
/// карточка, подсказки, флаг, загрузка отчёта, вопрос, форум, сроки и лидерборд — иначе студент видел бы
/// в календаре и открывал по ссылке работу чужого преподавателя, которой нет в его списке.
/// </summary>
internal static class LaboratoryVisibilitySql
{
    /// <summary>
    /// Условие на строку <c>lw</c> (<c>laboratory_works</c>) для студента из параметра <c>@StudentId</c>.
    /// Публикация, удаление и архив проверяются отдельно в каждом запросе.
    /// </summary>
    public const string VisibleToStudent = """
        (CASE WHEN lw.restrict_to_groups
            THEN EXISTS (
                SELECT 1 FROM laboratory_groups vis_lg
                JOIN user_groups vis_ug ON vis_ug.group_id = vis_lg.group_id
                WHERE vis_lg.laboratory_work_id = lw.id AND vis_ug.user_id = @StudentId)
            ELSE EXISTS (
                SELECT 1 FROM user_groups vis_ug
                JOIN teacher_groups vis_tg ON vis_tg.group_id = vis_ug.group_id
                WHERE vis_ug.user_id = @StudentId AND vis_tg.teacher_id = lw.created_by_teacher_id)
        END)
        """;

    /// <summary>То же условие для студента из параметра <c>@UserId</c> (сроки, форум).</summary>
    public const string VisibleToUser = """
        (CASE WHEN lw.restrict_to_groups
            THEN EXISTS (
                SELECT 1 FROM laboratory_groups vis_lg
                JOIN user_groups vis_ug ON vis_ug.group_id = vis_lg.group_id
                WHERE vis_lg.laboratory_work_id = lw.id AND vis_ug.user_id = @UserId)
            ELSE EXISTS (
                SELECT 1 FROM user_groups vis_ug
                JOIN teacher_groups vis_tg ON vis_tg.group_id = vis_ug.group_id
                WHERE vis_ug.user_id = @UserId AND vis_tg.teacher_id = lw.created_by_teacher_id)
        END)
        """;

    /// <summary>
    /// То же условие для студента из выражения SQL (например, столбца внешнего запроса).
    /// Выражение — только константный фрагмент из кода, не данные пользователя.
    /// </summary>
    public static string VisibleTo(string studentIdExpression) => VisibleToStudent.Replace("@StudentId", studentIdExpression);

    /// <summary>
    /// Условие на строку <c>lw</c> для группы из параметра <c>@GroupId</c>: назначена группе или открыта всем,
    /// а автор ведёт эту группу.
    /// </summary>
    public const string VisibleToGroup = """
        (CASE WHEN lw.restrict_to_groups
            THEN EXISTS (
                SELECT 1 FROM laboratory_groups vis_lg
                WHERE vis_lg.laboratory_work_id = lw.id AND vis_lg.group_id = @GroupId)
            ELSE EXISTS (
                SELECT 1 FROM teacher_groups vis_tg
                WHERE vis_tg.group_id = @GroupId AND vis_tg.teacher_id = lw.created_by_teacher_id)
        END)
        """;
}
