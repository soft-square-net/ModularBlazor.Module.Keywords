namespace soft.square.net.WebApi.Modules.Keywords.Infrastructure.Lookups;

/// <summary>
/// The <c>sameAs</c> lookup's settings (section <c>Keywords:SameAs</c>; defaults in the manifest). Off where the
/// server has no way out to the internet; the create-concept dialog then asks for the links by hand.
/// </summary>
public sealed class SameAsLookupOptions
{
    public const string Section = "Keywords:SameAs";

    /// <summary>Whether to ask Wikidata at all.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Wikidata's action API.</summary>
    public string Endpoint { get; set; } = "https://www.wikidata.org/w/api.php";

    /// <summary>
    /// Sent with every request, as Wikimedia's policy asks: the software and where it comes from, never a person.
    /// </summary>
    public string UserAgent { get; set; } = "ModularBlazor-Keywords/0.1 (+https://github.com/soft-square-net/ModularBlazor.Module.Keywords)";

    /// <summary>The longest one lookup may take, all requests together; then the dialog goes on without candidates.</summary>
    public int TimeoutSeconds { get; set; } = 6;

    /// <summary>How long an answer is kept (per name and language); a failure is kept one minute.</summary>
    public int CacheMinutes { get; set; } = 60;

    /// <summary>The languages whose labels, descriptions and Wikipedia articles come with each candidate, besides the one searched.</summary>
    public string Languages { get; set; } = "en,ar";
}
