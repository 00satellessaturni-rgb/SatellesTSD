using SatellesTSD.Core.Store;
using SatellesTSD.Core.Tax;

namespace SatellesTSD.Infrastructure;

/// <summary>The custom rules' half of the store: the groups of companies that share one set of rules (store schema v18),
/// each company in at most one group — its own column, so it can never be in two — or in none, the law's rule.</summary>
public sealed partial class SqliteStore
{
    private const string GroupSelect = "SELECT g.id, g.name, g.built_in, g.rules_json FROM rules_group g";

    public CustomRules CustomRules(Guid companyId) => CompanyRulesGroup(companyId)?.Rules ?? Core.Tax.CustomRules.None;

    public IReadOnlyList<RulesGroup> RulesGroups() =>
        HasRulesGroups
            ? Query(GroupSelect, ReadGroup).OrderByDescending(g => g.BuiltIn).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList()
            : [];

    public RulesGroup AddRulesGroup(string name)
    {
        using var tx = Tx();
        var clean = FreeGroupName(name, except: null);
        var group = new RulesGroup(Guid.NewGuid(), clean, false, Core.Tax.CustomRules.None);
        Exec(
            "INSERT INTO rules_group (id, name, built_in, rules_json, changed_at) VALUES ($id, $name, 0, $json, $at)",
            ("$id", G(group.Id)), ("$name", clean), ("$json", group.Rules.ToJson()), ("$at", T(Now())));
        tx.Commit();
        return group;
    }

    public void RenameRulesGroup(Guid groupId, string name)
    {
        using var tx = Tx();
        RefuseBuiltIn(FindGroup(groupId), RulesGroupException.RenameVariant);
        var clean = FreeGroupName(name, except: groupId);
        Exec("UPDATE rules_group SET name = $name, changed_at = $at WHERE id = $id", ("$id", G(groupId)), ("$name", clean), ("$at", T(Now())));
        tx.Commit();
    }

    public void DeleteRulesGroup(Guid groupId)
    {
        using var tx = Tx();
        RefuseBuiltIn(FindGroup(groupId), RulesGroupException.DeleteVariant);
        // its companies first: they go to no group (the law's rule), and the reference never points at nothing
        Exec("UPDATE company SET rules_group_id = NULL WHERE rules_group_id = $id", ("$id", G(groupId)));
        Exec("DELETE FROM rules_group WHERE id = $id", ("$id", G(groupId)));
        tx.Commit();
    }

    public void SaveRulesGroupRules(Guid groupId, CustomRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        using var tx = Tx();
        var changed = Exec("UPDATE rules_group SET rules_json = $json, changed_at = $at WHERE id = $id", ("$id", G(groupId)), ("$json", rules.ToJson()), ("$at", T(Now())));
        if (changed == 0)
        {
            throw GroupGone(groupId);
        }

        tx.Commit();
    }

    public void SetCompanyRulesGroup(Guid companyId, Guid? groupId)
    {
        using var tx = Tx();
        if (groupId is { } id)
        {
            FindGroup(id);
        }

        // one column: putting the company in a group takes it out of the one it was in
        var changed = Exec("UPDATE company SET rules_group_id = $group WHERE id = $id", ("$id", G(companyId)), ("$group", groupId is { } g ? G(g) : null));
        if (changed == 0)
        {
            throw new KeyNotFoundException($"Company {companyId} is not in the store.");
        }

        tx.Commit();
    }

    public RulesGroup? CompanyRulesGroup(Guid companyId) =>
        HasRulesGroups
            ? Query(GroupSelect + " JOIN company c ON c.rules_group_id = g.id WHERE c.id = $company", ReadGroup, ("$company", G(companyId))).SingleOrDefault()
            : null;

    public IReadOnlyDictionary<Guid, Guid> CompanyRulesGroups() =>
        HasRulesGroups
            ? Query("SELECT id, rules_group_id FROM company WHERE rules_group_id IS NOT NULL", r => (Company: Guid.Parse(r.GetString(0)), Group: Guid.Parse(r.GetString(1))))
                .ToDictionary(x => x.Company, x => x.Group)
            : new Dictionary<Guid, Guid>();

    private RulesGroup FindGroup(Guid groupId) =>
        Query(GroupSelect + " WHERE g.id = $id", ReadGroup, ("$id", G(groupId))).SingleOrDefault()
        ?? throw GroupGone(groupId);

    /// <summary>A group the change names is not in the store: coded, not a bare KeyNotFoundException, because the one real
    /// way to it is a group deleted meanwhile from another window on the same store, and the accountant must read why.</summary>
    private static RulesGroupException GroupGone(Guid groupId) =>
        new(RulesGroupException.Gone, $"{RulesGroupException.Gone}: rules group {groupId} is not in the store (deleted meanwhile?).") { GroupId = groupId };

    private static void RefuseBuiltIn(RulesGroup group, string variant)
    {
        if (group.BuiltIn)
        {
            throw new RulesGroupException(RulesGroupException.BuiltIn, $"{RulesGroupException.BuiltIn}: the built-in group cannot be {(variant == RulesGroupException.RenameVariant ? "renamed" : "deleted")}.")
            {
                Subject = group.Name,
                Variant = variant,
            };
        }
    }

    /// <summary>The name trimmed, refused when blank or when another group has it (case ignored: „Grupp 1“ and „grupp 1“
    /// would read as one in the list). The store's own UNIQUE on the column only catches the exact same text.</summary>
    private string FreeGroupName(string? name, Guid? except)
    {
        var clean = RulesGroup.CleanName(name)
            ?? throw new RulesGroupException(RulesGroupException.NameEmpty, $"{RulesGroupException.NameEmpty}: a group's name cannot be blank.");
        var taken = Query(GroupSelect, ReadGroup).FirstOrDefault(g => g.Id != except && RulesGroup.SameName(g.Name, clean));
        if (taken is not null)
        {
            throw new RulesGroupException(RulesGroupException.NameTaken, $"{RulesGroupException.NameTaken}: another group is already named \"{taken.Name}\".")
            {
                Subject = taken.Name,
            };
        }

        return clean;
    }

    private static RulesGroup ReadGroup(Microsoft.Data.Sqlite.SqliteDataReader r) =>
        new(Guid.Parse(r.GetString(0)), r.GetString(1), r.GetInt64(2) != 0, Core.Tax.CustomRules.FromJson(r.GetString(3)));

    private bool _hasRulesGroups;

    /// <summary>Whether the store has the v18 groups: a store opened at an older version (the upgrade tests) has none, and
    /// its companies read as having no custom rule. Asked again until it is there, so an upgrade of the open store is seen.</summary>
    private bool HasRulesGroups => _hasRulesGroups || (_hasRulesGroups = Scalar<long>("SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'rules_group'") > 0);

    /// <summary>The v18 upgrade's own step: the rules each company had saved (v17's custom_rules, one row per company) become
    /// groups — one group per distinct set, the companies with equal rules in it — so that nothing that applied before the
    /// upgrade changes. The sets are compared as read (<see cref="Core.Tax.CustomRules.Equals(Core.Tax.CustomRules?)"/>),
    /// not as text, so two texts of the same rules make one group; a row that reads as no rule (a text written by hand that
    /// is no rules') leaves its company in no group, as it computed before. The groups are named „Grupp 1“, „Grupp 2“ … in
    /// the order of their first company's name (then code), the order the company list shows. The old table is dropped: the
    /// upgrade's copy beside the file (before-v18) keeps it.</summary>
    private void GroupSavedRules()
    {
        var saved = Query(
            "SELECT c.id, c.name, c.registry_code, r.rules_json FROM custom_rules r JOIN company c ON c.id = r.company_id",
            r => (Company: r.GetString(0), Name: r.GetString(1), Code: r.GetString(2), Rules: Core.Tax.CustomRules.FromJson(r.GetString(3))));
        var sets = new List<(CustomRules Rules, List<(string Company, string Name, string Code)> Companies)>();
        foreach (var row in saved.Where(r => !r.Rules.IsEmpty))
        {
            var set = sets.FirstOrDefault(s => s.Rules == row.Rules);
            if (set.Rules is null)
            {
                set = (row.Rules, []);
                sets.Add(set);
            }

            set.Companies.Add((row.Company, row.Name, row.Code));
        }

        var ordered = sets
            .Select(s => (s.Rules, Companies: s.Companies.OrderBy(c => c.Name, StringComparer.Ordinal).ThenBy(c => c.Code, StringComparer.Ordinal).ToList()))
            .OrderBy(s => s.Companies[0].Name, StringComparer.Ordinal).ThenBy(s => s.Companies[0].Code, StringComparer.Ordinal)
            .ToList();
        var at = T(Now());
        for (var n = 0; n < ordered.Count; n++)
        {
            var id = G(Guid.NewGuid());
            Exec(
                "INSERT INTO rules_group (id, name, built_in, rules_json, changed_at) VALUES ($id, $name, 0, $json, $at)",
                ("$id", id), ("$name", $"Grupp {n + 1}"), ("$json", ordered[n].Rules.ToJson()), ("$at", at));
            foreach (var company in ordered[n].Companies)
            {
                Exec("UPDATE company SET rules_group_id = $group WHERE id = $id", ("$id", company.Company), ("$group", id));
            }
        }

        Exec("DROP TABLE custom_rules");
    }
}
