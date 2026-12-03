using SatellesTSD.Core.Declare;
using SatellesTSD.Core.Matching;
using SatellesTSD.Core.Model;
using SatellesTSD.Core.Review;
using SatellesTSD.Core.Store;
using SatellesTSD.Core.Tax;
using SatellesTSD.Infrastructure;

namespace SatellesTSD.Tests;

/// <summary>The custom rules kept per group, not per company (the owner's words of 2026-12-03: "introduce custom settings
/// groups, one is built-in default, additional created/deleted by user; custom settings are kept per group; a company can be
/// added to group; a company can belong to one group at a time or no group at all"): the store's groups and their refusals,
/// a company's rules read through its group, the v17 store's rules turned into groups, and the group named with the rules
/// wherever they are named.</summary>
public class RulesGroupTests
{
    private static readonly TaxRates Rates = TaxRates.Year2026;

    private static CustomRules Rules(params (string Code, ExemptionRule Rule)[] settings) =>
        new(settings.ToDictionary(s => s.Code, s => s.Rule));

    private static RulesGroupException Refused(Action act) => Assert.Throws<RulesGroupException>(act);

    // ---------------------------------------------------------------- the store

    [Fact]
    public void A_new_store_has_the_built_in_group_alone_with_no_rules_and_no_company_and_a_new_company_is_in_no_group()
    {
        using var store = SqliteStore.InMemory();
        var builtIn = Assert.Single(store.RulesGroups());
        Assert.Equal(new RulesGroup(RulesGroup.BuiltInId, RulesGroup.BuiltInName, true, CustomRules.None), builtIn);

        var company = store.AddCompany("10235688", "Näidis OÜ");
        Assert.Null(store.CompanyRulesGroup(company.Id));
        Assert.Empty(store.CompanyRulesGroups());
        Assert.Equal(CustomRules.None, store.CustomRules(company.Id));
    }

    [Fact]
    public void A_companys_rules_are_its_groups_and_a_company_in_no_group_has_none_even_when_the_built_in_group_has_some()
    {
        using var store = SqliteStore.InMemory();
        var company = store.AddCompany("10235688", "Näidis OÜ");
        var other = store.AddCompany("12345678", "Muu OÜ");
        var salaryOff = Rules(("10", ExemptionRule.Off));
        store.SaveRulesGroupRules(RulesGroup.BuiltInId, salaryOff);
        Assert.Equal(CustomRules.None, store.CustomRules(company.Id)); // the built-in group does not reach a company outside it

        store.SetCompanyRulesGroup(company.Id, RulesGroup.BuiltInId);
        Assert.Equal(salaryOff, store.CustomRules(company.Id));
        Assert.Equal(CustomRules.None, store.CustomRules(other.Id));

        // the group's rules changed: every company in it reads the new ones
        var group = store.AddRulesGroup("Grupp A");
        store.SetCompanyRulesGroup(other.Id, group.Id);
        var both = Rules(("10", ExemptionRule.On), ("50", ExemptionRule.Off));
        store.SaveRulesGroupRules(group.Id, both);
        Assert.Equal(both, store.CustomRules(other.Id));
        Assert.Equal(new RulesGroup(group.Id, "Grupp A", false, both), store.CompanyRulesGroup(other.Id));
        store.SaveRulesGroupRules(group.Id, CustomRules.None);
        Assert.Equal(CustomRules.None, store.CustomRules(other.Id));
        Assert.Equal(group.Id, store.CompanyRulesGroup(other.Id)!.Id); // still in it: a group with no rules is a group

        store.SetCompanyRulesGroup(company.Id, null);
        Assert.Equal(CustomRules.None, store.CustomRules(company.Id));
        Assert.Equal(salaryOff, store.RulesGroups()[0].Rules); // the group keeps its rules when its last company leaves
    }

    [Fact]
    public void A_company_is_in_one_group_at_a_time_putting_it_in_another_takes_it_out_of_the_first()
    {
        using var store = SqliteStore.InMemory();
        var company = store.AddCompany("10235688", "Näidis OÜ");
        var first = store.AddRulesGroup("Esimene");
        var second = store.AddRulesGroup("Teine");
        store.SaveRulesGroupRules(first.Id, Rules(("10", ExemptionRule.Off)));
        store.SaveRulesGroupRules(second.Id, Rules(("10", ExemptionRule.On)));

        store.SetCompanyRulesGroup(company.Id, first.Id);
        store.SetCompanyRulesGroup(company.Id, second.Id);
        Assert.Equal(new Dictionary<Guid, Guid> { [company.Id] = second.Id }, store.CompanyRulesGroups());
        Assert.Equal(Rules(("10", ExemptionRule.On)), store.CustomRules(company.Id));

        Assert.Throws<KeyNotFoundException>(() => store.SetCompanyRulesGroup(Guid.NewGuid(), first.Id));
        Assert.Equal(RulesGroupException.Gone, Refused(() => store.SetCompanyRulesGroup(company.Id, Guid.NewGuid())).Code);
        Assert.Equal(second.Id, store.CompanyRulesGroup(company.Id)!.Id); // a refused move leaves it where it was
        Assert.Equal(RulesGroupException.Gone, Refused(() => store.SaveRulesGroupRules(Guid.NewGuid(), CustomRules.None)).Code);
    }

    [Fact]
    public void A_groups_name_is_trimmed_never_blank_and_never_another_groups_whatever_the_case()
    {
        using var store = SqliteStore.InMemory();
        var group = store.AddRulesGroup("  Ehitus  ");
        Assert.Equal("Ehitus", group.Name);
        Assert.Contains(store.RulesGroups(), g => g.Id == group.Id && g.Name == "Ehitus" && !g.BuiltIn && g.Rules.IsEmpty);

        Assert.Equal(RulesGroupException.NameEmpty, Refused(() => store.AddRulesGroup("   ")).Code);
        var taken = Refused(() => store.AddRulesGroup("EHITUS "));
        Assert.Equal((RulesGroupException.NameTaken, "Ehitus"), (taken.Code, taken.Subject));
        Assert.Equal(RulesGroupException.NameTaken, Refused(() => store.AddRulesGroup("vaikimisi GRUPP")).Code); // the built-in's too
        store.AddRulesGroup("õppegrupp");
        Assert.Equal(RulesGroupException.NameTaken, Refused(() => store.AddRulesGroup("ÕPPEGRUPP")).Code); // the Estonian letters' case too
        // look-alikes are the same name: an Õ pasted as O and a combining tilde, a doubled space inside
        Assert.Equal(RulesGroupException.NameTaken, Refused(() => store.AddRulesGroup("Õppegrupp")).Code);
        Assert.Equal(RulesGroupException.NameTaken, Refused(() => store.AddRulesGroup("Vaikimisi  grupp")).Code);
        var pasted = store.AddRulesGroup("Ehitus  Š̃ Õ ");
        Assert.Equal("Ehitus Š̃ Õ", pasted.Name); // kept in the one form it is compared in
        store.DeleteRulesGroup(pasted.Id);

        var other = store.AddRulesGroup("Kaubandus");
        Assert.Equal(RulesGroupException.NameTaken, Refused(() => store.RenameRulesGroup(other.Id, "ehitus")).Code);
        Assert.Equal(RulesGroupException.NameEmpty, Refused(() => store.RenameRulesGroup(other.Id, "")).Code);
        store.RenameRulesGroup(group.Id, " EHITUS "); // its own name in another case is no other group's
        Assert.Contains(store.RulesGroups(), g => g.Id == group.Id && g.Name == "EHITUS");
        store.RenameRulesGroup(other.Id, "Kaubandus ja teenused");
        Assert.Contains(store.RulesGroups(), g => g.Id == other.Id && g.Name == "Kaubandus ja teenused");
        Assert.Equal(RulesGroupException.Gone, Refused(() => store.RenameRulesGroup(Guid.NewGuid(), "Uus")).Code);

        // the built-in first, then the others by name, case ignored
        Assert.Equal([RulesGroup.BuiltInName, "EHITUS", "Kaubandus ja teenused", "õppegrupp"], store.RulesGroups().Select(g => g.Name));
    }

    [Fact]
    public void The_built_in_group_is_never_renamed_or_deleted_but_its_rules_are_edited()
    {
        using var store = SqliteStore.InMemory();
        var rename = Refused(() => store.RenameRulesGroup(RulesGroup.BuiltInId, "Minu grupp"));
        Assert.Equal((RulesGroupException.BuiltIn, RulesGroupException.RenameVariant), (rename.Code, rename.Variant));
        var delete = Refused(() => store.DeleteRulesGroup(RulesGroup.BuiltInId));
        Assert.Equal((RulesGroupException.BuiltIn, RulesGroupException.DeleteVariant), (delete.Code, delete.Variant));
        Assert.StartsWith(RulesGroupException.BuiltIn + ":", delete.Message, StringComparison.Ordinal);

        store.SaveRulesGroupRules(RulesGroup.BuiltInId, Rules(("57", ExemptionRule.Off)));
        Assert.Equal(new RulesGroup(RulesGroup.BuiltInId, RulesGroup.BuiltInName, true, Rules(("57", ExemptionRule.Off))), Assert.Single(store.RulesGroups()));
    }

    [Fact]
    public void Deleting_a_group_puts_its_companies_in_no_group_and_leaves_the_others_alone()
    {
        using var store = SqliteStore.InMemory();
        var a = store.AddCompany("10235688", "Näidis OÜ");
        var b = store.AddCompany("12345678", "Muu OÜ");
        var c = store.AddCompany("11111111", "Kolmas OÜ");
        var doomed = store.AddRulesGroup("Kustutatav");
        var kept = store.AddRulesGroup("Jääb");
        store.SaveRulesGroupRules(doomed.Id, Rules(("10", ExemptionRule.Off)));
        store.SaveRulesGroupRules(kept.Id, Rules(("50", ExemptionRule.Off)));
        store.SetCompanyRulesGroup(a.Id, doomed.Id);
        store.SetCompanyRulesGroup(b.Id, doomed.Id);
        store.SetCompanyRulesGroup(c.Id, kept.Id);

        store.DeleteRulesGroup(doomed.Id);
        Assert.DoesNotContain(store.RulesGroups(), g => g.Id == doomed.Id);
        Assert.Equal(new Dictionary<Guid, Guid> { [c.Id] = kept.Id }, store.CompanyRulesGroups());
        Assert.Equal(CustomRules.None, store.CustomRules(a.Id)); // the law's rule
        Assert.Equal(CustomRules.None, store.CustomRules(b.Id));
        Assert.Equal(Rules(("50", ExemptionRule.Off)), store.CustomRules(c.Id));
        Assert.Equal(RulesGroupException.Gone, Refused(() => store.DeleteRulesGroup(doomed.Id)).Code); // deleted meanwhile: coded, so the window words it

        store.DeleteRulesGroup(store.AddRulesGroup("Tühi").Id); // an empty group goes as well
        Assert.Equal([RulesGroup.BuiltInName, "Jääb"], store.RulesGroups().Select(g => g.Name));
    }

    [Fact]
    public void The_dialogs_changes_in_one_transaction_are_all_kept_or_none_when_one_is_refused()
    {
        using var store = SqliteStore.InMemory();
        var company = store.AddCompany("10235688", "Näidis OÜ");
        store.AddRulesGroup("Olemas");
        Assert.Throws<RulesGroupException>(() => store.InTransaction(() =>
        {
            var made = store.AddRulesGroup("Uus");
            store.SaveRulesGroupRules(made.Id, Rules(("10", ExemptionRule.Off)));
            store.SetCompanyRulesGroup(company.Id, made.Id);
            store.AddRulesGroup("olemas"); // refused: the whole save goes
        }));

        Assert.Equal([RulesGroup.BuiltInName, "Olemas"], store.RulesGroups().Select(g => g.Name));
        Assert.Null(store.CompanyRulesGroup(company.Id));
    }

    // ---------------------------------------------------------------- the upgrade from v17

    [Fact]
    public void A_v17_stores_rules_become_one_group_per_distinct_set_and_nothing_that_applied_changes()
    {
        var path = Path.Combine(Path.GetTempPath(), $"satellestsd-{Guid.NewGuid():N}.db");
        try
        {
            var salaryOff = Rules(("10", ExemptionRule.Off));
            var rentOff = Rules(("50", ExemptionRule.Off), ("57", ExemptionRule.Off));
            var salaryOn = Rules(("10", ExemptionRule.On));
            Guid none, alone, sameA, sameB, diffA, diffB, handWritten;
            Dictionary<Guid, CustomRules> before;
            using (var v17 = SqliteStore.OpenAtVersion(path, 17))
            {
                none = v17.AddCompany("10000001", "Ilma OÜ").Id; // no rules: no group
                alone = v17.AddCompany("10000002", "Üksi OÜ").Id; // one company with rules: a group of its own
                // two with the same rules: one group, numbered by the first name of the two („Alfa“), though „Täht“ is added
                // and saved first and its name sorts after the „Erinev“ sets'
                sameB = v17.AddCompany("10000003", "Täht OÜ").Id;
                sameA = v17.AddCompany("10000004", "Alfa OÜ").Id;
                diffA = v17.AddCompany("10000005", "Erinev A OÜ").Id; // two with different rules: two groups
                diffB = v17.AddCompany("10000006", "Erinev B OÜ").Id;
                handWritten = v17.AddCompany("10000007", "Käsitsi OÜ").Id; // a text that is no rules': no group

                void Save(Guid company, string json) =>
                    v17.ExecuteRaw("INSERT INTO custom_rules (company_id, rules_json, changed_at) VALUES ($c, $j, '2026-12-03T00:00:00.000Z')", ("$c", company.ToString("N")), ("$j", json));
                Save(sameB, "{ \"exemption\": { \" 57\": \"Off\", \"50\": \"Off\", \"16\": \"Default\" }, \"version\": 1 }"); // the same rules, written otherwise
                Save(alone, salaryOff.ToJson());
                Save(sameA, rentOff.ToJson());
                Save(diffA, salaryOn.ToJson());
                Save(diffB, salaryOff.WithExemption("50", ExemptionRule.Off).ToJson());
                Save(handWritten, "not json");

                before = new[] { none, alone, sameA, sameB, diffA, diffB, handWritten }.ToDictionary(id => id, id => CustomRules.FromJson(
                    v17.ScalarRaw<string?>("SELECT rules_json FROM custom_rules WHERE company_id = $c", ("$c", id.ToString("N")))));
                Assert.Empty(v17.RulesGroups()); // read as none where the groups are not there yet
                Assert.Equal(CustomRules.None, v17.CustomRules(alone));
            }

            using var v18 = SqliteStore.Open(path);
            Assert.Equal(0L, v18.ScalarRaw<long>("SELECT COUNT(*) FROM sqlite_master WHERE name = 'custom_rules'")); // the copy beside the file keeps it
            Assert.True(File.Exists(SqliteStore.BackupPathFor(path)));

            // nothing that applied before the upgrade changes
            Assert.All(before, b => Assert.Equal(b.Value, v18.CustomRules(b.Key)));

            var groups = v18.RulesGroups();
            Assert.Equal(new RulesGroup(RulesGroup.BuiltInId, RulesGroup.BuiltInName, true, CustomRules.None), groups[0]);
            Assert.DoesNotContain(v18.CompanyRulesGroups(), m => m.Value == RulesGroup.BuiltInId); // the built-in group starts with no company
            Assert.Equal(5, groups.Count); // the built-in one and four sets

            var member = v18.CompanyRulesGroups();
            Assert.False(member.ContainsKey(none));
            Assert.False(member.ContainsKey(handWritten));
            Assert.Equal(member[sameA], member[sameB]);
            Assert.NotEqual(member[diffA], member[diffB]);
            Assert.Equal(4, new[] { alone, sameA, diffA, diffB }.Select(c => member[c]).Distinct().Count());

            // named in the order of their first company's name, each set's companies sorted by name first: „Alfa“ (with „Täht“),
            // „Erinev A“, „Erinev B“, „Üksi“ — by the order read, „Täht“ would put its set after „Erinev B“
            string NameOf(Guid company) => groups.Single(g => g.Id == member[company]).Name;
            Assert.Equal(["Grupp 1", "Grupp 1", "Grupp 2", "Grupp 3", "Grupp 4"], new[] { sameA, sameB, diffA, diffB, alone }.Select(NameOf));
            Assert.Equal(rentOff, groups.Single(g => g.Name == "Grupp 1").Rules);
        }
        finally
        {
            File.Delete(path);
            File.Delete(SqliteStore.BackupPathFor(path));
        }
    }

    [Fact]
    public void A_v17_store_with_no_rules_upgrades_to_the_built_in_group_alone()
    {
        var path = Path.Combine(Path.GetTempPath(), $"satellestsd-{Guid.NewGuid():N}.db");
        try
        {
            Guid company;
            using (var v17 = SqliteStore.OpenAtVersion(path, 17))
            {
                company = v17.AddCompany("10235688", "Näidis OÜ").Id;
            }

            using var v18 = SqliteStore.Open(path);
            Assert.Equal(RulesGroup.BuiltInId, Assert.Single(v18.RulesGroups()).Id);
            Assert.Null(v18.CompanyRulesGroup(company));
        }
        finally
        {
            File.Delete(path);
            File.Delete(SqliteStore.BackupPathFor(path));
        }
    }

    // ---------------------------------------------------------------- the group named with the rules

    [Fact]
    public void The_review_and_the_build_carry_the_companys_group_with_its_rules()
    {
        var (store, company, period, _) = ReviewFixtures.Setup();
        using (store)
        {
            new MatchRunner(store).Run(period.Id);
            var workspace = new ReviewWorkspace(store, Rates);
            var declarer = new PeriodDeclarer(store, Rates);
            Assert.Null(workspace.Load(period.Id).CustomRulesGroup);
            Assert.Null(declarer.Build(period.Id).CustomRulesGroup);

            var group = store.AddRulesGroup("Ehitus");
            store.SaveRulesGroupRules(group.Id, Rules(("10", ExemptionRule.Off)));
            store.SetCompanyRulesGroup(company.Id, group.Id);
            var view = workspace.Load(period.Id);
            Assert.Equal(("Ehitus", Rules(("10", ExemptionRule.Off))), (view.CustomRulesGroup, view.CustomRules));
            var report = declarer.Build(period.Id);
            Assert.Equal(("Ehitus", Rules(("10", ExemptionRule.Off))), (report.CustomRulesGroup, report.CustomRules));

            store.RenameRulesGroup(group.Id, "Ehitus ja remont");
            Assert.Equal("Ehitus ja remont", workspace.Load(period.Id).CustomRulesGroup); // read as it stands at the load
        }
    }

    [Fact]
    public void The_simulation_computes_with_the_rules_through_a_group_and_names_the_group_given()
    {
        var scenario = new SimScenario(2026, 10,
            new SimPerson("Mari", "Maasikas", ReviewFixtures.MariCode, Residency.Resident, FundedPensionMember: false, PensionRate: null, BasicExemptionApplied: false, SocialTaxMinimumApplies: false),
            SimRegister.Listed, [new SimEmployment("1", new DateOnly(2024, 2, 15))], [new SimRow(new DateOnly(2026, 10, 5), "Mari Maasikas", 905.92m, "palk")]);
        var salaryOn = Rules(("10", ExemptionRule.On));

        var named = Simulator.Run(scenario, customRules: salaryOn, customRulesGroup: " Ehitus ");
        Assert.Equal(("Ehitus", salaryOn), (named.CustomRulesGroup, named.CustomRules)); // read back from the example's own store: its company is in „Ehitus“
        Assert.Equal(ExemptionKind.Mvt610, Assert.Single(named.Lines).Result!.ExemptionKind); // the rules reached the example through the group

        var builtIn = Simulator.Run(scenario, customRules: salaryOn, customRulesGroup: RulesGroup.BuiltInName); // the built-in's name is the built-in group there too
        Assert.Equal(RulesGroup.BuiltInName, builtIn.CustomRulesGroup);
        Assert.Equal(ExemptionKind.Mvt610, Assert.Single(builtIn.Lines).Result!.ExemptionKind);

        var unnamed = Simulator.Run(scenario, customRules: salaryOn);
        Assert.Null(unnamed.CustomRulesGroup);
        Assert.Equal(ExemptionKind.Mvt610, Assert.Single(unnamed.Lines).Result!.ExemptionKind);

        var plain = Simulator.Run(scenario);
        Assert.Equal((null, CustomRules.None), (plain.CustomRulesGroup, plain.CustomRules));
        Assert.Equal(ExemptionKind.None, Assert.Single(plain.Lines).Result!.ExemptionKind);
    }

    [Fact]
    public void A_summary_keeps_the_group_with_the_rules_and_one_kept_before_the_groups_reads_with_none()
    {
        var inForce = Rules(("10", ExemptionRule.Off)).InForce;
        var summary = new RunSummary(Guid.NewGuid(), "Näidis OÜ", "10235688", Guid.NewGuid(), 2026, 10, new DateTime(2026, 12, 3, 9, 0, 0, DateTimeKind.Utc), true, false, true, [], inForce, "Ehitus");

        var back = RunSummary.FromJson(summary.ToJson());
        Assert.Equal(summary, back);
        Assert.Equal("Ehitus", back!.CustomRulesGroup);
        Assert.NotEqual(summary, summary with { CustomRulesGroup = null });

        // a summary kept before the groups (rules, no group): the rules read, no group named
        var oldJson = summary.ToJson().Replace(",\"CustomRulesGroup\":\"Ehitus\"", "", StringComparison.Ordinal);
        Assert.DoesNotContain("CustomRulesGroup", oldJson, StringComparison.Ordinal);
        var read = RunSummary.FromJson(oldJson);
        Assert.Equal(inForce, read!.RulesInForce);
        Assert.Null(read.CustomRulesGroup);
    }
}
