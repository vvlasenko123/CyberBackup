using Api.Tests.Support;
using Application.DTO.Questions;
using Dapper;
using Domain.Questions.Enums;
using Infrastructure;
using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Connection.Partial;
using Infrastructure.Database.Migrations;
using Infrastructure.Database.Migrations.Contracts;
using Infrastructure.Database.Options;
using Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Сообщение переписки на настоящем PostgreSQL: ключ идемпотентности, параллельные повторы,
/// закрытый вопрос и отсутствие неполной записи (сообщение без вложений или наоборот).
/// </summary>
public sealed class QuestionMessagePostgresTests : IAsyncLifetime
{
    private readonly Guid _student = Guid.NewGuid();
    private readonly Guid _teacher = Guid.NewGuid();
    private readonly Guid _question = Guid.NewGuid();
    private readonly string _schema = "question_message_" + Guid.NewGuid().ToString("N");
    private string _adminConnection = string.Empty;
    private string _connection = string.Empty;
    private QuestionRepository _repository = null!;

    public async Task InitializeAsync()
    {
        _adminConnection = Environment.GetEnvironmentVariable(PostgresFactAttribute.ConnectionVariable) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(_adminConnection))
        {
            return;
        }

        await using (var admin = new NpgsqlConnection(_adminConnection))
        {
            await PostgresTestSchemas.CreateAsync(admin, _schema);
        }

        _connection = new NpgsqlConnectionStringBuilder(_adminConnection) { SearchPath = _schema }.ConnectionString;
        IAsyncDbConnection db = new PostgresConnection(Options.Create(new PostgresOptions { ConnectionString = _connection }));

        var services = new ServiceCollection();
        services.AddInfrastructure();
        services.AddSingleton(db);
        using (var provider = services.BuildServiceProvider())
        {
            foreach (var migration in MigrationOrdering.Order(provider.GetServices<IDatabaseMigration>()))
            {
                await migration.MigrateUp(CancellationToken.None);
            }
        }

        var groupId = Guid.NewGuid();
        await db.ExecuteAsync(
            """
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            VALUES (@Teacher, 'teacher@example.com', 'x', 'Преподаватель', 1, true, false, now(), now()),
                   (@Student, 'student@example.com', 'x', 'Студент', 0, true, false, now(), now());
            INSERT INTO groups (id, name, created_at) VALUES (@GroupId, 'РИ-1', now());
            INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc) VALUES (@Teacher, @GroupId, now());
            INSERT INTO user_groups (user_id, group_id) VALUES (@Student, @GroupId);
            INSERT INTO questions (id, student_id, laboratory_title, description, status, created_at_utc)
            VALUES (@Question, @Student, NULL, 'Вопрос', 0, now());
            """,
            new { Teacher = _teacher, Student = _student, GroupId = groupId, Question = _question },
            CancellationToken.None);

        _repository = new QuestionRepository(db);
    }

    public async Task DisposeAsync()
    {
        if (string.IsNullOrWhiteSpace(_adminConnection))
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(_adminConnection);
        await admin.ExecuteAsync($"DROP SCHEMA IF EXISTS {_schema} CASCADE");
    }

    [PostgresFact]
    public async Task Repeated_key_does_not_create_a_second_message_or_attachments()
    {
        var first = await _repository.SendStudentMessageAsync(_question, _student, Message("k-1"), CancellationToken.None);
        var repeat = await _repository.SendStudentMessageAsync(_question, _student, Message("k-1"), CancellationToken.None);

        Assert.Equal(QuestionMessageWriteResult.Saved, first);
        Assert.Equal(QuestionMessageWriteResult.Duplicate, repeat);
        Assert.Equal(1, await Count("question_replies"));
        Assert.Equal(1, await Count("question_attachments"));
        Assert.True(await _repository.IsMessageRequestKnownAsync(_student, "k-1", CancellationToken.None));
    }

    [PostgresFact]
    public async Task Parallel_retries_with_one_key_store_exactly_one_message()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
            _repository.SendStudentMessageAsync(_question, _student, Message("parallel"), CancellationToken.None)));

        Assert.Single(results, r => r == QuestionMessageWriteResult.Saved);
        Assert.Equal(5, results.Count(r => r == QuestionMessageWriteResult.Duplicate));
        Assert.Equal(1, await Count("question_replies"));
    }

    [PostgresFact]
    public async Task Key_is_scoped_to_its_author_and_different_keys_are_separate_messages()
    {
        Assert.Equal(QuestionMessageWriteResult.Saved,
            await _repository.SendStudentMessageAsync(_question, _student, Message("same"), CancellationToken.None));
        var teacher = await _repository.ReplyToQuestionAsync(_question, _teacher, false, Message("same"), CancellationToken.None);
        Assert.Equal(QuestionMessageWriteResult.Saved, teacher.Result);
        Assert.Equal(_student, teacher.StudentId);
        Assert.Equal(QuestionMessageWriteResult.Saved,
            await _repository.SendStudentMessageAsync(_question, _student, Message("other"), CancellationToken.None));
        Assert.Equal(QuestionMessageWriteResult.Saved,
            await _repository.SendStudentMessageAsync(_question, _student, Message(null), CancellationToken.None));

        Assert.Equal(4, await Count("question_replies"));
    }

    [PostgresFact]
    public async Task Expired_key_is_reused_and_old_keys_of_the_author_are_purged()
    {
        await _repository.SendStudentMessageAsync(_question, _student, Message("old"), CancellationToken.None);
        await _repository.SendStudentMessageAsync(_question, _student, Message("older"), CancellationToken.None);
        await Execute("UPDATE question_message_requests SET created_at_utc = now() - interval '25 hours'");

        Assert.False(await _repository.IsMessageRequestKnownAsync(_student, "old", CancellationToken.None));
        Assert.Equal(QuestionMessageWriteResult.Saved,
            await _repository.SendStudentMessageAsync(_question, _student, Message("old"), CancellationToken.None));

        Assert.Equal(1, await Count("question_message_requests"));
        Assert.Equal(3, await Count("question_replies"));
    }

    [PostgresFact]
    public async Task Closed_question_or_foreign_author_writes_nothing()
    {
        Assert.Equal(QuestionMessageWriteResult.NotFound,
            await _repository.SendStudentMessageAsync(_question, Guid.NewGuid(), Message("x"), CancellationToken.None));
        var unrelated = await _repository.ReplyToQuestionAsync(_question, Guid.NewGuid(), false, Message("y"), CancellationToken.None);
        Assert.Equal(QuestionMessageWriteResult.NotFound, unrelated.Result);

        await Execute($"UPDATE questions SET status = {(int)QuestionStatus.Closed}");
        Assert.Equal(QuestionMessageWriteResult.NotFound,
            await _repository.SendStudentMessageAsync(_question, _student, Message("z"), CancellationToken.None));

        Assert.Equal(0, await Count("question_replies"));
        Assert.Equal(0, await Count("question_attachments"));
        Assert.Equal(0, await Count("question_message_requests"));
    }

    [PostgresFact]
    public async Task Failed_attachment_insert_rolls_back_the_message_and_the_key()
    {
        var attachment = Attachment();
        var request = Message("broken") with { Attachments = [attachment, attachment] };

        await Assert.ThrowsAsync<PostgresException>(() =>
            _repository.SendStudentMessageAsync(_question, _student, request, CancellationToken.None));

        Assert.Equal(0, await Count("question_replies"));
        Assert.Equal(0, await Count("question_attachments"));
        Assert.False(await _repository.IsMessageRequestKnownAsync(_student, "broken", CancellationToken.None));
    }

    private static ReplyToQuestionRequest Message(string? key) => new()
    {
        Content = "Сообщение",
        IdempotencyKey = key,
        Attachments = [Attachment()]
    };

    private static QuestionAttachmentDto Attachment()
    {
        var id = Guid.NewGuid();
        return new QuestionAttachmentDto
        {
            Id = id, FileName = "report.pdf", ContentType = "application/pdf", SizeBytes = 10,
            StoragePath = $"question-attachments/x/{id:N}.pdf"
        };
    }

    private async Task<long> Count(string table)
    {
        await using var connection = new NpgsqlConnection(_connection);
        return await connection.ExecuteScalarAsync<long>($"SELECT count(*) FROM {table}");
    }

    private async Task Execute(string sql)
    {
        await using var connection = new NpgsqlConnection(_connection);
        await connection.ExecuteAsync(sql);
    }
}
