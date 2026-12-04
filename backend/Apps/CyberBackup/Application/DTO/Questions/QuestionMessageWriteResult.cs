namespace Application.DTO.Questions;

/// <summary>
/// Итог записи сообщения переписки
/// </summary>
public enum QuestionMessageWriteResult
{
    /// <summary>Сообщение и вложения записаны</summary>
    Saved,

    /// <summary>Вопрос не найден, недоступен или закрыт — ничего не записано</summary>
    NotFound,

    /// <summary>Повтор уже принятой отправки с тем же ключом идемпотентности — ничего не записано</summary>
    Duplicate
}
