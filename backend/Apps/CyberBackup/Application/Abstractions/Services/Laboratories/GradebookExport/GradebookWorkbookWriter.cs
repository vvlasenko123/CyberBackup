using System.Globalization;
using System.Text;
using Application.DTO.Laboratories;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Application.Abstractions.Services.Laboratories.GradebookExport;

/// <summary>
/// Запись ведомости в xlsx потоково (OpenXmlWriter): строки пишутся сразу в сжатый лист, без модели всей книги
/// в памяти и без <c>AdjustToContents</c>, который измерял текст каждой ячейки. Строки — inline-строки, поэтому
/// значения вида <c>=HYPERLINK(...)</c> остаются текстом, а не формулой
/// </summary>
public static class GradebookWorkbookWriter
{
    /// <summary>Заголовки колонок</summary>
    public static readonly string[] Headers = ["ФИО", "Группа", "Баллы"];

    private static readonly double[] Widths = [42, 18, 10];

    /// <summary>
    /// Записать книгу в <paramref name="destination"/> (поток должен поддерживать поиск, как MemoryStream или файл)
    /// </summary>
    public static void Write(IEnumerable<GradebookExportRowDto> rows, Stream destination)
    {
        using var document = SpreadsheetDocument.Create(destination, SpreadsheetDocumentType.Workbook);
        var workbookPart = document.AddWorkbookPart();
        workbookPart.Workbook = new Workbook(new Sheets(new Sheet { Id = "rId1", SheetId = 1, Name = "Ведомость" }));
        var stylesPart = workbookPart.AddNewPart<WorkbookStylesPart>();
        stylesPart.Stylesheet = Styles();
        var sheetPart = workbookPart.AddNewPart<WorksheetPart>("rId1");

        using (var writer = OpenXmlWriter.Create(sheetPart))
        {
            writer.WriteStartElement(new Worksheet());
            writer.WriteStartElement(new Columns());
            for (var i = 0; i < Widths.Length; i++)
            {
                writer.WriteElement(new Column
                {
                    Min = (uint)(i + 1), Max = (uint)(i + 1), Width = Widths[i], CustomWidth = true
                });
            }
            writer.WriteEndElement();

            writer.WriteStartElement(new SheetData());
            WriteRow(writer, 1, Headers.Select(x => TextCell(x, header: true)));
            uint index = 2;
            foreach (var row in rows)
            {
                WriteRow(writer, index++, [
                    TextCell(row.FullName, header: false),
                    TextCell(row.GroupName, header: false),
                    new Cell { DataType = CellValues.Number, CellValue = new CellValue(row.TotalPoints.ToString(CultureInfo.InvariantCulture)) }
                ]);
            }
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        workbookPart.Workbook.Save();
    }

    private static void WriteRow(OpenXmlWriter writer, uint index, IEnumerable<Cell> cells)
    {
        writer.WriteStartElement(new Row { RowIndex = index });
        foreach (var cell in cells)
        {
            writer.WriteElement(cell);
        }
        writer.WriteEndElement();
    }

    private static Cell TextCell(string? value, bool header) => new()
    {
        DataType = CellValues.InlineString,
        StyleIndex = header ? 1U : 0U,
        InlineString = new InlineString(new Text(XmlSafe(value ?? string.Empty)))
    };

    /// <summary>
    /// Убрать символы, недопустимые в XML 1.0: иначе одно имя с управляющим символом ломало бы всю выгрузку
    /// </summary>
    internal static string XmlSafe(string value)
    {
        if (value.All(XmlConvertIsValid))
        {
            return value;
        }

        var builder = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                builder.Append(c).Append(value[++i]);
            }
            else if (XmlConvertIsValid(c))
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    private static bool XmlConvertIsValid(char c) =>
        c is '\t' or '\n' or '\r' || (c >= 0x20 && c <= 0xD7FF) || (c >= 0xE000 && c <= 0xFFFD) || char.IsSurrogate(c);

    private static Font Font(bool bold)
    {
        var font = new Font(new FontSize { Val = 11 }, new FontName { Val = "Calibri" });
        if (bold) font.PrependChild(new Bold());
        return font;
    }

    private static Stylesheet Styles() => new(
        new Fonts(Font(bold: false), Font(bold: true)) { Count = 2 },
        new Fills(
            new Fill(new PatternFill { PatternType = PatternValues.None }),
            new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
            new Fill(new PatternFill(new ForegroundColor { Rgb = "FFADD8E6" }) { PatternType = PatternValues.Solid }))
        { Count = 3 },
        new Borders(new Border()) { Count = 1 },
        new CellFormats(
            new CellFormat(),
            new CellFormat { FontId = 1, FillId = 2, ApplyFont = true, ApplyFill = true })
        { Count = 2 });
}
