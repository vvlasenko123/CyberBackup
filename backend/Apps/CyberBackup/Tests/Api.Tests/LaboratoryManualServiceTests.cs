using System.Text;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Laboratories;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.DTO.Auth;
using Application.DTO.Laboratories;
using Domain.User.Enums;
using Infrastructure.Exceptions;
using Moq;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Методичка: проверки файла до записи в хранилище, компенсация при сбое БД и удаление только ничейного объекта
/// </summary>
public sealed class LaboratoryManualServiceTests
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n%%EOF");

    private readonly Guid _teacher = Guid.NewGuid();
    private readonly Guid _lab = Guid.NewGuid();
    private readonly Mock<ILaboratoryManualRepository> _repository = new(MockBehavior.Strict);
    private readonly Mock<ILaboratoryManualStorage> _storage = new(MockBehavior.Strict);
    private readonly LaboratoryManualService _service;

    public LaboratoryManualServiceTests()
    {
        var jwt = new Mock<IJwtService>();
        jwt.Setup(x => x.GetCurrentUser()).Returns(new CurrentTokenUserDto(_teacher, UserRole.Teacher));
        _service = new LaboratoryManualService(_repository.Object, _storage.Object, jwt.Object);
    }

    [Theory]
    [InlineData(0, "m.pdf", ErrorCodes.LaboratoryManualFileRequired)]
    [InlineData(LaboratoryManualService.MaxFileSizeBytes + 1, "m.pdf", ErrorCodes.LaboratoryManualFileTooLarge)]
    [InlineData(10, "m.txt", ErrorCodes.LaboratoryManualInvalidFileType)]
    [InlineData(10, "m.png", ErrorCodes.LaboratoryManualInvalidFileType)]
    public async Task Bad_file_is_rejected_before_the_database_and_the_storage(long length, string name, string code)
    {
        var error = await Assert.ThrowsAsync<LaboratoryException>(() =>
            _service.ReplaceAsync(_lab, new UploadLaboratoryReportFileDto(new MemoryStream(Pdf), name, "application/pdf", length),
                CancellationToken.None));

        Assert.Equal(code, error.Code);
        _repository.VerifyNoOtherCalls();
        _storage.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Pdf_named_docx_is_rejected_by_content()
    {
        var error = await Assert.ThrowsAsync<LaboratoryException>(() => _service.ReplaceAsync(_lab, File("m.docx"), CancellationToken.None));

        Assert.Equal(ErrorCodes.LaboratoryManualInvalidFileType, error.Code);
        _storage.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(LaboratoryManualChangeStatus.NotFound, ErrorCodes.LaboratoryNotFound)]
    [InlineData(LaboratoryManualChangeStatus.Archived, ErrorCodes.LaboratoryArchived)]
    public async Task Foreign_or_archived_work_writes_nothing(LaboratoryManualChangeStatus status, string code)
    {
        _repository.Setup(x => x.CheckEditableAsync(_lab, _teacher, false, It.IsAny<CancellationToken>())).ReturnsAsync(status);

        var error = await Assert.ThrowsAsync<LaboratoryException>(() => _service.ReplaceAsync(_lab, File("m.pdf"), CancellationToken.None));

        Assert.Equal(code, error.Code);
        _storage.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Database_failure_removes_the_object_just_written()
    {
        EditableWithSave("laboratory-manuals/new.pdf");
        _repository.Setup(x => x.ReplaceAsync(_lab, _teacher, false, It.IsAny<LaboratoryManualWrite>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db down"));
        _storage.Setup(x => x.DeleteAsync("laboratory-manuals/new.pdf", It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ReplaceAsync(_lab, File("m.pdf"), CancellationToken.None));

        _storage.Verify(x => x.DeleteAsync("laboratory-manuals/new.pdf", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Work_archived_between_check_and_write_removes_the_new_object()
    {
        EditableWithSave("laboratory-manuals/new.pdf");
        _repository.Setup(x => x.ReplaceAsync(_lab, _teacher, false, It.IsAny<LaboratoryManualWrite>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LaboratoryManualChangeResult(LaboratoryManualChangeStatus.Archived, null));
        _storage.Setup(x => x.DeleteAsync("laboratory-manuals/new.pdf", It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var error = await Assert.ThrowsAsync<LaboratoryException>(() => _service.ReplaceAsync(_lab, File("m.pdf"), CancellationToken.None));

        Assert.Equal(ErrorCodes.LaboratoryArchived, error.Code);
        _storage.Verify(x => x.DeleteAsync("laboratory-manuals/new.pdf", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Replace_removes_only_an_orphaned_previous_object_and_returns_a_clean_name()
    {
        EditableWithSave("laboratory-manuals/new.pdf");
        LaboratoryManualWrite? written = null;
        _repository.Setup(x => x.ReplaceAsync(_lab, _teacher, false, It.IsAny<LaboratoryManualWrite>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, Guid _, bool _, LaboratoryManualWrite write, CancellationToken _) => written = write)
            .ReturnsAsync(new LaboratoryManualChangeResult(LaboratoryManualChangeStatus.Changed, "laboratory-manuals/old.pdf"));
        _storage.Setup(x => x.DeleteAsync("laboratory-manuals/old.pdf", It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await _service.ReplaceAsync(_lab, File("../секрет‮fdp.pdf"), CancellationToken.None);

        Assert.Equal("секретfdp.pdf", result.FileName);
        Assert.Equal("application/pdf", result.ContentType);
        Assert.Equal(written!.Id, result.Id);
        _storage.Verify(x => x.DeleteAsync("laboratory-manuals/old.pdf", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Missing_manual_is_a_404_with_its_own_code()
    {
        _repository.Setup(x => x.GetForStudentAsync(_teacher, _lab, It.IsAny<CancellationToken>())).ReturnsAsync((LaboratoryManualFileDto?)null);

        var error = await Assert.ThrowsAsync<LaboratoryException>(() => _service.GetForStudentAsync(_lab, CancellationToken.None));

        Assert.Equal(ErrorCodes.LaboratoryManualNotFound, error.Code);
    }

    private void EditableWithSave(string path)
    {
        _repository.Setup(x => x.CheckEditableAsync(_lab, _teacher, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(LaboratoryManualChangeStatus.Changed);
        _storage.Setup(x => x.SaveAsync(It.IsAny<Stream>(), Pdf.Length, ".pdf", "application/pdf", It.IsAny<CancellationToken>()))
            .ReturnsAsync(path);
    }

    private static UploadLaboratoryReportFileDto File(string name)
        => new(new MemoryStream(Pdf), name, "text/plain", Pdf.Length);
}
