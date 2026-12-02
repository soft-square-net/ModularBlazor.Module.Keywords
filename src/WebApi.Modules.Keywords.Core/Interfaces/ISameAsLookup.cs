namespace soft.square.net.WebApi.Modules.Keywords.Core.Interfaces;

/// <summary>
/// Finds the things a name may be elsewhere (Wikidata items, with their Wikipedia articles), to offer as a new
/// concept's <c>sameAs</c> links. Implemented in Infrastructure over Wikidata's API, from the server only; a person
/// confirms a candidate before anything is saved.
/// </summary>
public interface ISameAsLookup
{
    /// <summary>
    /// Up to <paramref name="limit"/> candidates for <paramref name="name"/>, searched in <paramref name="language"/>,
    /// best first. Never throws for a remote failure: the answer says it did not answer, and why.
    /// </summary>
    Task<SameAsLookupResult> FindAsync(string name, string language, int limit, CancellationToken ct);
}

/// <summary>What a lookup found. <paramref name="Answered"/> is false when the source was off, unreachable or slow.</summary>
public sealed record SameAsLookupResult(string Source, bool Answered, IReadOnlyList<SameAsCandidate> Candidates, string? Problem = null)
{
    public static SameAsLookupResult Off(string source, string why) => new(source, false, [], why);
}

/// <summary>
/// One thing a name may be: a Wikidata item (<paramref name="Id"/> Q615, <paramref name="Url"/> its page), its label
/// and description in the language searched, its labels and descriptions in the other languages asked (English and
/// Arabic), its Wikipedia articles, and the schema.org type its "instance of" suggests (null when none fits).
/// </summary>
public sealed record SameAsCandidate(
    string Id,
    string Url,
    string Label,
    string? Description,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyDictionary<string, string> Descriptions,
    IReadOnlyList<SameAsLink> Links,
    string? Type);

/// <summary>Another page of the same thing: a Wikipedia article (<paramref name="Site"/> enwiki, arwiki).</summary>
public sealed record SameAsLink(string Site, string Language, string Title, string Url);
