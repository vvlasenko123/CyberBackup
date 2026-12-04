using System.Text.RegularExpressions;
using Application.Abstractions.Services.Laboratories;
using Infrastructure.Exceptions.Base;
using Microsoft.Extensions.Options;

namespace Tests;

/// <summary>
/// Персональные флаги CB-18: формула, тестовые векторы из backend/docs/PERSONAL_FLAGS.md (их же проверяет
/// эталонный пример на Python), шаблоны, настройки ключей и шифрование секрета работы
/// </summary>
public sealed partial class PersonalFlagFormulaTests
{
    private const string ServerKeyBase64 = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";
    private const string EncryptionKeyBase64 = "ICEiIyQlJicoKSorLC0uLzAxMjM0NTY3ODk6Ozw9Pj8=";
    private const string LabSecret = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static readonly Guid Lab = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid StudentA = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid StudentB = Guid.Parse("33333333-3333-3333-3333-333333333333");

    [Fact]
    public void Known_vectors_match_the_python_reference()
    {
        var key = Convert.FromBase64String(ServerKeyBase64);

        var standKeyA = PersonalFlagFormula.StandKey(key, Lab, StudentA);
        var standKeyB = PersonalFlagFormula.StandKey(key, Lab, StudentB);

        Assert.Equal("14b19b3d17501a8d9b46b3df33d7c6806c65b0fa0bb651706636dc7ad901a347", standKeyA);
        Assert.Equal("03a2e9009adacde5f653f03608152f042c8f0b4064260f376c34fd0678119837", standKeyB);
        Assert.Equal("NEO{fbecea7d1ff4865a}", PersonalFlagFormula.ExpectedFlag("NEO{%s}", LabSecret, standKeyA));
        Assert.Equal("NEO{0e7008e8082733a7}", PersonalFlagFormula.ExpectedFlag("NEO{%s}", LabSecret, standKeyB));
        Assert.Equal("CTF[c9c31f6ac66ed60d]_lab1",
            PersonalFlagFormula.ExpectedFlag("CTF[%s]_lab1", "secret-from-teacher", new string('a', 64)));
    }

    [Fact]
    public void Vectors_in_the_stand_documentation_match_the_code()
    {
        var vectors = ReadDocumentedVectors();

        Assert.Equal(3, vectors.Count);

        foreach (var vector in vectors)
        {
            if (vector[0] != "-")
            {
                var standKey = PersonalFlagFormula.StandKey(
                    Convert.FromBase64String(vector[0]), Guid.Parse(vector[1]), Guid.Parse(vector[2]));
                Assert.Equal(vector[3], standKey);
            }

            Assert.Equal(vector[6], PersonalFlagFormula.ExpectedFlag(vector[5], vector[4], vector[3]));
        }
    }

    [Fact]
    public void Stand_key_is_deterministic_and_differs_per_student_laboratory_and_server_key()
    {
        var key = Convert.FromBase64String(ServerKeyBase64);
        var otherKey = Convert.FromBase64String(EncryptionKeyBase64);

        var first = PersonalFlagFormula.StandKey(key, Lab, StudentA);

        Assert.Equal(first, PersonalFlagFormula.StandKey(key, Lab, StudentA));
        Assert.Matches("^[0-9a-f]{64}$", first);
        Assert.NotEqual(first, PersonalFlagFormula.StandKey(key, Lab, StudentB));
        Assert.NotEqual(first, PersonalFlagFormula.StandKey(key, Guid.NewGuid(), StudentA));
        Assert.NotEqual(first, PersonalFlagFormula.StandKey(otherKey, Lab, StudentA));
    }

    [Fact]
    public void Service_stand_key_matches_the_formula_and_survives_restart()
    {
        var first = Service().StandKey(Lab, StudentA);
        var afterRestart = Service().StandKey(Lab, StudentA);

        Assert.Equal("14b19b3d17501a8d9b46b3df33d7c6806c65b0fa0bb651706636dc7ad901a347", first);
        Assert.Equal(first, afterRestart);
    }

    [Fact]
    public void New_secrets_are_random_64_hex_characters()
    {
        var secrets = Enumerable.Range(0, 20).Select(_ => PersonalFlagFormula.NewSecret()).ToList();

        Assert.All(secrets, x => Assert.Matches("^[0-9a-f]{64}$", x));
        Assert.Equal(secrets.Count, secrets.Distinct().Count());
    }

    [Theory]
    [InlineData("NEO{%s}")]
    [InlineData("%s")]
    [InlineData("flag_%s")]
    [InlineData("CTF[%s]-lab.1/a:b@c#d!e+f=g(h)")]
    public void Valid_templates_are_accepted(string template)
    {
        Assert.True(PersonalFlagFormula.IsValidTemplate(template));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("NEO{}")]
    [InlineData("NEO{%s}{%s}")]
    [InlineData("NEO{%d}")]
    [InlineData("NEO{%%s}")]
    [InlineData("NEO {%s}")]
    [InlineData("NEO{%s}\n")]
    [InlineData("<script>%s")]
    [InlineData("NEO{%s}'; DROP")]
    [InlineData("ФЛАГ{%s}")]
    public void Invalid_templates_are_rejected(string? template)
    {
        Assert.False(PersonalFlagFormula.IsValidTemplate(template));
    }

    [Fact]
    public void Template_length_is_limited_to_one_hundred_characters()
    {
        var longest = new string('a', 98) + "%s";
        var tooLong = new string('a', 99) + "%s";

        Assert.True(PersonalFlagFormula.IsValidTemplate(longest));
        Assert.False(PersonalFlagFormula.IsValidTemplate(tooLong));
    }

    [Theory]
    [InlineData("NEO{fbecea7d1ff4865a}", true, "fbecea7d1ff4865a")]
    [InlineData("NEO{FBECEA7D1FF4865A}", false, "")]
    [InlineData("NEO{fbecea7d1ff4865}", false, "")]
    [InlineData("NEO{fbecea7d1ff4865ab}", false, "")]
    [InlineData("NEO{fbecea7d1ff4865g}", false, "")]
    [InlineData("XEO{fbecea7d1ff4865a}", false, "")]
    [InlineData("NEO{fbecea7d1ff4865a]", false, "")]
    public void Digest_is_extracted_only_from_values_shaped_like_the_template(
        string submitted,
        bool expected,
        string digest)
    {
        var result = PersonalFlagFormula.TryExtractDigest("NEO{%s}", submitted, out var actual);

        Assert.Equal(expected, result);
        Assert.Equal(digest, actual);
    }

    [Fact]
    public void Fixed_time_comparison_is_exact()
    {
        Assert.True(PersonalFlagFormula.FixedTimeEquals("NEO{abc}", "NEO{abc}"));
        Assert.False(PersonalFlagFormula.FixedTimeEquals("NEO{abc}", "NEO{abd}"));
        Assert.False(PersonalFlagFormula.FixedTimeEquals("NEO{abc}", "NEO{abc} "));
        Assert.False(PersonalFlagFormula.FixedTimeEquals("NEO{abc}", "neo{abc}"));
    }

    [Fact]
    public void Options_without_keys_are_valid_and_disable_personal_flags()
    {
        var options = new PersonalFlagOptions();
        var service = new PersonalFlagService(Options.Create(options));

        Assert.True(options.Validate(null, options).Succeeded);
        Assert.False(options.IsConfigured);
        Assert.False(service.IsAvailable);
        var error = Assert.Throws<Application.Abstractions.Services.Laboratories.LaboratoryException>(
            () => service.StandKey(Lab, StudentA));
        Assert.Equal("laboratory.personal_flags_unavailable", ((BaseException)error).Code);
    }

    [Theory]
    [InlineData(ServerKeyBase64, "")]
    [InlineData("", EncryptionKeyBase64)]
    [InlineData("not base64!", EncryptionKeyBase64)]
    [InlineData("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHg==", EncryptionKeyBase64)]
    [InlineData(ServerKeyBase64, "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8gIQ==")]
    public void Options_with_missing_or_short_keys_fail_validation(string standKey, string encryptionKey)
    {
        var options = new PersonalFlagOptions { StandKeySecret = standKey, SecretEncryptionKey = encryptionKey };

        Assert.False(options.Validate(null, options).Succeeded);
    }

    [Fact]
    public void Secret_round_trips_and_is_not_stored_in_plain_text()
    {
        var service = Service();

        var protectedSecret = service.ProtectSecret(Lab, LabSecret);

        Assert.StartsWith("v1:", protectedSecret);
        Assert.DoesNotContain(LabSecret, protectedSecret, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(protectedSecret, service.ProtectSecret(Lab, LabSecret));
        Assert.Equal(LabSecret, Service().UnprotectSecret(Lab, protectedSecret));
    }

    [Fact]
    public void Secret_cannot_be_moved_to_another_laboratory_or_read_with_another_key()
    {
        var protectedSecret = Service().ProtectSecret(Lab, LabSecret);
        var otherKey = new PersonalFlagService(Options.Create(new PersonalFlagOptions
        {
            StandKeySecret = ServerKeyBase64,
            SecretEncryptionKey = ServerKeyBase64
        }));

        var moved = Assert.Throws<Application.Abstractions.Services.Laboratories.LaboratoryException>(
            () => Service().UnprotectSecret(Guid.NewGuid(), protectedSecret));
        var wrongKey = Assert.Throws<Application.Abstractions.Services.Laboratories.LaboratoryException>(
            () => otherKey.UnprotectSecret(Lab, protectedSecret));
        var garbage = Assert.Throws<Application.Abstractions.Services.Laboratories.LaboratoryException>(
            () => Service().UnprotectSecret(Lab, "v1:@@@"));

        Assert.Equal("laboratory.personal_flags_unavailable", ((BaseException)moved).Code);
        Assert.Equal("laboratory.personal_flags_unavailable", ((BaseException)wrongKey).Code);
        Assert.Equal("laboratory.personal_flags_unavailable", ((BaseException)garbage).Code);
    }

    private static PersonalFlagService Service() => new(Options.Create(new PersonalFlagOptions
    {
        StandKeySecret = ServerKeyBase64,
        SecretEncryptionKey = EncryptionKeyBase64
    }));

    private static List<string[]> ReadDocumentedVectors()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "backend", "docs", "PERSONAL_FLAGS.md")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var document = File.ReadAllText(Path.Combine(directory.FullName, "backend", "docs", "PERSONAL_FLAGS.md"));
        var block = VectorsBlock().Match(document);
        Assert.True(block.Success, "В PERSONAL_FLAGS.md нет блока ```vectors");

        var result = block.Groups[1].Value
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split('|', StringSplitOptions.TrimEntries))
            .ToList();

        Assert.All(result, x => Assert.Equal(7, x.Length));

        return result;
    }

    [GeneratedRegex(@"```vectors\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex VectorsBlock();
}
