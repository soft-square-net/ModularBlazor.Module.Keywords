using Ardalis.Specification;
using soft.square.net.WebApi.Modules.Keywords.Core.ConceptAggregate;
using soft.square.net.WebApi.Modules.Keywords.Core.ConceptAggregate.Specifications;
using soft.square.net.WebApi.Modules.Keywords.Core.Interfaces;
using soft.square.net.WebApi.Modules.Keywords.UseCases.Concepts;

namespace soft.square.net.WebApi.Modules.Keywords.UnitTests.UseCases.Concepts;

/// <summary>Creating a concept from a suggested name: what is there already, the sameAs candidates, the checks. No network: the lookup is a fake.</summary>
public class NewConceptTests
{
    private const string Q85 = "https://www.wikidata.org/wiki/Q85";
    private readonly IRepository<Concept> _concepts = Substitute.For<IRepository<Concept>, IReadRepository<Concept>>();
    private readonly IAccessScopes _access = Substitute.For<IAccessScopes>();
    private readonly ISameAsLookup _lookup = Substitute.For<ISameAsLookup>();
    private readonly TestClock _clock = new();
    private int _ids;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public NewConceptTests()
    {
        _access.UserId.Returns("user-1");
        _concepts.AddAsync(Arg.Any<Concept>(), Arg.Any<CancellationToken>()).Returns(call => call.Arg<Concept>());
        _concepts.ListAsync(Arg.Any<ISpecification<Concept>>(), Arg.Any<CancellationToken>()).Returns([]);
        _concepts.ListAsync(Arg.Any<ISpecification<Concept, string>>(), Arg.Any<CancellationToken>()).Returns([]);
        _lookup.FindAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SameAsLookupResult("wikidata", true, [Cairo(), CairoGovernorate()]));
    }

    private static SameAsCandidate Cairo() => new("Q85", Q85, "القاهرة", "عاصمة مصر",
        new Dictionary<string, string> { ["ar"] = "القاهرة", ["en"] = "Cairo" },
        new Dictionary<string, string> { ["ar"] = "عاصمة مصر", ["en"] = "capital of Egypt" },
        [new SameAsLink("arwiki", "ar", "القاهرة", "https://ar.wikipedia.org/wiki/%D8%A7%D9%84%D9%82%D8%A7%D9%87%D8%B1%D8%A9"),
         new SameAsLink("enwiki", "en", "Cairo", "https://en.wikipedia.org/wiki/Cairo")],
        "City");

    private static SameAsCandidate CairoGovernorate() => new("Q30650", "https://www.wikidata.org/wiki/Q30650", "محافظة القاهرة", null,
        new Dictionary<string, string>(), new Dictionary<string, string>(), [], "AdministrativeArea");

    private Concept Stored(string type, string[]? sameAs, params LabelValue[] labels)
    {
        var concept = Concept.Create(new ConceptValues(type, labels, SameAs: sameAs), "user-1", _clock.Now);
        typeof(Concept).GetProperty("Id")!.SetValue(concept, ++_ids);
        return concept;
    }

    /// <summary>The concepts whose names contain the stem (what ConceptsContainingSpec reads).</summary>
    private void Named(params Concept[] concepts) =>
        _concepts.ListAsync(Arg.Is<ISpecification<Concept>>(s => s is ConceptsContainingSpec), Arg.Any<CancellationToken>()).Returns([.. concepts]);

    /// <summary>The concepts that link to a URL (what ConceptsWithSameAsSpec reads), for every URL.</summary>
    private void Linking(params Concept[] concepts) =>
        _concepts.ListAsync(Arg.Is<ISpecification<Concept>>(s => s is ConceptsWithSameAsSpec), Arg.Any<CancellationToken>()).Returns([.. concepts]);

    private PrepareNewConceptHandler Prepare() => new((IReadRepository<Concept>)_concepts, _lookup);

    private CreateConceptFromNameHandler Create() => new(_concepts, _access, _clock);

    [Fact]
    public async Task PrepareGivesTheCandidatesAndTheCallersType()
    {
        var result = await Prepare().Handle(new PrepareNewConceptQuery("  القاهرة ", "AR", "City"), Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Name.ShouldBe("القاهرة");
        result.Value.Language.ShouldBe("ar");
        result.Value.Type.ShouldBe("City");
        result.Value.Existing.ShouldBeEmpty();
        result.Value.Lookup.Answered.ShouldBeTrue();
        result.Value.Lookup.Candidates.Select(c => (c.Id, c.Type, c.ConceptId)).ShouldBe([("Q85", "City", (int?)null), ("Q30650", "AdministrativeArea", null)]);
        result.Value.Lookup.Candidates[0].Labels["en"].ShouldBe("Cairo");
        await _lookup.Received(1).FindAsync("القاهرة", "ar", PrepareNewConceptHandler.MaxCandidates, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PrepareTakesTheFirstCandidatesTypeWithoutOneFromTheCaller()
    {
        (await Prepare().Handle(new PrepareNewConceptQuery("القاهرة", "ar"), Ct)).Value.Type.ShouldBe("City");

        _lookup.FindAsync(default!, default!, default, default).ReturnsForAnyArgs(new SameAsLookupResult("wikidata", true, []));
        (await Prepare().Handle(new PrepareNewConceptQuery("القاهرة", "ar"), Ct)).Value.Type.ShouldBe(ConceptTypes.Thing);
    }

    [Fact]
    public async Task PrepareOffersTheConceptsWithTheSameNameOrTheSameItem()
    {
        var cairo = Stored("City", null, new LabelValue("en", "Cairo"), new LabelValue("ar", "القاهره"));
        var university = Stored("EducationalOrganization", null, new LabelValue("ar", "جامعة القاهرة"));
        var linked = Stored("City", [Q85], new LabelValue("en", "Al-Qahira"));
        Named(university, cairo);
        _concepts.ListAsync(Arg.Is<ISpecification<Concept>>(s => s is ConceptsWithSameAsSpec), Arg.Any<CancellationToken>())
            .Returns([linked], [], []); // Q85 is linked; the governorate is not

        var result = await Prepare().Handle(new PrepareNewConceptQuery("القاهرة", "ar"), Ct);

        result.Value.Existing.Select(e => (e.Id, e.SameName, e.SameItem)).ShouldBe(
            [(cairo.Id, true, false), (linked.Id, false, true), (university.Id, false, false)]);
        result.Value.Lookup.Candidates.Select(c => c.ConceptId).ShouldBe([linked.Id, null]);
    }

    [Fact]
    public async Task PrepareCanSkipTheLookup()
    {
        var result = await Prepare().Handle(new PrepareNewConceptQuery("Cairo", "en", LookUp: false), Ct);

        result.Value.Lookup.Answered.ShouldBeFalse();
        result.Value.Lookup.Candidates.ShouldBeEmpty();
        await _lookup.DidNotReceiveWithAnyArgs().FindAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task PrepareSaysWhenTheLookupDidNotAnswer()
    {
        _lookup.FindAsync(default!, default!, default, default).ReturnsForAnyArgs(new SameAsLookupResult("wikidata", false, [], "Wikidata did not answer within 6 seconds."));

        var result = await Prepare().Handle(new PrepareNewConceptQuery("Cairo", "en"), Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Lookup.Problem.ShouldBe("Wikidata did not answer within 6 seconds.");
    }

    [Theory]
    [InlineData("", "en", null, "name")]
    [InlineData("Cairo", "not a language", null, "language")]
    [InlineData("Cairo", "en", "Town", "type")]
    public async Task PrepareRefusesWhatIsNotAName(string name, string language, string? type, string field)
    {
        var result = await Prepare().Handle(new PrepareNewConceptQuery(name, language, type), Ct);

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.ValidationErrors.Single().Identifier.ShouldBe(field);
    }

    [Fact]
    public async Task CreateMakesTheNameItsPreferredLabelWithTheConfirmedLinks()
    {
        var request = new NewConceptRequest("القاهرة", "ar", "City", [Q85, "https://en.wikipedia.org/wiki/Cairo"],
            [new LabelValue("en", "Cairo"), new LabelValue("ar", "قاهرة المعز"), new LabelValue("ar", "القاهرة")], "عاصمة مصر");

        var result = await Create().Handle(new CreateConceptFromNameCommand(request), Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Name.ShouldBe("القاهرة");
        result.Value.Type.ShouldBe("City");
        result.Value.Slug.ShouldBe("القاهرة");
        result.Value.Description.ShouldBe("عاصمة مصر");
        result.Value.SameAs.ShouldBe([Q85, "https://en.wikipedia.org/wiki/Cairo"]);
        result.Value.Labels.ShouldBe([new LabelValue("ar", "القاهرة"), new LabelValue("en", "Cairo"), new LabelValue("ar", "قاهرة المعز", LabelKind.Alternate)]);
        result.Value.CreatedBy.ShouldBe("user-1");
    }

    [Fact]
    public async Task CreateStopsAtAConceptWithTheSameNameUnlessAllowed()
    {
        var jordan = Stored("Country", null, new LabelValue("en", "Jordan"), new LabelValue("ar", "الأردن"));
        Named(jordan);
        var request = new NewConceptRequest("Jordan", "en", "Person");

        var refused = await Create().Handle(new CreateConceptFromNameCommand(request), Ct);
        refused.Status.ShouldBe(ResultStatus.Conflict);
        refused.Errors.Single().ShouldContain($"{jordan.Id} (jordan, Country)");
        await _concepts.DidNotReceiveWithAnyArgs().AddAsync(default!, default);

        var allowed = await Create().Handle(new CreateConceptFromNameCommand(request with { AllowDuplicate = true }), Ct);
        allowed.IsSuccess.ShouldBeTrue();
        allowed.Value.Type.ShouldBe("Person");
    }

    [Fact]
    public async Task CreateStopsAtAConceptLinkingToTheSameItem()
    {
        Linking(Stored("City", [Q85], new LabelValue("en", "Al-Qahira")));

        var result = await Create().Handle(new CreateConceptFromNameCommand(new NewConceptRequest("القاهرة", "ar", "City", [Q85])), Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Errors.Single().ShouldContain(Q85);
    }

    [Fact]
    public async Task CreateNeedsAKnownTypeAndASignedInCaller()
    {
        (await Create().Handle(new CreateConceptFromNameCommand(new NewConceptRequest("Cairo", "en", "Town")), Ct)).Status.ShouldBe(ResultStatus.Invalid);

        _access.UserId.Returns((string?)null);
        (await Create().Handle(new CreateConceptFromNameCommand(new NewConceptRequest("Cairo", "en", "City")), Ct)).Status.ShouldBe(ResultStatus.Unauthorized);
    }

    [Fact]
    public void LabelsPutTheNameFirstAndKeepOnePreferredPerLanguage()
    {
        var labels = NewConceptRules.Labels("Messi", "en",
            [new LabelValue("EN", "Lionel Messi"), new LabelValue("ar", "ميسي"), new LabelValue("en", "MESSI"), new LabelValue("fr", " "), new LabelValue("ar", "ليونيل ميسي", LabelKind.Alternate)]);

        labels.ShouldBe([new LabelValue("en", "Messi"), new LabelValue("en", "Lionel Messi", LabelKind.Alternate), new LabelValue("ar", "ميسي"),
            new LabelValue("ar", "ليونيل ميسي", LabelKind.Alternate)]);
    }

    [Theory]
    [InlineData(new[] { "Q5" }, "Person")]
    [InlineData(new[] { "Q43229", "Q891723" }, "Corporation")]
    [InlineData(new[] { "Q891723", "Q43229" }, "Corporation")]
    [InlineData(new[] { "Q515", "Q5119" }, "City")]
    [InlineData(new[] { "Q123456789" }, null)]
    [InlineData(new string[0], null)]
    public void WikidataClassesSuggestAType(string[] classes, string? type) => WikidataTypes.Guess(classes).ShouldBe(type);
}
