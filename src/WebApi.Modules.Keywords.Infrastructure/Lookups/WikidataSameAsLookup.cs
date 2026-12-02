using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Keywords.Core.ConceptAggregate;
using soft.square.net.WebApi.Modules.Keywords.Core.Interfaces;

namespace soft.square.net.WebApi.Modules.Keywords.Infrastructure.Lookups;

/// <summary>
/// <see cref="ISameAsLookup"/> over Wikidata's action API, from the server: <c>wbsearchentities</c> finds the items
/// whose label or alias is the name in the language, <c>wbgetentities</c> adds their labels, descriptions and
/// Wikipedia articles in the languages asked (English and Arabic), and <c>wbgetclaims</c> their "instance of", for a
/// type guess. Requests carry a generic User-Agent (no person's data), share one time limit, and answers are kept in
/// memory per name and language. A failure is an answer too ("Wikidata did not answer"), never an error.
/// </summary>
public sealed class WikidataSameAsLookup(IHttpClientFactory clients, IMemoryCache cache, IOptions<SameAsLookupOptions> options,
    ILogger<WikidataSameAsLookup> log) : ISameAsLookup
{
    public const string ClientName = "keywords.wikidata";
    public const string Source = "wikidata";
    public const int MaxLimit = 10;

    public async Task<SameAsLookupResult> FindAsync(string name, string language, int limit, CancellationToken ct)
    {
        var settings = options.Value;
        if (!settings.Enabled) return SameAsLookupResult.Off(Source, "The Wikidata lookup is off on this server (Keywords:SameAs:Enabled).");

        var text = (name ?? "").Trim();
        var lang = BaseLanguage(language);
        limit = Math.Clamp(limit, 1, MaxLimit);
        if (text.Length == 0) return new SameAsLookupResult(Source, true, []);

        var key = $"keywords.sameas|{lang}|{limit}|{TextKey.For(text)}";
        if (cache.TryGetValue(key, out SameAsLookupResult? kept) && kept is not null) return kept;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, settings.TimeoutSeconds)));
        SameAsLookupResult result;
        try
        {
            result = new SameAsLookupResult(Source, true, await SearchAsync(settings, text, lang, limit, timeout.Token));
            cache.Set(key, result, TimeSpan.FromMinutes(Math.Max(1, settings.CacheMinutes)));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            result = Failed($"Wikidata did not answer within {settings.TimeoutSeconds} seconds.");
            cache.Set(key, result, TimeSpan.FromMinutes(1));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException)
        {
            log.LogWarning(ex, "The Wikidata lookup for a name failed.");
            result = Failed(ex switch
            {
                HttpRequestException { StatusCode: { } status } => $"Wikidata answered {(int)status}.",
                InvalidOperationException => ex.Message,
                JsonException => "Wikidata's answer could not be read.",
                _ => "Wikidata could not be reached."
            });
            cache.Set(key, result, TimeSpan.FromMinutes(1));
        }
        return result;
    }

    private static SameAsLookupResult Failed(string why) => new(Source, false, [], why);

    /// <summary>ar-EG → ar: Wikidata's language codes are the base languages (and a few others we do not need).</summary>
    public static string BaseLanguage(string? language)
    {
        var lang = (language ?? "").Trim().ToLowerInvariant().Split('-', '_')[0];
        return lang.Length is >= 2 and <= 3 && lang.All(char.IsAsciiLetterLower) ? lang : "en";
    }

    private async Task<IReadOnlyList<SameAsCandidate>> SearchAsync(SameAsLookupOptions settings, string text, string lang, int limit, CancellationToken ct)
    {
        var http = clients.CreateClient(ClientName);
        var endpoint = settings.Endpoint.TrimEnd('?');

        // 1. The items whose label or alias is like the name, in that language (Wikidata falls back to others).
        var found = new List<(string Id, string? Label, string? Description)>();
        using (var search = await GetJsonAsync(http, $"{endpoint}?action=wbsearchentities&format=json&type=item" +
            $"&search={Uri.EscapeDataString(text)}&language={lang}&uselang={lang}&limit={limit.ToString(CultureInfo.InvariantCulture)}", ct))
        {
            if (search.RootElement.TryGetProperty("search", out var items) && items.ValueKind == JsonValueKind.Array)
                foreach (var item in items.EnumerateArray())
                    if (Str(item, "id") is { } id && IsItemId(id))
                        found.Add((id, Str(item, "label"), Str(item, "description")));
        }
        if (found.Count == 0) return [];

        // 2. Their labels, descriptions and Wikipedia articles in the languages asked.
        var languages = new[] { lang }.Concat(settings.Languages.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(BaseLanguage)).Distinct().ToList();
        var ids = string.Join('|', found.Select(f => f.Id));
        var sites = string.Join('|', languages.Select(l => l + "wiki"));
        using var entities = await GetJsonAsync(http, $"{endpoint}?action=wbgetentities&format=json&ids={ids}" +
            $"&props=labels|descriptions|sitelinks/urls&languages={string.Join('|', languages)}&sitefilter={sites}", ct);

        // 3. "Instance of", one small request per item, side by side: what type to offer first.
        var classes = await Task.WhenAll(found.Select(f => InstanceOfAsync(http, endpoint, f.Id, ct)));

        var candidates = new List<SameAsCandidate>(found.Count);
        for (var i = 0; i < found.Count; i++)
        {
            var (id, label, description) = found[i];
            var entity = entities.RootElement.TryGetProperty("entities", out var all) && all.TryGetProperty(id, out var e) ? e : default;
            var labels = Values(entity, "labels", languages);
            var descriptions = Values(entity, "descriptions", languages);
            candidates.Add(new SameAsCandidate(
                id,
                $"https://www.wikidata.org/wiki/{id}",
                labels.GetValueOrDefault(lang) ?? label ?? labels.Values.FirstOrDefault() ?? id,
                descriptions.GetValueOrDefault(lang) ?? description,
                labels,
                descriptions,
                Articles(entity, languages),
                WikidataTypes.Guess(classes[i])));
        }
        return candidates;
    }

    private static async Task<IReadOnlyList<string>> InstanceOfAsync(HttpClient http, string endpoint, string id, CancellationToken ct)
    {
        using var claims = await GetJsonAsync(http, $"{endpoint}?action=wbgetclaims&format=json&entity={id}&property={WikidataTypes.InstanceOf}&props=", ct);
        var classes = new List<string>();
        if (claims.RootElement.TryGetProperty("claims", out var all) && all.TryGetProperty(WikidataTypes.InstanceOf, out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var claim in list.EnumerateArray())
                if (claim.TryGetProperty("mainsnak", out var snak) && snak.TryGetProperty("datavalue", out var value)
                    && value.TryGetProperty("value", out var target) && target.ValueKind == JsonValueKind.Object && Str(target, "id") is { } q)
                    classes.Add(q);
        return classes;
    }

    private static async Task<JsonDocument> GetJsonAsync(HttpClient http, string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        var json = await JsonDocument.ParseAsync(body, default, ct);
        if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("error", out var error))
        {
            var code = Str(error, "code");
            json.Dispose();
            throw new InvalidOperationException($"Wikidata refused the request: {code}.");
        }
        return json;
    }

    /// <summary>labels/descriptions: { "en": { "language": "en", "value": "Cairo" } }, in the order of <paramref name="languages"/>.</summary>
    private static Dictionary<string, string> Values(JsonElement entity, string property, IEnumerable<string> languages)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (entity.ValueKind != JsonValueKind.Object || !entity.TryGetProperty(property, out var map) || map.ValueKind != JsonValueKind.Object) return values;
        foreach (var language in languages)
            if (map.TryGetProperty(language, out var entry) && Str(entry, "value") is { Length: > 0 } value)
                values[language] = value;
        return values;
    }

    /// <summary>sitelinks: { "enwiki": { "site": "enwiki", "title": "Cairo", "url": "https://en.wikipedia.org/wiki/Cairo" } }.</summary>
    private static List<SameAsLink> Articles(JsonElement entity, IEnumerable<string> languages)
    {
        var links = new List<SameAsLink>();
        if (entity.ValueKind != JsonValueKind.Object || !entity.TryGetProperty("sitelinks", out var map) || map.ValueKind != JsonValueKind.Object) return links;
        foreach (var language in languages)
            if (map.TryGetProperty(language + "wiki", out var link) && Str(link, "url") is { } url
                && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                links.Add(new SameAsLink(language + "wiki", language, Str(link, "title") ?? "", url));
        return links;
    }

    private static string? Str(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private static bool IsItemId(string id) => id.Length > 1 && id[0] == 'Q' && id.Skip(1).All(char.IsAsciiDigit);
}
