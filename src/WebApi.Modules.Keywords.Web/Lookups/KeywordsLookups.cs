using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts.Lookups;
using soft.square.net.WebApi.Modules.Keywords.Core.ConceptAggregate;
using soft.square.net.WebApi.Modules.Keywords.Infrastructure.Data;

namespace soft.square.net.WebApi.Modules.Keywords.Web.Lookups;

/// <summary>
/// The module's lookups, served by the host under <c>/api/keywords/lookups/{name}</c> from the tenant's database, for
/// other modules' pickers, filters and server-side checks (a DynamicFields Lookup property, a report filter).
/// <list type="bullet">
/// <item><c>keywords.concepts</c>: the tenant's active concepts (retired ones are left out, but a saved key of one still
/// resolves to nothing rather than failing). Key = the concept id, text = its preferred name in the request's language
/// (<c>en</c> or <c>ar</c>), else its main name. Searched on the main, English and Arabic names and the slug; filter and
/// column <c>Type</c> (the schema.org type: Person, Place, Organization...). Needs <c>keywords.read</c>.</item>
/// </list>
/// The <c>Module.Keywords/pick-concepts</c> dialog (<c>picker:keyword</c>, <c>picker:concept</c>) is the richer way to
/// choose concepts in a form (every language and alternate name, suggestions, adding a new one); this lookup is for the
/// platform's generic lookup controls and for checks on the server.
/// </summary>
public sealed class KeywordsLookups : ILookupModule
{
    public const string Concepts = "concepts";

    public void Register(ILookupBuilder lookups) =>
        lookups.For<ConceptLookupRow>(Concepts)
            .Label("Keywords", "The tenant's concepts (people, places, organisations, topics), by their preferred names.")
            .Permission(KeywordsPermissions.Read)
            .Source(ConceptLookupRow.Query)
            .Key(c => c.Id)
            .Text(c => c.Name)
            .Text("en", c => c.NameEn ?? c.Name)
            .Text("ar", c => c.NameAr ?? c.Name)
            .SearchOn(nameof(ConceptLookupRow.Name), nameof(ConceptLookupRow.NameEn), nameof(ConceptLookupRow.NameAr), nameof(ConceptLookupRow.Slug))
            .FilterOn(nameof(ConceptLookupRow.Type), "Type")
            .OrderBy(c => c.Name)
            .Columns(nameof(ConceptLookupRow.Type), nameof(ConceptLookupRow.Slug));
}

/// <summary>One row of <c>keywords.concepts</c>: an active concept with its English and Arabic preferred names.</summary>
public sealed class ConceptLookupRow
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? NameEn { get; set; }
    public string? NameAr { get; set; }
    public string Slug { get; set; } = "";
    public string Type { get; set; } = "";

    public static IQueryable<ConceptLookupRow> Query(IServiceProvider services) =>
        services.GetRequiredService<KeywordsDbContext>().Concepts.AsNoTracking()
            .Where(c => c.Status == ConceptStatus.Active)
            .Select(c => new ConceptLookupRow
            {
                Id = c.Id,
                Name = c.Name,
                NameEn = c.Labels.Where(l => l.Kind == LabelKind.Preferred && l.Language == "en").Select(l => l.Text).FirstOrDefault(),
                NameAr = c.Labels.Where(l => l.Kind == LabelKind.Preferred && l.Language == "ar").Select(l => l.Text).FirstOrDefault(),
                Slug = c.Slug,
                Type = c.Type
            });
}
