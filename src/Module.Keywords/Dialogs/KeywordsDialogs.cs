namespace soft.square.net.Module.Keywords;

/// <summary>
/// The dialogs this module provides to every module (IModuleDialogs), and what they answer. Other modules do not
/// reference this assembly: they use the id and the JSON shape, which is the contract.
/// </summary>
public static class KeywordsDialogs
{
    /// <summary>
    /// Choose concepts. Parameters <c>{ multiple?: bool, selected?: [ids], type?: "Person", language?: "ar",
    /// exclude?: [ids], suggestions?: [names] }</c>; result <c>{ ids: [...], items: [{ id, text, detail }], concepts: [{ id, name, type, slug }] }</c>,
    /// ids as strings, in the order chosen. <c>type</c> offers only that schema.org type; <c>language</c> names them in
    /// that language; <c>suggestions</c> are names shown as chips (an AI's keywords): a click searches for one and
    /// matches it (<c>POST /concepts/match</c>), and offers to add it as a new concept when nothing matches. Nothing is
    /// chosen until the user picks.
    /// </summary>
    public const string PickConcepts = "Module.Keywords/pick-concepts";

    /// <summary>
    /// Create a concept from a suggested name (Module.Seo's keyword suggestions, Module.Ai's), or reuse one already
    /// there. Parameters <c>{ name: "القاهرة", language?: "ar", type?: "City", description?: "…" }</c> (<c>type</c> and
    /// <c>description</c> are the caller's guesses: an AI's); result <c>{ ids: [id], concepts: [{ id, name, type, slug }],
    /// created: bool }</c>, the same shape as <see cref="PickConcepts"/>' with <c>created</c> false when the editor chose
    /// an existing concept. The server looks the name up on Wikidata (sameAs candidates with English and Arabic labels
    /// and Wikipedia articles) and the editor confirms one, or none, before anything is created. Needs
    /// <c>keywords.manage</c>; without it the dialog says so and shows the name to copy. Nothing when cancelled.
    /// </summary>
    public const string CreateConcept = "Module.Keywords/create-concept";

    /// <summary>What <see cref="CreateConcept"/> answers.</summary>
    public sealed record CreatedConcept(List<string> Ids, List<PickedConcept> Concepts, bool Created);

    /// <summary>What <see cref="PickConcepts"/> answers.</summary>
    public sealed record Picked(List<string> Ids, List<PickedConcept> Concepts);

    /// <summary>A chosen concept, named, so the caller can show it (or keep a snapshot) without a lookup.</summary>
    public sealed record PickedConcept(string Id, string Name, string Type, string Slug);
}
