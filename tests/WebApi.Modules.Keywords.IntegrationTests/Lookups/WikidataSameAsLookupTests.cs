using System.Net;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Keywords.Infrastructure.Lookups;

namespace soft.square.net.WebApi.Modules.Keywords.IntegrationTests.Lookups;

/// <summary>The Wikidata lookup over a fake HTTP handler: what it asks, what it makes of the answers, its cache and its failures. No network.</summary>
public sealed class WikidataSameAsLookupTests : IDisposable
{
    private readonly FakeWikidata _wikidata = new();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly SameAsLookupOptions _options = new() { Endpoint = "https://wikidata.test/w/api.php", TimeoutSeconds = 2 };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _cache.Dispose();

    private WikidataSameAsLookup Lookup() =>
        new(new Clients(_wikidata, _options), _cache, Options.Create(_options), NullLogger<WikidataSameAsLookup>.Instance);

    private const string Search = """
        { "search": [
            { "id": "Q85", "label": "القاهرة", "description": "عاصمة مصر", "concepturi": "http://www.wikidata.org/entity/Q85" },
            { "id": "Q30650", "label": "محافظة القاهرة", "concepturi": "http://www.wikidata.org/entity/Q30650" },
            { "id": "P17", "label": "not an item" } ] }
        """;

    private const string Entities = """
        { "entities": {
            "Q85": {
              "labels": { "ar": { "language": "ar", "value": "القاهرة" }, "en": { "language": "en", "value": "Cairo" } },
              "descriptions": { "en": { "language": "en", "value": "capital of Egypt" } },
              "sitelinks": {
                "arwiki": { "site": "arwiki", "title": "القاهرة", "url": "https://ar.wikipedia.org/wiki/%D8%A7%D9%84%D9%82%D8%A7%D9%87%D8%B1%D8%A9" },
                "enwiki": { "site": "enwiki", "title": "Cairo", "url": "https://en.wikipedia.org/wiki/Cairo" } } },
            "Q30650": { "labels": { "en": { "language": "en", "value": "Cairo Governorate" } } } } }
        """;

    private static string Claims(params string[] classes) =>
        "{ \"claims\": { \"P31\": [" + string.Join(",", classes.Select(q =>
            $"{{ \"mainsnak\": {{ \"datavalue\": {{ \"value\": {{ \"entity-type\": \"item\", \"id\": \"{q}\" }}, \"type\": \"wikibase-entityid\" }} }} }}")) + "] } }";

    private void AnswerCairo()
    {
        _wikidata.Answer("action=wbsearchentities", Search);
        _wikidata.Answer("action=wbgetentities", Entities);
        _wikidata.Answer("entity=Q85&", Claims("Q5119", "Q1549591"));
        _wikidata.Answer("entity=Q30650&", Claims("Q204910"));
    }

    [Fact]
    public async Task FindsItemsWithTheirNamesArticlesAndType()
    {
        AnswerCairo();

        var result = await Lookup().FindAsync(" القاهرة ", "ar-EG", 5, Ct);

        result.Answered.ShouldBeTrue();
        result.Source.ShouldBe("wikidata");
        result.Candidates.Select(c => (c.Id, c.Url, c.Label, c.Type)).ShouldBe([
            ("Q85", "https://www.wikidata.org/wiki/Q85", "القاهرة", "City"),
            ("Q30650", "https://www.wikidata.org/wiki/Q30650", "محافظة القاهرة", "AdministrativeArea")]);
        var cairo = result.Candidates[0];
        cairo.Description.ShouldBe("عاصمة مصر");
        cairo.Labels["en"].ShouldBe("Cairo");
        cairo.Descriptions["en"].ShouldBe("capital of Egypt");
        cairo.Links.Select(l => (l.Site, l.Language, l.Title)).ShouldBe([("arwiki", "ar", "القاهرة"), ("enwiki", "en", "Cairo")]);
        result.Candidates[1].Links.ShouldBeEmpty();
    }

    [Fact]
    public async Task AsksWithAGenericUserAgentAndTheBaseLanguage()
    {
        AnswerCairo();

        await Lookup().FindAsync("القاهرة", "ar-EG", 3, Ct);

        var search = _wikidata.Requests.First(r => r.Uri.Query.Contains("wbsearchentities"));
        search.Uri.Host.ShouldBe("wikidata.test");
        search.Uri.Query.ShouldContain("language=ar&uselang=ar&limit=3");
        search.Uri.Query.ShouldContain("search=" + Uri.EscapeDataString("القاهرة"));
        search.UserAgent.ShouldBe(new SameAsLookupOptions().UserAgent);
        var entities = _wikidata.Requests.Single(r => r.Uri.Query.Contains("wbgetentities"));
        Uri.UnescapeDataString(entities.Uri.Query).ShouldContain("ids=Q85|Q30650&");
        Uri.UnescapeDataString(entities.Uri.Query).ShouldContain("languages=ar|en&sitefilter=arwiki|enwiki");
        _wikidata.Requests.Count.ShouldBe(4);
    }

    [Fact]
    public async Task KeepsAnAnswerPerNameAndLanguage()
    {
        AnswerCairo();
        var lookup = Lookup();

        await lookup.FindAsync("القاهرة", "ar", 5, Ct);
        var again = await lookup.FindAsync("الْقَاهِرَة", "ar", 5, Ct); // the same search key

        again.Candidates.Count.ShouldBe(2);
        _wikidata.Requests.Count.ShouldBe(4);
        await lookup.FindAsync("القاهرة", "en", 5, Ct);
        _wikidata.Requests.Count.ShouldBe(8);
    }

    [Fact]
    public async Task NothingFoundIsAnAnswerWithoutMoreRequests()
    {
        _wikidata.Answer("action=wbsearchentities", """{ "search": [] }""");

        var result = await Lookup().FindAsync("zzqx", "en", 5, Ct);

        result.Answered.ShouldBeTrue();
        result.Candidates.ShouldBeEmpty();
        _wikidata.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task AFailureIsAnAnswerThatSaysWhy()
    {
        _wikidata.Fail(HttpStatusCode.ServiceUnavailable);

        var result = await Lookup().FindAsync("Cairo", "en", 5, Ct);

        result.Answered.ShouldBeFalse();
        result.Problem.ShouldBe("Wikidata answered 503.");
    }

    [Fact]
    public async Task AnErrorInTheBodyIsAFailure()
    {
        _wikidata.Answer("action=wbsearchentities", """{ "error": { "code": "badvalue", "info": "Unrecognized value" } }""");

        var result = await Lookup().FindAsync("Cairo", "en", 5, Ct);

        result.Answered.ShouldBeFalse();
        result.Problem.ShouldBe("Wikidata refused the request: badvalue.");
    }

    [Fact]
    public async Task ASlowAnswerTimesOut()
    {
        _options.TimeoutSeconds = 1;
        _wikidata.Delay = TimeSpan.FromSeconds(30);

        var result = await Lookup().FindAsync("Cairo", "en", 5, Ct);

        result.Answered.ShouldBeFalse();
        result.Problem.ShouldBe("Wikidata did not answer within 1 seconds.");
    }

    [Fact]
    public async Task OffAsksNothing()
    {
        _options.Enabled = false;

        var result = await Lookup().FindAsync("Cairo", "en", 5, Ct);

        result.Answered.ShouldBeFalse();
        result.Problem!.ShouldContain("off");
        _wikidata.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("ar-EG", "ar")]
    [InlineData("EN", "en")]
    [InlineData("zh_Hant", "zh")]
    [InlineData("", "en")]
    [InlineData("1234", "en")]
    public void SearchesInTheBaseLanguage(string language, string expected) => WikidataSameAsLookup.BaseLanguage(language).ShouldBe(expected);

    /// <summary>What the module's container gives the lookup: the named client, with the settings' User-Agent.</summary>
    private sealed class Clients(HttpMessageHandler handler, SameAsLookupOptions options) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            name.ShouldBe(WikidataSameAsLookup.ClientName);
            var http = new HttpClient(handler, disposeHandler: false);
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", options.UserAgent);
            return http;
        }
    }

    /// <summary>Answers by a part of the query; records every request.</summary>
    private sealed class FakeWikidata : HttpMessageHandler
    {
        private readonly List<(string Part, string Body)> _answers = [];
        private HttpStatusCode? _failure;

        public List<(Uri Uri, string UserAgent)> Requests { get; } = [];
        public TimeSpan Delay { get; set; }

        public void Answer(string queryPart, string json) => _answers.Add((queryPart, json));

        public void Fail(HttpStatusCode status) => _failure = status;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests) Requests.Add((request.RequestUri!, request.Headers.UserAgent.ToString()));
            if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);
            if (_failure is { } status) return new HttpResponseMessage(status);
            var query = request.RequestUri!.Query;
            var body = _answers.FirstOrDefault(a => query.Contains(a.Part, StringComparison.Ordinal)).Body ?? """{ "claims": {} }""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
