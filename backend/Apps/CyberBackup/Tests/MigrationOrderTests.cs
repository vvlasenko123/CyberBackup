using Infrastructure.Database.Migrations;
using Infrastructure.Database.Migrations.Contracts;

namespace Tests;

/// <summary>
/// Ручное применение миграций идёт в том же порядке, что и при старте сервиса:
/// по числу после последнего «_», при равных номерах — в порядке регистрации.
/// </summary>
public sealed class MigrationOrderTests
{
    [Fact]
    public void Migrations_are_sorted_by_number_with_registration_order_for_ties()
    {
        // Регистрация намеренно не по порядку; две миграции с одинаковым номером.
        // Старт сервиса и ручное применение берут порядок из MigrationOrdering (через MigrationRunner);
        // пропуск применённых и блокировку проверяет Api.Tests/MigrationLockPostgresTests на PostgreSQL
        IDatabaseMigration[] registered =
        [
            new RecordingMigration("AddC_202603010001", []),
            new RecordingMigration("AddA_202601010001", []),
            new RecordingMigration("AddSecondB_202602010001", []),
            new RecordingMigration("AddFirstB_202602010001", []),
        ];

        var ordered = MigrationOrdering.Order(registered).Select(x => x.Id);

        Assert.Equal(["AddA_202601010001", "AddSecondB_202602010001", "AddFirstB_202602010001", "AddC_202603010001"], ordered);
    }

    [Fact]
    public void Migration_without_number_is_rejected()
    {
        Assert.Throws<InvalidOperationException>(() => MigrationOrdering.Order([new RecordingMigration("Broken", [])]));
    }

    private sealed class RecordingMigration(string id, List<string> applied) : IDatabaseMigration
    {
        public string Id => id;

        public Task MigrateUp(CancellationToken cancellationToken)
        {
            applied.Add(id);
            return Task.CompletedTask;
        }

        public Task MigrateDown(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
