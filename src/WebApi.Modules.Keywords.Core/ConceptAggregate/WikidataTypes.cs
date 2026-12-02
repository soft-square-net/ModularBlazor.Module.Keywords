namespace soft.square.net.WebApi.Modules.Keywords.Core.ConceptAggregate;

/// <summary>
/// The schema.org type (<see cref="ConceptTypes"/>) a Wikidata item's "instance of" (P31) values suggest: a short
/// table of the common classes. A guess the editor confirms, never a rule.
/// </summary>
public static class WikidataTypes
{
    /// <summary>Wikidata's "instance of" property.</summary>
    public const string InstanceOf = "P31";

    private static readonly Dictionary<string, string> ByClass = new(StringComparer.Ordinal)
    {
        ["Q5"] = "Person",                               // human
        ["Q15632617"] = "Person",                        // fictional human
        ["Q6256"] = "Country",                           // country
        ["Q3624078"] = "Country",                        // sovereign state
        ["Q7275"] = "Country",                           // state
        ["Q515"] = "City",                               // city
        ["Q1549591"] = "City",                           // big city
        ["Q1637706"] = "City",                           // city with millions of inhabitants
        ["Q5119"] = "City",                              // capital
        ["Q3957"] = "City",                              // town
        ["Q10864048"] = "AdministrativeArea",            // first-level administrative division
        ["Q13220204"] = "AdministrativeArea",            // second-level administrative division
        ["Q204910"] = "AdministrativeArea",              // governorate of Egypt
        ["Q107390"] = "AdministrativeArea",              // federated state
        ["Q570116"] = "LandmarksOrHistoricalBuildings",  // tourist attraction
        ["Q4989906"] = "LandmarksOrHistoricalBuildings", // monument
        ["Q839954"] = "LandmarksOrHistoricalBuildings",  // archaeological site
        ["Q476028"] = "SportsTeam",                      // association football club
        ["Q6979593"] = "SportsTeam",                     // national association football team
        ["Q12973014"] = "SportsTeam",                    // sports team
        ["Q3918"] = "EducationalOrganization",           // university
        ["Q3914"] = "EducationalOrganization",           // school
        ["Q327333"] = "GovernmentOrganization",          // government agency
        ["Q192350"] = "GovernmentOrganization",          // ministry
        ["Q11032"] = "NewsMediaOrganization",            // newspaper
        ["Q1153191"] = "NewsMediaOrganization",          // online newspaper
        ["Q192283"] = "NewsMediaOrganization",           // news agency
        ["Q1616075"] = "NewsMediaOrganization",          // television station
        ["Q4830453"] = "Corporation",                    // business
        ["Q891723"] = "Corporation",                     // public company
        ["Q6881511"] = "Corporation",                    // enterprise
        ["Q783794"] = "Corporation",                     // company
        ["Q43229"] = "Organization",                     // organization
        ["Q163740"] = "Organization",                    // nonprofit organization
        ["Q7278"] = "Organization",                      // political party
        ["Q484652"] = "Organization",                    // international organization
        ["Q16510064"] = "SportsEvent",                   // sporting event
        ["Q500834"] = "SportsEvent",                     // tournament
        ["Q1656682"] = "Event",                          // event
        ["Q198"] = "Event",                              // war
        ["Q40231"] = "Event",                            // public election
        ["Q11424"] = "Movie",                            // film
        ["Q5398426"] = "TVSeries",                       // television series
        ["Q7725634"] = "Book",                           // literary work
        ["Q571"] = "Book",                               // book
        ["Q7366"] = "MusicRecording",                    // song
        ["Q134556"] = "MusicRecording",                  // single
        ["Q7397"] = "SoftwareApplication",               // software
        ["Q7889"] = "SoftwareApplication",               // video game
        ["Q431289"] = "Brand",                           // brand
        ["Q2424752"] = "Product",                        // product
        ["Q16521"] = "Taxon",                            // taxon
        ["Q12136"] = "MedicalCondition",                 // disease
        ["Q929833"] = "MedicalCondition",                // rare disease
        ["Q1151885"] = "DefinedTerm",                    // concept
        ["Q11862829"] = "DefinedTerm",                   // academic discipline
    };

    /// <summary>
    /// The type the table gives <paramref name="classes"/> (Q-ids, in Wikidata's order): the first known one, unless
    /// a later one is narrower (an organization that is also a public company is a company). Null when none is known.
    /// </summary>
    public static string? Guess(IEnumerable<string> classes)
    {
        string? best = null;
        foreach (var q in classes)
        {
            if (!ByClass.TryGetValue(q, out var type)) continue;
            if (best is null || (type != best && ConceptTypes.IsA(type, best))) best = type;
        }
        return best;
    }
}
