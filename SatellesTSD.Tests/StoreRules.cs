using SatellesTSD.Core.Store;
using SatellesTSD.Core.Tax;

namespace SatellesTSD.Tests;

/// <summary>A company given custom rules the way the tests before the groups gave them (one company, its own rules): the
/// rules kept in a group of that company alone, made the first time; an empty set takes the company out of any group (the
/// law's rule). Shared with the window tests.</summary>
internal static class StoreRules
{
    /// <summary>The name of the company's own group: from its id, so no two companies' ever meet.</summary>
    public static string OwnGroupName(Guid companyId) => $"Ettevõte {companyId:N}";

    public static void GiveRules(this IStore store, Guid companyId, CustomRules rules)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(rules);
        if (rules.IsEmpty)
        {
            store.SetCompanyRulesGroup(companyId, null);
            return;
        }

        var name = OwnGroupName(companyId);
        var group = store.RulesGroups().FirstOrDefault(g => g.Name == name) ?? store.AddRulesGroup(name);
        store.SaveRulesGroupRules(group.Id, rules);
        store.SetCompanyRulesGroup(companyId, group.Id);
    }
}
