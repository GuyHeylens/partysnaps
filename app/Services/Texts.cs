using System.Globalization;
using System.Text.Json;

namespace PartySnaps.Web.Services;

/// <summary>Vertalingen uit Locales/*.json in de taal van de bezoeker, met Engels als terugval.</summary>
public class Texts
{
    public static readonly string[] Languages = ["en", "nl", "fr", "de"];

    static readonly Dictionary<string, JsonElement> All = Languages.ToDictionary(l => l, l =>
    {
        using var stream = typeof(Texts).Assembly.GetManifestResourceStream($"Locales.{l}")!;
        return JsonDocument.Parse(stream).RootElement;
    });

    public string Language => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName is var l && All.ContainsKey(l) ? l : "en";

    public string this[string key] => Find(key)?.GetString() ?? key;

    public string[] List(string key) => Find(key)?.EnumerateArray().Select(e => e.GetString()!).ToArray() ?? [];

    JsonElement? Find(string key) => Find(All[Language], key) ?? Find(All["en"], key);

    static JsonElement? Find(JsonElement element, string key)
    {
        foreach (var part in key.Split('.'))
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(part, out element))
                return null;
        return element;
    }
}
