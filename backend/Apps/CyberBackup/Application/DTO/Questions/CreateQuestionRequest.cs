namespace Application.DTO.Questions;

/// <summary>
/// Запрос создания вопроса
/// </summary>
public sealed record CreateQuestionRequest
{
    /// <summary>Работа, к которой относится вопрос (С10). Если задана, название берётся из работы, а не из запроса</summary>
    public Guid? LaboratoryId { get; init; }
    /// <summary>Название без привязки (старые клиенты); при <see cref="LaboratoryId"/> игнорируется</summary>
    public string? LaboratoryTitle { get; init; }
    public string Description { get; init; } = string.Empty;
}

/// <summary>
/// Созданный вопрос и название работы, сохранённое вместе с ним
/// </summary>
public sealed record CreatedQuestionDto(Guid Id, string? LaboratoryTitle);
