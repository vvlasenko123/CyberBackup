using System.Text;
using Application.Abstractions.Services.Files;

namespace Tests;

public sealed class FileSafetyTests
{
    // ---------- безопасное имя ----------

    [Theory]
    [InlineData("C:\\Users\\student\\report.pdf", "report.pdf")]
    [InlineData("a/b/c.docx", "c.docx")]
    [InlineData("rep<o>rt?.pdf", "report.pdf")]
    [InlineData("отчёт\u200B.pdf", "отчёт.pdf")]
    [InlineData("README", "README")]
    [InlineData("", "file")]
    [InlineData(null, "file")]
    [InlineData("...", "file")]
    [InlineData("name.verylongextensionthatisnotreal", "name.verylongextensionthatisnotreal")]
    public void Name_is_reduced_to_a_safe_display_name(string? input, string expected)
        => Assert.Equal(expected, SafeFileName.Normalize(input));

    [Fact]
    public void Decomposed_unicode_is_composed()
        => Assert.Equal("й.pdf", SafeFileName.Normalize("и\u0306.pdf"));

    [Fact]
    public void Truncation_does_not_split_a_surrogate_pair()
    {
        var name = SafeFileName.Normalize(new string('a', 250) + "😀😀😀.pdf");

        Assert.True(name.Length <= SafeFileName.MaxLength);
        Assert.EndsWith(".pdf", name);
        Assert.False(char.IsHighSurrogate(name[^5]));
    }

    // ---------- сигнатуры ----------

    [Theory]
    [InlineData(".pdf", "%PDF-1.4")]
    [InlineData(".png", "\x89PNG\r\n\x1A\n")]
    [InlineData(".gif", "GIF89a")]
    [InlineData(".jpg", "\xFF\xD8\xFF\xE0")]
    public async Task Known_signatures_match(string extension, string header)
    {
        await using var stream = new MemoryStream(Encoding.Latin1.GetBytes(header + "rest"));

        Assert.True(await FileSignatures.MatchesAsync(stream, extension, CancellationToken.None));
        Assert.Equal(0, stream.Position);
    }

    [Theory]
    [InlineData(".png", "%PDF-1.4")]
    [InlineData(".pdf", "GIF89a")]
    [InlineData(".exe", "MZ")]
    [InlineData(".pdf", "")]
    public async Task Foreign_or_unknown_content_does_not_match(string extension, string header)
    {
        await using var stream = new MemoryStream(Encoding.Latin1.GetBytes(header));

        Assert.False(await FileSignatures.MatchesAsync(stream, extension, CancellationToken.None));
    }

    [Fact]
    public void Content_type_comes_from_the_table_not_the_client()
    {
        Assert.Equal(FileSignatures.Docx, FileSignatures.ContentTypeFor(".DOCX"));
        Assert.Null(FileSignatures.ContentTypeFor(".doc"));
        Assert.Null(FileSignatures.ContentTypeFor(".svg"));
    }
}
