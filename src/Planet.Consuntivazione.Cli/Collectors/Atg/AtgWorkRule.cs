namespace Planet.Consuntivazione.Collectors.Atg;

/// <summary>
/// Decides whether an ATG hierarchy counts as work time. ATG records the whole day,
/// so company hierarchies include lunch, and non-company ones (e.g. "me / ...") are personal.
/// </summary>
public static class AtgWorkRule
{
    private const string CompanyTerm = "planet";
    private static readonly HashSet<string> NonWorkTerms = ["pre-pranzo", "pranzo", "post-pranzo"];

    /// <param name="category">Hierarchy name as produced by <see cref="AtgCollector"/>, e.g. "planet / garavot10".</param>
    public static bool IsWork(string? category)
    {
        if (string.IsNullOrEmpty(category))
            return false;

        var terms = category.Split(AtgCollector.TermSeparator);
        return terms[0] == CompanyTerm && !terms.Any(NonWorkTerms.Contains);
    }
}
