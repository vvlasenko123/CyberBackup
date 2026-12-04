namespace Application.DTO.Questions;

/// <summary>
/// Запрос ответа преподавателя на вопрос
/// </summary>
public sealed record ReplyToQuestionRequest
{
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyCollection<QuestionAttachmentDto> Attachments { get; init; } = [];
    public string Content { get; init; } = string.Empty;

    /// <summary>
    /// Ключ идемпотентности из заголовка Idempotency-Key (не из тела): повтор с тем же ключом не создаёт второе сообщение
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? IdempotencyKey { get; init; }
}
