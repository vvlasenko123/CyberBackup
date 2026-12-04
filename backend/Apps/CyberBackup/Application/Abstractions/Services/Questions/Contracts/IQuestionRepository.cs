using Application.DTO.Laboratories;
using Application.DTO.Questions;

namespace Application.Abstractions.Services.Questions.Contracts;

/// <summary>
/// Репозиторий вопросов
/// </summary>
public interface IQuestionRepository
{
    /// <summary>Список вопросов студента</summary>
    Task<IReadOnlyCollection<QuestionListItemDto>> GetMyQuestionsAsync(Guid studentId, CancellationToken ct);

    /// <summary>Страница вопросов студента, новые выше</summary>
    Task<Application.DTO.Laboratories.PagedResultDto<QuestionListItemDto>> GetMyQuestionsPageAsync(Guid studentId, Application.DTO.PageQuery page, CancellationToken ct);

    /// <summary>Детали вопроса (студент видит только свой)</summary>
    Task<QuestionDetailDto?> GetQuestionDetailAsync(Guid questionId, Guid requesterId, CancellationToken ct);

    /// <summary>Детали вопроса (преподаватель)</summary>
    Task<QuestionDetailDto?> GetQuestionDetailForTeacherAsync(Guid questionId, Guid teacherId, bool includeAll, CancellationToken ct);

    /// <summary>Создать вопрос; null — работа <see cref="CreateQuestionRequest.LaboratoryId"/> студенту недоступна</summary>
    Task<CreatedQuestionDto?> CreateQuestionAsync(Guid studentId, CreateQuestionRequest request, CancellationToken ct);

    /// <summary>Закрыть вопрос (студент закрывает свой)</summary>
    Task<bool> CloseQuestionAsync(Guid questionId, Guid studentId, CancellationToken ct);

    /// <summary>Список вопросов для преподавателя (его группы)</summary>
    Task<PagedResultDto<TeacherQuestionListItemDto>> GetTeacherQuestionsAsync(GetTeacherQuestionsRequest request, Guid teacherId, bool includeAll, CancellationToken ct);

    /// <summary>Добавить сообщение от преподавателя</summary>
    Task<(QuestionMessageWriteResult Result, Guid StudentId)> ReplyToQuestionAsync(Guid questionId, Guid teacherId, bool includeAll, ReplyToQuestionRequest request, CancellationToken ct);

    /// <summary>Студент отправляет сообщение в открытый вопрос</summary>
    Task<QuestionMessageWriteResult> SendStudentMessageAsync(Guid questionId, Guid studentId, ReplyToQuestionRequest request, CancellationToken ct);

    /// <summary>Отправка с этим ключом идемпотентности уже принята (в пределах срока хранения ключа)</summary>
    Task<bool> IsMessageRequestKnownAsync(Guid authorId, string idempotencyKey, CancellationToken ct);

    /// <summary>Закрыть вопрос (преподаватель)</summary>
    Task<bool> CloseQuestionByTeacherAsync(Guid questionId, Guid teacherId, bool includeAll, CancellationToken ct);

    /// <summary>Список уникальных названий лаб из вопросов (для фильтра)</summary>
    Task<IReadOnlyCollection<string>> GetLaboratoryTitlesAsync(Guid teacherId, bool includeAll, CancellationToken ct);

    /// <summary>ID преподавателей, у которых студент находится в группе</summary>
    Task<IReadOnlyCollection<Guid>> GetTeacherIdsForStudentAsync(Guid studentId, CancellationToken ct);
}
