using soft.square.net.WebApi.Modules.Keywords.Core.ConceptAggregate;
using soft.square.net.WebApi.Modules.Keywords.Core.ConceptAggregate.Specifications;
using soft.square.net.WebApi.Modules.Keywords.Core.Interfaces;

namespace soft.square.net.WebApi.Modules.Keywords.UseCases.Concepts;

// Create a concept from a suggested name (a keyword suggestion of Module.Seo, an AI's keyword): first what is already
// there and what the name may be elsewhere (PrepareNewConceptQuery), then the concept, once a person confirmed its type
// and its sameAs links (CreateConceptFromNameCommand).

/// <summary>
/// What creating a concept named <paramref name="Name"/> in <paramref name="Language"/> would meet: the tenant's
/// concepts with a name like it, or sharing a candidate's Wikidata item (to reuse instead), and the <c>sameAs</c>
/// candidates the lookup finds (Wikidata items with their Wikipedia articles, English and Arabic labels, a type guess).
/// <paramref name="Type"/> is the caller's guess (an AI's); <paramref name="LookUp"/> false skips the remote lookup.
/// </summary>
public sealed record PrepareNewConceptQuery(string Name, string Language, string? Type = null, bool LookUp = true) : IQuery<Result<NewConceptDto>>;

/// <summary>
/// The answer of <see cref="PrepareNewConceptQuery"/>: the name and language as cleaned, the type to offer first
/// (the caller's, else the first candidate's, else Thing), the concepts to reuse, and the lookup's answer.
/// </summary>
public sealed record NewConceptDto(string Name, string Language, string Type, IReadOnlyList<ExistingConceptDto> Existing, SameAsLookupDto Lookup);

/// <summary>
/// A concept that may be the one meant. <see cref="SameName"/>: one of its shown names is the name (in any language,
/// Arabic letter forms, ta marbuta and a leading al- ignored); <see cref="SameItem"/>: its sameAs holds one of the
/// candidates' Wikidata items.
/// </summary>
public sealed record ExistingConceptDto(int Id, string Name, string Type, string Slug, string? Description, double Score, bool SameName,
    bool SameItem, IReadOnlyList<string> SameAs);

/// <summary>What the lookup answered: <see cref="Answered"/> false (with <see cref="Problem"/>) when it was off or failed.</summary>
public sealed record SameAsLookupDto(string Source, bool Answered, string? Problem, IReadOnlyList<SameAsCandidateDto> Candidates);

/// <summary>
/// A thing the name may be: a Wikidata item (<see cref="Url"/>), its label and description in the language asked,
/// its labels and descriptions in English and Arabic, its Wikipedia articles, the type its "instance of" suggests, and
/// <see cref="ConceptId"/> when a concept of the tenant already links to it.
/// </summary>
public sealed record SameAsCandidateDto(string Id, string Url, string Label, string? Description, IReadOnlyDictionary<string, string> Labels,
    IReadOnlyDictionary<string, string> Descriptions, IReadOnlyList<SameAsLink> Links, string? Type, int? ConceptId);

public sealed class PrepareNewConceptHandler(IReadRepository<Concept> concepts, ISameAsLookup lookup)
    : IQueryHandler<PrepareNewConceptQuery, Result<NewConceptDto>>
{
    /// <summary>The most candidates asked of the lookup.</summary>
    public const int MaxCandidates = 5;

    public async ValueTask<Result<NewConceptDto>> Handle(PrepareNewConceptQuery query, CancellationToken ct)
    {
        var checkedName = NewConceptRules.Check(query.Name, query.Language, query.Type);
        if (!checkedName.IsSuccess) return Result<NewConceptDto>.Invalid(checkedName.ValidationErrors);
        var (name, language) = checkedName.Value;

        var lookedUp = query.LookUp
            ? await lookup.FindAsync(name, language, MaxCandidates, ct)
            : SameAsLookupResult.Off("wikidata", "Not looked up.");

        // Concepts that already link to a candidate's item: offered for reuse, and marked on the candidate.
        var byItem = new Dictionary<string, Concept>(StringComparer.Ordinal);
        foreach (var candidate in lookedUp.Candidates)
            if ((await concepts.ListAsync(new ConceptsWithSameAsSpec(candidate.Url), ct)).FirstOrDefault() is { } linked)
                byItem[candidate.Id] = linked;

        var existing = await NewConceptRules.LikeAsync(concepts, name, language, ct);
        foreach (var linked in byItem.Values.Where(c => existing.All(e => e.Id != c.Id)).DistinctBy(c => c.Id))
            existing.Add(NewConceptRules.Existing(linked, name, language, score: 1, sameItem: true));
        existing = [.. existing.Select(e => e with { SameItem = e.SameItem || byItem.Values.Any(c => c.Id == e.Id) })
            .OrderByDescending(e => e.SameItem || e.SameName).ThenByDescending(e => e.Score)];

        var candidates = lookedUp.Candidates.Select(c => new SameAsCandidateDto(c.Id, c.Url, c.Label, c.Description, c.Labels, c.Descriptions,
            c.Links, c.Type, byItem.TryGetValue(c.Id, out var linkedTo) ? linkedTo.Id : null)).ToList();
        var type = ConceptTypes.Find(query.Type?.Trim())?.Name ?? candidates.FirstOrDefault()?.Type ?? ConceptTypes.Thing;

        return new NewConceptDto(name, language, type, existing,
            new SameAsLookupDto(lookedUp.Source, lookedUp.Answered, lookedUp.Problem, candidates));
    }
}

/// <summary>
/// A new concept from a suggested name, once a person confirmed it: <see cref="Name"/> becomes its preferred label in
/// <see cref="Language"/>; <see cref="Labels"/> adds its names in other languages (the English and Arabic labels of the
/// Wikidata item chosen, as edited); <see cref="SameAs"/> the links confirmed. Without <see cref="AllowDuplicate"/>, a
/// concept with the same shown name, or linking to one of these links, is a conflict (reuse it, or say it is another
/// thing with the same name: Jordan the country and Jordan the river).
/// </summary>
public sealed record NewConceptRequest(
    string Name,
    string Language,
    string Type,
    IReadOnlyList<string>? SameAs = null,
    IReadOnlyList<LabelValue>? Labels = null,
    string? Description = null,
    bool AllowDuplicate = false);

/// <summary>Creates a concept from <see cref="NewConceptRequest"/>; the caller becomes its author.</summary>
public sealed record CreateConceptFromNameCommand(NewConceptRequest Request) : ICommand<Result<ConceptDto>>;

public sealed class CreateConceptFromNameHandler(IRepository<Concept> concepts, IAccessScopes access, TimeProvider clock)
    : ICommandHandler<CreateConceptFromNameCommand, Result<ConceptDto>>
{
    public async ValueTask<Result<ConceptDto>> Handle(CreateConceptFromNameCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<ConceptDto>.Unauthorized("Sign in first.");
        var request = command.Request;
        var checkedName = NewConceptRules.Check(request.Name, request.Language, request.Type);
        if (!checkedName.IsSuccess) return Result<ConceptDto>.Invalid(checkedName.ValidationErrors);
        var (name, language) = checkedName.Value;
        if (ConceptTypes.Find(request.Type?.Trim()) is null)
            return Result<ConceptDto>.Invalid(new ValidationError(nameof(request.Type), $"'{request.Type}' is not a concept type."));

        var values = new ConceptValues(request.Type!.Trim(), NewConceptRules.Labels(name, language, request.Labels), null, request.Description,
            request.SameAs, null);
        var sameAs = ConceptRules.CheckSameAs(values.SameAs); // a broken link is a 409 from the problems filter, as for any concept

        if (!request.AllowDuplicate)
        {
            var sameName = (await NewConceptRules.LikeAsync(concepts, name, language, ct)).Where(e => e.SameName).ToList();
            if (sameName.Count > 0)
                return Result<ConceptDto>.Conflict(
                    $"There is a concept named \"{name}\" already: {Describe(sameName)}. Use it, or create this one anyway (allowDuplicate) if it is another thing with the same name.");
            foreach (var url in sameAs)
                if ((await concepts.ListAsync(new ConceptsWithSameAsSpec(url), ct)).FirstOrDefault() is { } linked)
                    return Result<ConceptDto>.Conflict(
                        $"{linked.Id} ({linked.Slug}, \"{linked.NameIn(language)}\") links to {url} already. Use it, or create this one anyway (allowDuplicate).");
        }

        return await ConceptCreation.CreateAsync(concepts, values, me, clock.GetUtcNow(), ct);
    }

    private static string Describe(IEnumerable<ExistingConceptDto> concepts) =>
        string.Join(", ", concepts.Select(c => $"{c.Id} ({c.Slug}, {c.Type})"));
}

/// <summary>The checks and lookups the two use cases share.</summary>
public static class NewConceptRules
{
    /// <summary>The name trimmed (1 to 200 characters) and the language as a tag (ar, en-gb), or why not.</summary>
    public static Result<(string Name, string Language)> Check(string? name, string? language, string? type)
    {
        var text = (name ?? "").Trim();
        if (text.Length == 0) return Result<(string, string)>.Invalid(new ValidationError("name", "Give the name."));
        if (text.Length > ConceptRules.LabelMaxLength)
            return Result<(string, string)>.Invalid(new ValidationError("name", $"A name has at most {ConceptRules.LabelMaxLength} characters."));
        if (type is { Length: > 0 } && ConceptTypes.Find(type.Trim()) is null)
            return Result<(string, string)>.Invalid(new ValidationError("type", $"'{type}' is not a concept type."));
        try
        {
            return (text, ConceptRules.CheckLanguage(string.IsNullOrWhiteSpace(language) ? "en" : language));
        }
        catch (DomainException e)
        {
            return Result<(string, string)>.Invalid(new ValidationError("language", e.Message));
        }
    }

    /// <summary>
    /// The name as the preferred label in its language, then the other names given: a preferred name in the same
    /// language becomes an alternate one, and a name equal to one before it (same language, same search key) is dropped.
    /// </summary>
    public static IReadOnlyList<LabelValue> Labels(string name, string language, IReadOnlyList<LabelValue>? others)
    {
        var labels = new List<LabelValue> { new(language, name) };
        var seen = new HashSet<(string, string)> { (language, TextKey.For(name)) };
        var preferred = new HashSet<string> { language };
        foreach (var label in others ?? [])
        {
            if (string.IsNullOrWhiteSpace(label.Text) || string.IsNullOrWhiteSpace(label.Language)) continue;
            var lang = label.Language.Trim().ToLowerInvariant();
            if (!seen.Add((lang, TextKey.For(label.Text)))) continue;
            var kind = label.Kind == LabelKind.Preferred && !preferred.Add(lang) ? LabelKind.Alternate : label.Kind;
            labels.Add(new LabelValue(lang, label.Text.Trim(), kind));
        }
        return labels;
    }

    /// <summary>The active concepts with a name like <paramref name="name"/>, as <c>POST /concepts/match</c> ranks them.</summary>
    public static async Task<List<ExistingConceptDto>> LikeAsync(IReadRepositoryBase<Concept> concepts, string name, string language, CancellationToken ct)
    {
        var key = MatchKey.For(name);
        var stem = MatchKey.Stem(key);
        if (stem.Length == 0) return [];
        var candidates = await concepts.ListAsync(new ConceptsContainingSpec(stem, null, ConceptMatching.Candidates), ct);
        var ranked = ConceptMatching.Rank(name, key, candidates, language);
        var byId = candidates.ToDictionary(c => c.Id);
        return [.. ranked.Matches.Select(m => Existing(byId[m.Id], name, language, m.Score, sameItem: false))];
    }

    public static ExistingConceptDto Existing(Concept concept, string name, string language, double score, bool sameItem)
    {
        var key = MatchKey.For(name);
        var sameName = concept.Labels.Any(l => l.Kind != LabelKind.Hidden && MatchKey.FromTextKey(l.SearchKey) == key);
        return new ExistingConceptDto(concept.Id, concept.NameIn(language), concept.Type, concept.Slug, concept.Description, score, sameName,
            sameItem, concept.SameAs);
    }
}

/// <summary>Adding a concept: a slug made from the name and numbered when taken, or a given one that must be free.</summary>
internal static class ConceptCreation
{
    public static async Task<Result<ConceptDto>> CreateAsync(IRepository<Concept> concepts, ConceptValues values, string author, DateTimeOffset now,
        CancellationToken ct)
    {
        var concept = Concept.Create(values, author, now);
        if (values.Slug is { Length: > 0 })
        {
            if (await concepts.AnyAsync(new ConceptBySlugSpec(concept.Slug), ct))
                return Result<ConceptDto>.Conflict($"The slug '{concept.Slug}' is taken.");
        }
        else
        {
            var free = ConceptResults.FreeSlug(concept.Slug, await concepts.ListAsync(new SlugsLikeSpec(concept.Slug), ct));
            if (free != concept.Slug) concept = Concept.Create(values with { Slug = free }, author, now);
        }

        var missing = await ConceptChecks.MissingAsync(concepts, concept.Related, ct);
        if (missing.Count > 0) return Result<ConceptDto>.Invalid(ConceptChecks.MissingError(missing));

        await concepts.AddAsync(concept, ct);
        return ConceptDto.From(concept, await ConceptLookup.RefsAsync(concepts, concept.Related, null, ct));
    }
}
