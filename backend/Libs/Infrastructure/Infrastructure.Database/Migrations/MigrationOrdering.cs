using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Database.Migrations;

/// <summary>
/// Единый порядок применения миграций для старта сервиса и ручного применения
/// </summary>
public static class MigrationOrdering
{
    /// <summary>
    /// Отсортировать по числу после последнего «_» в <see cref="IDatabaseMigration.Id"/>;
    /// при равных номерах сохраняется порядок регистрации (сортировка устойчивая)
    /// </summary>
    /// <exception cref="InvalidOperationException">Имя миграции без числового номера</exception>
    public static IReadOnlyList<IDatabaseMigration> Order(IEnumerable<IDatabaseMigration> migrations) =>
        migrations
            .Select(migration => (Migration: migration, Order: GetOrder(migration.Id)))
            .ToList()
            .OrderBy(x => x.Order)
            .Select(x => x.Migration)
            .ToList();

    /// <summary>
    /// Получить порядок миграции из названия
    /// </summary>
    public static long GetOrder(string migrationId)
    {
        var separatorIndex = migrationId.LastIndexOf('_');

        if (separatorIndex < 0)
        {
            throw new InvalidOperationException($"Некорректное имя миграции: {migrationId}");
        }

        var orderText = migrationId[(separatorIndex + 1)..];

        if (!long.TryParse(orderText, out var order))
        {
            throw new InvalidOperationException($"Некорректный порядок миграции: {migrationId}");
        }

        return order;
    }
}
