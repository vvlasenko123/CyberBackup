// Сводка покрытия Application по пространствам имён (CB-7).
// Вход — объединённый Cobertura от ReportGenerator, выход — markdown в stdout.
// Запуск: dotnet run backend/scripts/CoverageSummary.cs -- <Cobertura.xml> [--min-lines <процент>]
// Строки считаются уникальными по паре (файл, номер строки), поэтому вложенные и partial-классы не удваиваются.
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

if (args.Length < 1 || !File.Exists(args[0]))
{
    Console.Error.WriteLine("usage: CoverageSummary.cs <Cobertura.xml> [--min-lines <percent>]");
    return 2;
}

double? minLines = null;
for (var i = 1; i < args.Length - 1; i++)
{
    if (args[i] == "--min-lines")
    {
        minLines = double.Parse(args[i + 1], CultureInfo.InvariantCulture);
    }
}

var document = XDocument.Load(args[0]);
var conditionPattern = new Regex(@"\((\d+)/(\d+)\)", RegexOptions.Compiled);

var namespaces = new SortedDictionary<string, Bucket>(StringComparer.Ordinal);
var classes = new Dictionary<string, Bucket>(StringComparer.Ordinal);
var total = new Bucket();

foreach (var cls in document.Descendants("class"))
{
    var fullName = (string?)cls.Attribute("name") ?? "?";
    var file = (string?)cls.Attribute("filename") ?? fullName;
    var typeName = fullName.Split('/', '+')[0];
    var dot = typeName.LastIndexOf('.');
    var ns = dot > 0 ? typeName[..dot] : "(global)";

    var nsBucket = namespaces.TryGetValue(ns, out var existingNs) ? existingNs : namespaces[ns] = new Bucket();
    var classBucket = classes.TryGetValue(typeName, out var existingClass) ? existingClass : classes[typeName] = new Bucket();

    // Строки класса лежат прямо в <class><lines>, строки методов их дублируют — берём только первые.
    foreach (var line in cls.Elements("lines").Elements("line"))
    {
        var key = $"{file}:{(string?)line.Attribute("number")}";
        var hits = long.Parse((string?)line.Attribute("hits") ?? "0", CultureInfo.InvariantCulture);
        var (covered, valid) = (0, 0);
        var condition = (string?)line.Attribute("condition-coverage");
        if (condition is not null && conditionPattern.Match(condition) is { Success: true } match)
        {
            covered = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            valid = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        }

        nsBucket.Add(key, hits, covered, valid);
        classBucket.Add(key, hits, covered, valid);
        total.Add(key, hits, covered, valid);
    }
}

var output = new StringBuilder();
output.AppendLine("| Пространство имён | Строки | % строк | Ветви | % ветвей |");
output.AppendLine("|---|---:|---:|---:|---:|");
foreach (var (ns, bucket) in namespaces.Where(pair => pair.Value.LinesValid > 0))
{
    output.AppendLine($"| `{ns}` | {bucket.LinesCovered}/{bucket.LinesValid} | {Percent(bucket.LinesCovered, bucket.LinesValid)} | {bucket.BranchesCovered}/{bucket.BranchesValid} | {Percent(bucket.BranchesCovered, bucket.BranchesValid)} |");
}

output.AppendLine($"| **Application, всего** | **{total.LinesCovered}/{total.LinesValid}** | **{Percent(total.LinesCovered, total.LinesValid)}** | **{total.BranchesCovered}/{total.BranchesValid}** | **{Percent(total.BranchesCovered, total.BranchesValid)}** |");
output.AppendLine();
output.AppendLine("Классы с наибольшим числом непокрытых строк:");
output.AppendLine();
output.AppendLine("| Класс | Непокрыто строк | % строк | % ветвей |");
output.AppendLine("|---|---:|---:|---:|");
foreach (var (name, bucket) in classes
             .Where(pair => pair.Value.LinesValid > pair.Value.LinesCovered)
             .OrderByDescending(pair => pair.Value.LinesValid - pair.Value.LinesCovered)
             .ThenBy(pair => pair.Key, StringComparer.Ordinal)
             .Take(12))
{
    var shortName = name.StartsWith("Application.", StringComparison.Ordinal) ? name["Application.".Length..] : name;
    output.AppendLine($"| `{shortName}` | {bucket.LinesValid - bucket.LinesCovered} | {Percent(bucket.LinesCovered, bucket.LinesValid)} | {Percent(bucket.BranchesCovered, bucket.BranchesValid)} |");
}

Console.Write(output.ToString());

if (minLines is { } threshold && total.LinesValid > 0)
{
    var actual = 100.0 * total.LinesCovered / total.LinesValid;
    if (actual + 1e-9 < threshold)
    {
        Console.Error.WriteLine($"Покрытие строк Application {actual:F1}% ниже порога {threshold:F1}%");
        return 1;
    }
}

return 0;

// Округление вниз до десятых, как в ReportGenerator: 65.98% остаётся 65.9%, а не «дотягивается» до 66.0%.
static string Percent(long covered, long valid) =>
    valid == 0 ? "—" : (Math.Floor(1000.0 * covered / valid) / 10).ToString("F1", CultureInfo.InvariantCulture) + "%";

sealed class Bucket
{
    private readonly Dictionary<string, (bool Hit, int Covered, int Valid)> _lines = new(StringComparer.Ordinal);

    public long LinesValid => _lines.Count;
    public long LinesCovered => _lines.Values.Count(line => line.Hit);
    public long BranchesValid => _lines.Values.Sum(line => (long)line.Valid);
    public long BranchesCovered => _lines.Values.Sum(line => (long)line.Covered);

    public void Add(string key, long hits, int covered, int valid)
    {
        if (_lines.TryGetValue(key, out var existing))
        {
            _lines[key] = (existing.Hit || hits > 0, Math.Max(existing.Covered, covered), Math.Max(existing.Valid, valid));
            return;
        }

        _lines[key] = (hits > 0, covered, valid);
    }
}
