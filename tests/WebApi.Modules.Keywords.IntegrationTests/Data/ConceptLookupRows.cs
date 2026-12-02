using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Keywords.Core.ConceptAggregate;
using soft.square.net.WebApi.Modules.Keywords.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Keywords.Web.Lookups;

namespace soft.square.net.WebApi.Modules.Keywords.IntegrationTests.Data;

/// <summary>
/// The rows the <c>keywords.concepts</c> lookup reads, on a real database: active concepts of the tenant only, with
/// their English and Arabic preferred names, and a search on them that translates to SQL.
/// </summary>
public sealed class ConceptLookupRows : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);
    private readonly KeywordsDatabase _database = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private async Task<Concept> AddAsync(string type, string tenant, params LabelValue[] labels)
    {
        await using var context = _database.For(tenant);
        return await new EfRepository<Concept>(context).AddAsync(Concept.Create(new ConceptValues(type, labels), "user-1", Now), Ct);
    }

    private static IServiceProvider Services(KeywordsDbContext context) =>
        new ServiceCollection().AddSingleton(context).BuildServiceProvider();

    [Fact]
    public async Task ListTheTenantsActiveConceptsWithTheirNames()
    {
        await AddAsync("Person", "acme", new LabelValue("en", "Lionel Messi"), new LabelValue("ar", "ليونيل ميسي"),
            new LabelValue("en", "Leo", LabelKind.Alternate));
        await AddAsync("City", "acme", new LabelValue("ar", "القاهرة"));
        var retired = await AddAsync("Thing", "acme", new LabelValue("en", "Old topic"));
        await AddAsync("Person", "globex", new LabelValue("en", "Not yours"));
        await using (var context = _database.For("acme"))
        {
            var repository = new EfRepository<Concept>(context);
            var concept = (await context.Concepts.SingleAsync(c => c.Id == retired.Id, Ct));
            concept.Retire(Now);
            await repository.UpdateAsync(concept, Ct);
        }

        await using var acme = _database.For("acme");
        var rows = await ConceptLookupRow.Query(Services(acme)).OrderBy(r => r.Id).ToListAsync(Ct);

        rows.Select(r => (r.Type, r.NameEn, r.NameAr)).ShouldBe([("Person", "Lionel Messi", "ليونيل ميسي"), ("City", null, "القاهرة")]);
        rows[1].Name.ShouldBe("القاهرة");
    }

    [Fact]
    public async Task SearchesTheArabicName()
    {
        await AddAsync("Person", "acme", new LabelValue("en", "Lionel Messi"), new LabelValue("ar", "ليونيل ميسي"));
        await AddAsync("Person", "acme", new LabelValue("en", "Mohamed Salah"));

        await using var acme = _database.For("acme");
        var found = await ConceptLookupRow.Query(Services(acme))
            .Where(r => r.NameAr != null && r.NameAr.ToLower().Contains("ميسي") && r.Type == "Person")
            .Select(r => r.NameEn).ToListAsync(Ct);

        found.ShouldBe(["Lionel Messi"]);
    }
}
