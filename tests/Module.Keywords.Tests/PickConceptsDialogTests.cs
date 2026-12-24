using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.Module.Keywords.Dialogs;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.MudTail;

namespace soft.square.net.Module.Keywords.Tests;

/// <summary>
/// The pick-concepts dialog as the platform's text editor opens it for a keyword link: the selected words are searched for at
/// once, results are chosen by mouse or keyboard, nothing is chosen for the user.
/// </summary>
public sealed class PickConceptsDialogTests : BunitContext
{
    private readonly FakeApi _api = new();
    private readonly IDialogReference _dialog = Substitute.For<IDialogReference>();

    public PickConceptsDialogTests()
    {
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(_api, disposeHandler: false) { BaseAddress = new Uri("https://api.example/") });
        Services.AddLocalization();
        Services.AddSingleton(clients);
        Services.AddScoped<MudTailRuntime>();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<PickConceptsDialog> Open(string parameters)
    {
        _dialog.ReceivedWithAnyArgs(0).Close(null);
        var type = typeof(PickConceptsDialog).GetNestedType("Parameters", BindingFlags.NonPublic)!;
        var value = JsonSerializer.Deserialize(parameters, type, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var dialog = new Reference(value, _dialog);
        var cut = Render<PickConceptsDialog>(p => p.AddCascadingValue<IDialogReference>(dialog));
        cut.WaitForState(() => _api.Asked.Any(a => a.StartsWith("GET /api/keywords/concepts?", StringComparison.Ordinal)));
        return cut;
    }

    private string? ClosedWith()
    {
        var call = _dialog.ReceivedCalls().SingleOrDefault(c => c.GetMethodInfo().Name == nameof(IDialogReference.Close));
        return call is null ? null : JsonSerializer.Serialize(call.GetArguments()[0]);
    }

    [Fact]
    public void The_words_it_is_opened_with_are_searched_for_and_matched_at_once()
    {
        var cut = Open("""{ "search": " Alexandria " }""");

        cut.WaitForAssertion(() => cut.FindAll("[role=option]").Count.ShouldBe(2));
        cut.Find("input[type=search]").GetAttribute("value").ShouldBe("Alexandria");
        _api.Asked.ShouldContain(a => a.StartsWith("GET /api/keywords/concepts?") && a.Contains("search=Alexandria"));
        _api.Asked.ShouldContain("POST /api/keywords/concepts/match");
        ClosedWith().ShouldBeNull(); // nothing is chosen for the user
    }

    [Fact]
    public void Without_words_it_opens_as_before()
    {
        var cut = Open("{}");

        cut.WaitForAssertion(() => cut.FindAll("[role=option]").Count.ShouldBe(2));
        _api.Asked.ShouldNotContain(a => a.Contains("search=") || a.StartsWith("POST"));
    }

    [Theory]
    [InlineData("Enter")]
    [InlineData(" ")]
    public void A_result_is_chosen_by_keyboard(string key)
    {
        var cut = Open("""{ "search": "Alexandria" }""");
        cut.WaitForAssertion(() => cut.FindAll("[role=option]").Count.ShouldBe(2));

        // One stop for the Tab key, and the arrows move on from it.
        cut.FindAll("[role=option]").Select(o => o.GetAttribute("tabindex")).ShouldBe(["0", "-1"]);
        cut.Find("input[type=search]").KeyDown("ArrowDown");
        cut.FindAll("[role=option]")[0].KeyDown("ArrowDown");
        cut.FindAll("[role=option]")[1].Focus();
        cut.FindAll("[role=option]").Select(o => o.GetAttribute("tabindex")).ShouldBe(["-1", "0"]);
        cut.FindAll("[role=option]")[1].KeyDown(key);

        ClosedWith().ShouldNotBeNull().ShouldContain("\"ids\":[\"2\"]");
    }

    [Theory]
    [InlineData("Unknown port", "en")]
    [InlineData("ميناء مجهول", "ar")]
    public void When_nothing_matches_it_says_so_and_a_new_concept_is_in_the_words_language(string words, string language)
    {
        _api.Empty = true;

        var cut = Open(JsonSerializer.Serialize(new { search = words }));

        cut.WaitForAssertion(() => cut.Find("[role=status]").TextContent.ShouldContain(words));
        cut.FindAll("[role=option]").ShouldBeEmpty();
        cut.Find(".kw-label-language input").GetAttribute("value").ShouldBe(language);
    }

    [Fact]
    public void It_is_offered_by_capability_to_people_who_may_read_keywords()
    {
        var attribute = typeof(PickConceptsDialog).GetCustomAttribute<ClientDialogAttribute>().ShouldNotBeNull();
        attribute.Provides.ShouldContain(PickerCapabilities.Keyword);
        attribute.Permissions.ShouldBe(["keywords.read"]);
    }

    /// <summary>The host's side of the dialog: its parameters, and what it closed with.</summary>
    private sealed class Reference(object? parameters, IDialogReference inner) : IDialogReference
    {
        public string Id => "Module.Keywords/pick-concepts";
        public JsonElement? Parameters => null;
        public T? GetParameters<T>() => (T?)parameters;
        public void Close(object? data = null) => inner.Close(data);
        public void Cancel() => inner.Cancel();
    }

    /// <summary>The Keywords API: Alexandria the city and the library, or nothing.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private const string City = """{"id":1,"slug":"alexandria","type":"City","name":"Alexandria","languages":["en"],"alternateNames":[],"status":"Active","version":1}""";
        private const string Library = """{"id":2,"slug":"library-of-alexandria","type":"Place","name":"Library of Alexandria","languages":["en"],"alternateNames":[],"status":"Active","version":1}""";

        public bool Empty { get; set; }
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Asked.Add($"{request.Method} {request.RequestUri.PathAndQuery}");
            var json = path.EndsWith("/types", StringComparison.Ordinal) ? """[{"name":"Thing","label":"Thing","depth":0},{"name":"City","label":"City","depth":1}]"""
                : path.EndsWith("/match", StringComparison.Ordinal) ? "[]"
                : path.EndsWith("/lookup", StringComparison.Ordinal) ? "[]"
                : Empty ? """{"items":[],"page":1,"pageSize":20,"total":0}"""
                : $$"""{"items":[{{City}},{{Library}}],"page":1,"pageSize":20,"total":2}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }
}
