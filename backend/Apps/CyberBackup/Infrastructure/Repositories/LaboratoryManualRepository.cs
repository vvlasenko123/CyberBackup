using Application.Abstractions.Services.Laboratories.Contracts;
using Application.DTO.Laboratories;
using Dapper;
using Infrastructure.Database.Connection.Contracts;

namespace Infrastructure.Repositories;

/// <inheritdoc />
public sealed class LaboratoryManualRepository : ILaboratoryManualRepository
{
    private const string FileColumns = """
        m.id AS "Id",
        m.storage_path AS "StoragePath",
        m.file_name AS "FileName",
        m.content_type AS "ContentType",
        m.size_bytes AS "SizeBytes"
        """;

    private readonly IAsyncDbConnection _connection;

    public LaboratoryManualRepository(IAsyncDbConnection connection)
    {
        _connection = connection;
    }

    /// <inheritdoc />
    public Task<LaboratoryManualFileDto?> GetForStudentAsync(Guid studentId, Guid laboratoryId, CancellationToken cancellationToken)
        // То же правило, что у карточки работы: опубликована, не удалена, не в архиве, видна группе студента
        => _connection.QueryFirstOrDefaultAsync<LaboratoryManualFileDto>($"""
            SELECT {FileColumns}
            FROM laboratory_manuals m
            JOIN laboratory_works lw ON lw.id = m.laboratory_work_id
            WHERE m.laboratory_work_id = @LaboratoryId
              AND lw.is_published AND lw.delete_date_utc IS NULL AND lw.archived_at_utc IS NULL
              AND {LaboratoryVisibilitySql.VisibleToStudent};
            """, new { StudentId = studentId, LaboratoryId = laboratoryId }, cancellationToken);

    /// <inheritdoc />
    public Task<LaboratoryManualFileDto?> GetForTeacherAsync(Guid laboratoryId, Guid teacherId, bool includeAll,
        CancellationToken cancellationToken)
        // Как карточка работы преподавателя: автор или администратор; архивную методичку автор тоже открывает
        => _connection.QueryFirstOrDefaultAsync<LaboratoryManualFileDto>($"""
            SELECT {FileColumns}
            FROM laboratory_manuals m
            JOIN laboratory_works lw ON lw.id = m.laboratory_work_id
            WHERE m.laboratory_work_id = @LaboratoryId
              AND (@IncludeAll = true OR lw.created_by_teacher_id = @TeacherId);
            """, new { LaboratoryId = laboratoryId, TeacherId = teacherId, IncludeAll = includeAll }, cancellationToken);

    /// <inheritdoc />
    public async Task<LaboratoryManualChangeStatus> CheckEditableAsync(Guid laboratoryId, Guid teacherId, bool includeAll,
        CancellationToken cancellationToken)
    {
        var archived = await _connection.QueryFirstOrDefaultAsync<bool?>(EditableStateSql,
            new { LaboratoryId = laboratoryId, TeacherId = teacherId, IncludeAll = includeAll }, cancellationToken);

        return ToStatus(archived);
    }

    /// <inheritdoc />
    public async Task<LaboratoryManualChangeResult> ReplaceAsync(Guid laboratoryId, Guid teacherId, bool includeAll,
        LaboratoryManualWrite manual, CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var status = await LockEditableAsync(connection, transaction, laboratoryId, teacherId, includeAll, cancellationToken);
        if (status != LaboratoryManualChangeStatus.Changed)
        {
            return new LaboratoryManualChangeResult(status, null);
        }

        var previous = await connection.QueryFirstOrDefaultAsync<string?>(new CommandDefinition("""
            SELECT storage_path FROM laboratory_manuals WHERE laboratory_work_id = @LaboratoryId FOR UPDATE;
            """, new { LaboratoryId = laboratoryId }, transaction, cancellationToken: cancellationToken));

        await connection.ExecuteAsync(new CommandDefinition("""
            INSERT INTO laboratory_manuals (laboratory_work_id, id, storage_path, file_name, content_type, size_bytes, uploaded_at_utc, uploaded_by)
            VALUES (@LaboratoryId, @Id, @StoragePath, @FileName, @ContentType, @SizeBytes, @UploadedAtUtc, @UploadedBy)
            ON CONFLICT (laboratory_work_id) DO UPDATE
            SET id = EXCLUDED.id,
                storage_path = EXCLUDED.storage_path,
                file_name = EXCLUDED.file_name,
                content_type = EXCLUDED.content_type,
                size_bytes = EXCLUDED.size_bytes,
                uploaded_at_utc = EXCLUDED.uploaded_at_utc,
                uploaded_by = EXCLUDED.uploaded_by;
            UPDATE laboratory_works SET update_date_utc = @UploadedAtUtc WHERE id = @LaboratoryId;
            """,
            new
            {
                LaboratoryId = laboratoryId,
                manual.Id,
                manual.StoragePath,
                manual.FileName,
                manual.ContentType,
                manual.SizeBytes,
                manual.UploadedAtUtc,
                manual.UploadedBy
            }, transaction, cancellationToken: cancellationToken));

        var orphan = await OrphanAfterChangeAsync(connection, transaction, previous, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new LaboratoryManualChangeResult(LaboratoryManualChangeStatus.Changed, orphan);
    }

    /// <inheritdoc />
    public async Task<LaboratoryManualChangeResult> RemoveAsync(Guid laboratoryId, Guid teacherId, bool includeAll,
        CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var status = await LockEditableAsync(connection, transaction, laboratoryId, teacherId, includeAll, cancellationToken);
        if (status != LaboratoryManualChangeStatus.Changed)
        {
            return new LaboratoryManualChangeResult(status, null);
        }

        var previous = await connection.QueryFirstOrDefaultAsync<string?>(new CommandDefinition("""
            DELETE FROM laboratory_manuals WHERE laboratory_work_id = @LaboratoryId RETURNING storage_path;
            """, new { LaboratoryId = laboratoryId }, transaction, cancellationToken: cancellationToken));

        if (previous is not null)
        {
            await connection.ExecuteAsync(new CommandDefinition("""
                UPDATE laboratory_works SET update_date_utc = @NowUtc WHERE id = @LaboratoryId;
                """, new { LaboratoryId = laboratoryId, NowUtc = DateTimeOffset.UtcNow }, transaction, cancellationToken: cancellationToken));
        }

        var orphan = await OrphanAfterChangeAsync(connection, transaction, previous, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new LaboratoryManualChangeResult(LaboratoryManualChangeStatus.Changed, orphan);
    }

    // Строка работы блокируется до конца транзакции: архивирование не проскочит между проверкой и записью (как правка, CB-21)
    private const string EditableStateSql = """
        SELECT archived_at_utc IS NOT NULL
        FROM laboratory_works
        WHERE id = @LaboratoryId
          AND delete_date_utc IS NULL
          AND (@IncludeAll = true OR created_by_teacher_id = @TeacherId)
        """;

    private static async Task<LaboratoryManualChangeStatus> LockEditableAsync(System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction transaction, Guid laboratoryId, Guid teacherId, bool includeAll, CancellationToken cancellationToken)
    {
        var archived = await connection.QueryFirstOrDefaultAsync<bool?>(new CommandDefinition(EditableStateSql + " FOR UPDATE",
            new { LaboratoryId = laboratoryId, TeacherId = teacherId, IncludeAll = includeAll }, transaction,
            cancellationToken: cancellationToken));

        return ToStatus(archived);
    }

    private static LaboratoryManualChangeStatus ToStatus(bool? archived) => archived switch
    {
        null => LaboratoryManualChangeStatus.NotFound,
        true => LaboratoryManualChangeStatus.Archived,
        false => LaboratoryManualChangeStatus.Changed
    };

    // Копия на новый период делит объект с оригиналом: удалять можно только объект, на который больше никто не ссылается.
    // Копирование читает методичку источника FOR SHARE, поэтому замена ждёт его фиксации и видит новую ссылку
    private static async Task<string?> OrphanAfterChangeAsync(System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction transaction, string? previous, CancellationToken cancellationToken)
    {
        if (previous is null)
        {
            return null;
        }

        var referenced = await connection.QueryFirstOrDefaultAsync<bool>(new CommandDefinition("""
            SELECT EXISTS (SELECT 1 FROM laboratory_manuals WHERE storage_path = @StoragePath);
            """, new { StoragePath = previous }, transaction, cancellationToken: cancellationToken));

        return referenced ? null : previous;
    }
}
