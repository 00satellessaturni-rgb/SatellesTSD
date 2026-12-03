using SatellesTSD.Core.Tax;

namespace SatellesTSD.Core.Store;

/// <summary>A group of companies that share one set of custom rules (Seaded → „Kohandatud reeglid…“): the rules are kept
/// per group, a company is in at most one group, and a company in none computes by the law's rule alone
/// (<see cref="CustomRules.None"/>). The built-in group (<see cref="BuiltInId"/>) is a group like the others — its rules are
/// edited, companies are put in it — but it is never renamed or deleted, so there is always one group to start from; it
/// does not reach a company outside it.</summary>
/// <param name="BuiltIn">The built-in group: not renamed, not deleted.</param>
/// <param name="Rules">The group's rules; <see cref="CustomRules.None"/> for a group with none set yet.</param>
public sealed record RulesGroup(Guid Id, string Name, bool BuiltIn, CustomRules Rules)
{
    /// <summary>The built-in group's fixed id, the same in every store (the schema's upgrade creates it).</summary>
    public static readonly Guid BuiltInId = new("5a7e1e55-0000-4000-8000-000000000001");

    /// <summary>The built-in group's name as the store keeps it (and a run summary records it): a name, so data, not a text
    /// of the window's; the window shows the group as the built-in one by <see cref="BuiltIn"/>.</summary>
    public const string BuiltInName = "Vaikimisi grupp";

    /// <summary>The group's name as it is kept and compared — one form of each letter (NFC: an Õ pasted as O and a tilde is
    /// the typed Õ), a single space between words, trimmed — or null for one that cannot be a name (blank). Two names
    /// that read the same are then the same text, so the check of a name taken cannot be passed by a look-alike.</summary>
    public static string? CleanName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null
            : string.Join(' ', name.Normalize(System.Text.NormalizationForm.FormC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Whether two names are the same group's name: trimmed, case ignored (Ö and ö, as the accountant reads them).</summary>
    public static bool SameName(string? a, string? b) =>
        string.Equals(CleanName(a), CleanName(b), StringComparison.OrdinalIgnoreCase);
}

/// <summary>A refusal of a change to the rules groups, with a stable code the window words.</summary>
public sealed class RulesGroupException(string code, string message) : InvalidOperationException(message)
{
    /// <summary>The built-in group cannot be renamed or deleted (<see cref="Variant"/> says which was asked).</summary>
    public const string BuiltIn = "RULES_GROUP_BUILT_IN";

    /// <summary>A group's name cannot be blank.</summary>
    public const string NameEmpty = "RULES_GROUP_NAME_EMPTY";

    /// <summary>Another group already has the name (trimmed, case ignored); <see cref="Subject"/> is the other group's name.</summary>
    public const string NameTaken = "RULES_GROUP_NAME_TAKEN";

    /// <summary>The group is no longer in the store (deleted meanwhile, e.g. from another window on the same store);
    /// <see cref="Subject"/> is the name the change knew it by, when known.</summary>
    public const string Gone = "RULES_GROUP_GONE";

    /// <summary><see cref="BuiltIn"/>'s case: the built-in group asked to be renamed.</summary>
    public const string RenameVariant = "rename";

    /// <summary><see cref="BuiltIn"/>'s case: the built-in group asked to be deleted.</summary>
    public const string DeleteVariant = "delete";

    public string Code { get; } = code;

    /// <summary>For <see cref="Gone"/>: the id of the group not found, so a caller that knows it by name can say which.</summary>
    public Guid? GroupId { get; init; }

    /// <summary>The name the refusal speaks of (the group that holds it, for <see cref="NameTaken"/>); null when none.</summary>
    public string? Subject { get; init; }

    /// <summary>Which case of the code (<see cref="RenameVariant"/> or <see cref="DeleteVariant"/>); null when the code has one.</summary>
    public string? Variant { get; init; }
}
