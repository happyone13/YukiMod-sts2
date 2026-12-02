using System.Text.Json;
using Godot;
using lin.Settings;
using STS2RitsuLib.Settings;

namespace lin.Audio;

internal static class LinVoiceLanguages
{
    private const string ConfigPath = $"{Entry.ResPath}/data/voice_languages.json";
    private const string AudioRoot = $"{Entry.ResPath}/audio";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };
    private static readonly Catalog VoiceCatalog = LoadCatalog();
    private static readonly Dictionary<string, Language> LanguagesById =
        VoiceCatalog.Languages.ToDictionary(language => language.Id, StringComparer.OrdinalIgnoreCase);

    internal static string DefaultLanguage => VoiceCatalog.DefaultLanguage;

    internal static string NormalizeLanguage(string? languageId) =>
        Find(languageId)?.Id ?? DefaultLanguage;

    internal static IReadOnlyList<ModSettingsChoiceOption<string>> CreateSettingsOptions() =>
        VoiceCatalog.Languages
            .Select(language => new ModSettingsChoiceOption<string>(
                language.Id,
                LinSettingsLoc.Text($"choice.voice_language.{language.Id}", language.Id)))
            .ToArray();

    internal static string ResolveAudioPath(string? languageId, string fileName)
    {
        var selected = Find(languageId) ?? Find(DefaultLanguage)!;
        var selectedPath = BuildPath(selected, fileName);
        if (ResourceLoader.Exists(selectedPath))
            return selectedPath;

        var fallback = Find(VoiceCatalog.FallbackLanguage) ?? Find(DefaultLanguage)!;
        return BuildPath(fallback, fileName);
    }

    private static Language? Find(string? languageId) =>
        !string.IsNullOrWhiteSpace(languageId) && LanguagesById.TryGetValue(languageId, out var language)
            ? language
            : null;

    private static string BuildPath(Language language, string fileName) =>
        $"{AudioRoot}/{language.Directory}/{fileName}";

    private static Catalog LoadCatalog()
    {
        try
        {
            if (!Godot.FileAccess.FileExists(ConfigPath))
                return CreateFallbackCatalog();

            var catalog = JsonSerializer.Deserialize<Catalog>(
                Godot.FileAccess.GetFileAsString(ConfigPath), JsonOptions);
            if (catalog?.Languages == null)
                return CreateFallbackCatalog();

            var languages = catalog.Languages
                .Where(language =>
                    !string.IsNullOrWhiteSpace(language.Id) &&
                    !string.IsNullOrWhiteSpace(language.Directory))
                .GroupBy(language => language.Id, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToList();
            if (languages.Count == 0)
                return CreateFallbackCatalog();

            var fallback = languages.FirstOrDefault(language =>
                string.Equals(language.Id, catalog.FallbackLanguage, StringComparison.OrdinalIgnoreCase))
                ?? languages[0];
            var defaultLanguage = languages.FirstOrDefault(language =>
                string.Equals(language.Id, catalog.DefaultLanguage, StringComparison.OrdinalIgnoreCase))
                ?? fallback;

            return new Catalog
            {
                DefaultLanguage = defaultLanguage.Id,
                FallbackLanguage = fallback.Id,
                Languages = languages
            };
        }
        catch (Exception error)
        {
            Entry.Logger.Warn($"Lin voice language config could not be loaded: {error.Message}");
            return CreateFallbackCatalog();
        }
    }

    private static Catalog CreateFallbackCatalog() =>
        new()
        {
            DefaultLanguage = "ja",
            FallbackLanguage = "ja",
            Languages =
            [
                new Language
                {
                    Id = "ja",
                    Directory = "1018_voc_ja[0]"
                }
            ]
        };

    private sealed class Catalog
    {
        public Catalog()
        {
        }

        public string DefaultLanguage { get; set; } = "ja";
        public string FallbackLanguage { get; set; } = "ja";
        public List<Language> Languages { get; set; } = [];
    }

    private sealed class Language
    {
        public Language()
        {
        }

        public string Id { get; set; } = "";
        public string Directory { get; set; } = "";
    }
}
