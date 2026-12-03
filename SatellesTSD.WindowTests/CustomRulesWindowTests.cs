using SatellesTSD.Core.Declare;
using SatellesTSD.Core.Model;
using SatellesTSD.Core.Review;
using SatellesTSD.Core.Store;
using SatellesTSD.Core.Tax;
using SatellesTSD.Tests;

namespace SatellesTSD.WindowTests;

/// <summary>The custom rules as the window runs them (the owner's words of 2026-12-03: "custom configurable matrix in
/// Settings -> for now, option to set tax exemption default/on/off for certain income codes; summary window also displays
/// when custom rules are enabled", and later the same day: "custom settings are kept per group; a company can be added to
/// group; a company can belong to one group at a time or no group at all"): the Seaded groups dialog, the review and the
/// build following the company's group's rules, the rules table marking the company's own cells, the Calculator and the
/// simulation computing with them, and the summary keeping the rules and their group in force at its run.</summary>
public sealed class CustomRulesWindowTests
{
    /// <summary>A resident's type other than the salary that allows the basic exemption (column V), for an „on“ beside the salary's „off“.</summary>
    private static PaymentType OtherAllowed() => PaymentTypes.All.First(t => t.BasicExemptionAllowed && t.Code != "10" && t.Payee == Residency.Resident);

    private static PaymentType NotAllowed() => PaymentTypes.All.First(t => !t.BasicExemptionAllowed);

    private static CustomRules SalaryOff() => CustomRules.None.WithExemption("10", ExemptionRule.Off);

    private static void Offscreen(Form dialog)
    {
        dialog.StartPosition = FormStartPosition.Manual;
        dialog.Location = new Point(-4000, -4000); // no screen shows it
        dialog.Show();
        Ui.Pump();
    }

    private static bool Logged(MainForm form, string text) => form.LogList.Items.Cast<object>().Any(i => i.ToString()!.Contains(text, StringComparison.Ordinal));

    private const string OtherCode = "87654321";

    [Fact]
    public void The_dialog_lists_the_groups_built_in_first_keeps_rules_per_group_and_puts_companies_in_one_group_at_a_time()
    {
        using var fixture = new WindowFixture();
        Ui.Run(() => fixture.Drive(form =>
        {
            var store = form.Services!.Store;
            var other = store.AddCompany(OtherCode, "Teine OÜ");
            var shown = form.View!.Company;
            var opened = 0;
            Assert.True(form.CustomRulesItem.Enabled);
            form.CustomRulesOpening = dialog =>
            {
                opened++;
                Offscreen(dialog);
                // a company in no group: the built-in group picked, nothing ticked, every company in no group
                Assert.Equal([RulesGroup.BuiltInName], dialog.GroupNames);
                Assert.Equal(UiText.RulesGroupListText(RulesGroup.BuiltInName, builtIn: true, 0), dialog.GroupListText(RulesGroup.BuiltInName));
                Assert.Equal("Vaikimisi grupp (sisseehitatud, ettevõtteid pole)", dialog.GroupListText(RulesGroup.BuiltInName));
                Assert.Equal(RulesGroup.BuiltInName, dialog.ShownGroup);
                Assert.Equal(UiText.RulesGroupRulesOf(RulesGroup.BuiltInName), dialog.RulesOfText);
                Assert.False(dialog.RenameButton.Enabled); // the built-in group stays
                Assert.False(dialog.DeleteButton.Enabled);
                Assert.Equal(2, dialog.MembersGrid.Rows.Count);
                Assert.False(dialog.Ticked(WindowFixture.RegistryCode));
                Assert.Equal(UiText.RulesGroupNoGroup, dialog.GroupCellText(OtherCode));
                Assert.Equal(PaymentTypes.All.Count, dialog.Grid.Rows.Count);
                Assert.Equal(UiText.CustomRulesNextBuild, dialog.NextBuildText);
                Assert.Contains("„Koosta read“", dialog.NextBuildText, StringComparison.Ordinal);
                Assert.True(dialog.Choosable("10"));
                Assert.False(dialog.Choosable(NotAllowed().Code)); // MTA refuses MVT there: nothing a rule could change
                Assert.Throws<InvalidOperationException>(() => dialog.Pick(NotAllowed().Code, ExemptionRule.On));
                Assert.All(PaymentTypes.All, t => Assert.Equal(ExemptionRule.Default, dialog.ShownRule(t.Code)));

                // the built-in group's rules for the company shown; a new group's rules for the other
                dialog.Pick("10", ExemptionRule.Off);
                dialog.Tick(WindowFixture.RegistryCode, true);
                Assert.Equal(RulesGroup.BuiltInName, dialog.GroupCellText(WindowFixture.RegistryCode));
                Assert.Equal("Vaikimisi grupp (sisseehitatud, 1 ettevõte)", dialog.GroupListText(RulesGroup.BuiltInName));
                dialog.AskingName = (title, now) => { Assert.Equal((UiText.RulesGroupNewTitle, ""), (title, now)); return "  Rendileping  "; };
                dialog.AddButton.PerformClick();
                Assert.Equal([RulesGroup.BuiltInName, "Rendileping"], dialog.GroupNames); // trimmed
                Assert.Equal("Rendileping", dialog.ShownGroup);
                Assert.True(dialog.RenameButton.Enabled);
                Assert.All(PaymentTypes.All, t => Assert.Equal(ExemptionRule.Default, dialog.ShownRule(t.Code))); // a new group starts with none
                Assert.False(dialog.Ticked(WindowFixture.RegistryCode));
                Assert.Equal(RulesGroup.BuiltInName, dialog.GroupCellText(WindowFixture.RegistryCode)); // in another group: named beside it
                dialog.Pick(OtherAllowed().Code, ExemptionRule.On);
                dialog.Tick(OtherCode, true);

                // back to the built-in group: its picks kept while the other was shown
                dialog.PickGroup(RulesGroup.BuiltInName);
                Assert.Equal(ExemptionRule.Off, dialog.ShownRule("10"));
                Assert.Equal(ExemptionRule.Default, dialog.ShownRule(OtherAllowed().Code));
                Assert.Equal("Rendileping", dialog.GroupCellText(OtherCode));
                Assert.Null(store.CompanyRulesGroup(shown.Id)); // nothing saved before „Salvesta“
                dialog.SaveButton.PerformClick();
                Assert.Equal(DialogResult.OK, dialog.DialogResult);
                dialog.Close();
            };
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            Assert.Equal(1, opened);
            Assert.Equal(SalaryOff(), store.CustomRules(shown.Id));
            Assert.Equal(RulesGroup.BuiltInId, store.CompanyRulesGroup(shown.Id)!.Id);
            var rent = CustomRules.None.WithExemption(OtherAllowed().Code, ExemptionRule.On);
            Assert.Equal(rent, store.CustomRules(other.Id));
            Assert.Equal("Rendileping", store.CompanyRulesGroup(other.Id)!.Name);
            Assert.True(Logged(form, UiText.CustomRulesSaved(RulesGroup.BuiltInName, 1, SalaryOff().InForce)));
            Assert.True(Logged(form, "Kohandatud reeglid salvestatud grupile „Rendileping“ (1 ettevõte): maksuvaba tulu sees liigil " + OtherAllowed().Code + "."));
            Assert.Equal(SalaryOff(), form.View!.CustomRules); // the review follows at once
            Assert.Equal(RulesGroup.BuiltInName, form.View!.CustomRulesGroup);

            // opened again on the company's group; ticked in the other group it moves there, one group at a time
            form.CustomRulesOpening = dialog =>
            {
                opened++;
                Offscreen(dialog);
                Assert.Equal(RulesGroup.BuiltInName, dialog.ShownGroup);
                Assert.Equal(ExemptionRule.Off, dialog.ShownRule("10"));
                Assert.True(dialog.Ticked(WindowFixture.RegistryCode));
                dialog.PickGroup("Rendileping");
                Assert.Equal(ExemptionRule.On, dialog.ShownRule(OtherAllowed().Code));
                dialog.Tick(WindowFixture.RegistryCode, true);
                Assert.Equal("Rendileping", dialog.GroupCellText(WindowFixture.RegistryCode));
                Assert.Equal("Vaikimisi grupp (sisseehitatud, ettevõtteid pole)", dialog.GroupListText(RulesGroup.BuiltInName));
                Assert.Equal("Rendileping (2 ettevõtet)", dialog.GroupListText("Rendileping"));
                dialog.SaveButton.PerformClick();
                dialog.Close();
            };
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            Assert.Equal(rent, store.CustomRules(shown.Id));
            Assert.Equal(SalaryOff(), store.RulesGroups().Single(g => g.BuiltIn).Rules); // the built-in group keeps its rules, empty
            Assert.True(Logged(form, UiText.CustomRulesSaved("Rendileping", 2, rent.InForce)));
            Assert.True(Logged(form, UiText.CustomRulesSaved(RulesGroup.BuiltInName, 0, SalaryOff().InForce)));
            Assert.Equal("Rendileping", form.View!.CustomRulesGroup);

            // unticked: the company in no group, the law's rule; „Taasta vaikimisi“ on the group's rules
            form.CustomRulesOpening = dialog =>
            {
                Offscreen(dialog);
                Assert.Equal("Rendileping", dialog.ShownGroup);
                dialog.Tick(WindowFixture.RegistryCode, false);
                Assert.Equal(UiText.RulesGroupNoGroup, dialog.GroupCellText(WindowFixture.RegistryCode));
                dialog.ResetButton.PerformClick();
                Assert.All(PaymentTypes.All, t => Assert.Equal(ExemptionRule.Default, dialog.ShownRule(t.Code)));
                dialog.SaveButton.PerformClick();
                dialog.Close();
            };
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            Assert.Null(store.CompanyRulesGroup(shown.Id));
            Assert.True(store.CustomRules(shown.Id).IsEmpty);
            Assert.True(store.CustomRules(other.Id).IsEmpty); // the group's rules back to the default
            Assert.True(Logged(form, UiText.RulesGroupLeft(shown.Name)));
            Assert.True(form.View!.CustomRules.IsEmpty);
            Assert.Null(form.View!.CustomRulesGroup);

            // Loobu: nothing saved — a group added, a company ticked, a rule picked
            form.CustomRulesOpening = dialog =>
            {
                Offscreen(dialog);
                dialog.AskingName = (_, _) => "Loobutud";
                dialog.AddButton.PerformClick();
                dialog.Pick("10", ExemptionRule.Off);
                dialog.Tick(WindowFixture.RegistryCode, true);
                dialog.CancelButtonControl.PerformClick();
                dialog.Close();
            };
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            Assert.Null(store.CompanyRulesGroup(shown.Id));
            Assert.DoesNotContain(store.RulesGroups(), g => g.Name == "Loobutud");
            Assert.Empty(fixture.Failures);
        }));
        Assert.True(AppSettings.Load(fixture.SettingsPath).Dialogs!.ContainsKey("rulesGroups"));

        // no company shown: the item is off
        using var empty = new WindowFixture(empty: true);
        Ui.Run(() => empty.Drive(form => Assert.False(form.CustomRulesItem.Enabled)));
    }

    [Fact]
    public void A_groups_name_is_asked_trimmed_and_refused_blank_or_taken_and_the_built_in_group_is_never_renamed_or_deleted()
    {
        using var fixture = new WindowFixture();
        Ui.Run(() => fixture.Drive(form =>
        {
            var store = form.Services!.Store;
            store.AddRulesGroup("Õppelaen");
            var warned = new List<string>();
            form.CustomRulesOpening = dialog =>
            {
                Offscreen(dialog);
                dialog.Warning = warned.Add;
                string? answer = null;
                dialog.AskingName = (_, _) => answer;

                answer = null; // cancelled: nothing
                dialog.AddButton.PerformClick();
                answer = "   ";
                dialog.AddButton.PerformClick();
                answer = "õPPELAEN"; // the same name, case ignored, Estonian letters too
                dialog.AddButton.PerformClick();
                answer = RulesGroup.BuiltInName.ToUpperInvariant();
                dialog.AddButton.PerformClick();
                Assert.Equal([RulesGroup.BuiltInName, "Õppelaen"], dialog.GroupNames);
                Assert.Equal(
                    [UiText.Worded(new RulesGroupException(RulesGroupException.NameEmpty, "x"))!, "Grupp nimega „Õppelaen“ on juba olemas: vali teine nimi.", $"Grupp nimega „{RulesGroup.BuiltInName}“ on juba olemas: vali teine nimi."],
                    warned);
                Assert.Equal("Grupi nimi ei saa olla tühi.", warned[0]);

                // renamed: to its own name in another case, then to another name; the list and the rules' title follow
                dialog.PickGroup("Õppelaen");
                answer = "ÕPPELAEN";
                dialog.RenameButton.PerformClick();
                Assert.Equal("ÕPPELAEN", dialog.ShownGroup);
                answer = "Laen";
                dialog.RenameButton.PerformClick();
                Assert.Equal([RulesGroup.BuiltInName, "Laen"], dialog.GroupNames);
                Assert.Equal(UiText.RulesGroupRulesOf("Laen"), dialog.RulesOfText);
                Assert.Equal(3, warned.Count);

                // the built-in group: the buttons shut, and a click that got through refused in words
                dialog.PickGroup(RulesGroup.BuiltInName);
                Assert.False(dialog.RenameButton.Enabled);
                Assert.False(dialog.DeleteButton.Enabled);
                dialog.SaveButton.PerformClick();
                dialog.Close();
            };
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            Assert.Equal(["Laen"], store.RulesGroups().Where(g => !g.BuiltIn).Select(g => g.Name));
            Assert.True(Logged(form, UiText.CustomRulesSaved("Laen", 0, [])));

            // the store's own refusals worded by their codes
            var builtIn = RulesGroup.BuiltInId;
            Assert.Equal($"Grupi „{RulesGroup.BuiltInName}“ nime ei saa muuta: see on sisseehitatud grupp.",
                UiText.Worded(Assert.Throws<RulesGroupException>(() => store.RenameRulesGroup(builtIn, "Muu"))));
            Assert.Equal($"Gruppi „{RulesGroup.BuiltInName}“ ei saa kustutada: see on sisseehitatud grupp.",
                UiText.Worded(Assert.Throws<RulesGroupException>(() => store.DeleteRulesGroup(builtIn))));
            Assert.Equal("Grupi nimi ei saa olla tühi.", UiText.Worded(Assert.Throws<RulesGroupException>(() => store.AddRulesGroup(" "))));
            Assert.Equal("Grupp nimega „Laen“ on juba olemas: vali teine nimi.", UiText.Worded(Assert.Throws<RulesGroupException>(() => store.AddRulesGroup("LAEN"))));
            Assert.Empty(fixture.Failures);
        }));
    }

    [Fact]
    public void Deleting_a_group_with_companies_asks_naming_how_many_and_they_go_to_no_group_an_empty_one_goes_at_once()
    {
        using var fixture = new WindowFixture();
        Ui.Run(() => fixture.Drive(form =>
        {
            var store = form.Services!.Store;
            var shown = form.View!.Company;
            var other = store.AddCompany(OtherCode, "Teine OÜ");
            var full = store.AddRulesGroup("Täis");
            store.SaveRulesGroupRules(full.Id, SalaryOff());
            store.SetCompanyRulesGroup(shown.Id, full.Id);
            store.SetCompanyRulesGroup(other.Id, full.Id);
            store.AddRulesGroup("Tühi");
            var asked = new List<string>();
            form.Reload();
            Ui.Pump();
            form.CustomRulesOpening = dialog =>
            {
                Offscreen(dialog);
                Assert.Equal("Täis", dialog.ShownGroup); // opened on the company's group
                var answer = false;
                dialog.AskingDelete = question => { asked.Add(question); return answer; };
                dialog.DeleteButton.PerformClick(); // „no“: nothing
                Assert.Equal([UiText.RulesGroupDeleteQuestion("Täis", 2)], asked);
                Assert.StartsWith("Grupis „Täis“ on 2 ettevõtet. Kustutamisel jäävad need ilma grupita", asked[0], StringComparison.Ordinal);
                Assert.Contains("Täis", dialog.GroupNames);
                answer = true;
                dialog.DeleteButton.PerformClick();
                Assert.Equal(2, asked.Count);
                Assert.Equal([RulesGroup.BuiltInName, "Tühi"], dialog.GroupNames);
                Assert.Equal(RulesGroup.BuiltInName, dialog.ShownGroup); // the built-in group shown after
                Assert.Equal(UiText.RulesGroupNoGroup, dialog.GroupCellText(OtherCode));

                // an empty group: no question, Loobu would bring it back
                dialog.PickGroup("Tühi");
                dialog.DeleteButton.PerformClick();
                Assert.Equal(2, asked.Count);
                Assert.Equal([RulesGroup.BuiltInName], dialog.GroupNames);
                Assert.Equal(full.Id, store.CompanyRulesGroup(shown.Id)!.Id); // nothing written before „Salvesta“

                // a group added in this dialog, a company ticked in it, then deleted: asked too, and the company left in no group
                dialog.AskingName = (_, _) => "Vahepealne";
                dialog.AddButton.PerformClick();
                dialog.Tick(WindowFixture.RegistryCode, true);
                dialog.DeleteButton.PerformClick();
                Assert.Equal(UiText.RulesGroupDeleteQuestion("Vahepealne", 1), asked[^1]);
                Assert.StartsWith("Grupis „Vahepealne“ on 1 ettevõte. Kustutamisel jääb see ilma grupita ja arvutab MTA reeglite järgi", asked[^1], StringComparison.Ordinal); // one company: the verb in the singular
                Assert.Equal(UiText.RulesGroupNoGroup, dialog.GroupCellText(WindowFixture.RegistryCode));
                var warned = new List<string>();
                dialog.Warning = warned.Add;
                dialog.SaveButton.PerformClick();
                Assert.Empty(warned); // never a company left in a group that is not there
                Assert.Equal(DialogResult.OK, dialog.DialogResult);
                dialog.Close();
            };
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            Assert.Equal([RulesGroup.BuiltInName], store.RulesGroups().Select(g => g.Name));
            Assert.Null(store.CompanyRulesGroup(shown.Id));
            Assert.Null(store.CompanyRulesGroup(other.Id));
            Assert.True(Logged(form, UiText.RulesGroupDeleted("Täis", 2)));
            Assert.True(Logged(form, "Kohandatud reeglite grupp „Täis“ kustutatud; 2 ettevõtet jäi ilma grupita (MTA reeglid)."));
            Assert.True(Logged(form, "Kohandatud reeglite grupp „Tühi“ kustutatud."));
            Assert.False(Logged(form, UiText.RulesGroupLeft(shown.Name))); // said once, by the group's line
            Assert.True(form.View!.CustomRules.IsEmpty);
            Assert.Empty(fixture.Failures);
        }));
    }

    [Fact]
    public void Salvesta_writes_every_change_in_one_transaction_a_refusal_undoes_all_and_two_groups_may_swap_names()
    {
        using var fixture = new WindowFixture();
        Ui.Run(() => fixture.Drive(form =>
        {
            var store = form.Services!.Store;
            var shown = form.View!.Company;
            var a = store.AddRulesGroup("A");
            var b = store.AddRulesGroup("B");
            var c = store.AddRulesGroup("C");
            store.SaveRulesGroupRules(a.Id, SalaryOff());
            var warned = new List<string>();
            form.CustomRulesOpening = dialog =>
            {
                Offscreen(dialog);
                dialog.Warning = warned.Add;
                dialog.PickGroup("C");
                dialog.DeleteButton.PerformClick(); // written first at the save
                dialog.PickGroup("A");
                dialog.Tick(WindowFixture.RegistryCode, true);
                dialog.Pick(OtherAllowed().Code, ExemptionRule.On);
                dialog.AskingName = (_, _) => "Uus";
                dialog.AddButton.PerformClick();
                store.AddRulesGroup("UUS"); // another window took the name meanwhile: the store refuses it at the save
                dialog.SaveButton.PerformClick();
                Assert.Equal(["Grupp nimega „UUS“ on juba olemas: vali teine nimi."], warned);
                Assert.NotEqual(DialogResult.OK, dialog.DialogResult); // open, the picks kept for a second try
                Assert.Contains(store.RulesGroups(), g => g.Id == c.Id); // the delete before the refusal undone with it
                Assert.Null(store.CompanyRulesGroup(shown.Id));
                Assert.Equal(SalaryOff(), store.RulesGroups().Single(g => g.Id == a.Id).Rules);

                // the name freed again: the same picks saved; A and B swap their names in the same save
                store.DeleteRulesGroup(store.RulesGroups().Single(g => g.Name == "UUS").Id);
                dialog.PickGroup("A");
                dialog.AskingName = (_, _) => "B";
                dialog.RenameButton.PerformClick();
                Assert.Equal("Grupp nimega „B“ on juba olemas: vali teine nimi.", warned[^1]); // taken in the dialog: said at once
                dialog.AskingName = (_, _) => "B2";
                dialog.RenameButton.PerformClick();
                dialog.PickGroup("B");
                dialog.AskingName = (_, _) => "A";
                dialog.RenameButton.PerformClick();
                dialog.PickGroup("B2");
                dialog.AskingName = (_, _) => "B";
                dialog.RenameButton.PerformClick();
                dialog.SaveButton.PerformClick();
                Assert.Equal(DialogResult.OK, dialog.DialogResult);
                dialog.Close();
            };
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            Assert.Equal(2, warned.Count);
            Assert.Equal("B", store.RulesGroups().Single(g => g.Id == a.Id).Name);
            Assert.Equal("A", store.RulesGroups().Single(g => g.Id == b.Id).Name);
            Assert.Equal(a.Id, store.CompanyRulesGroup(shown.Id)!.Id);
            Assert.Equal(SalaryOff().WithExemption(OtherAllowed().Code, ExemptionRule.On), store.CustomRules(shown.Id));
            Assert.Contains(store.RulesGroups(), g => g.Name == "Uus");
            Assert.DoesNotContain(store.RulesGroups(), g => g.Id == c.Id);
            Assert.Empty(fixture.Failures);
        }));
    }

    [Fact]
    public void A_group_deleted_meanwhile_from_another_window_is_named_in_Estonian_and_nothing_is_saved()
    {
        using var fixture = new WindowFixture();
        Ui.Run(() => fixture.Drive(form =>
        {
            var store = form.Services!.Store;
            var shown = form.View!.Company;
            var doomed = store.AddRulesGroup("Ehitus");
            var warned = new List<string>();
            form.CustomRulesOpening = dialog =>
            {
                Offscreen(dialog);
                dialog.Warning = warned.Add;
                dialog.PickGroup("Ehitus");
                dialog.Pick("10", ExemptionRule.Off);
                dialog.Tick(WindowFixture.RegistryCode, true);
                store.DeleteRulesGroup(doomed.Id); // another window on the same store
                dialog.SaveButton.PerformClick();
                Assert.Equal(["Gruppi „Ehitus“ ei ole enam andmebaasis: see kustutati vahepeal (näiteks teises aknas). Midagi ei salvestatud: sulge aken ja ava „Kohandatud reeglid…“ uuesti."], warned);
                Assert.NotEqual(DialogResult.OK, dialog.DialogResult);
                dialog.CancelButtonControl.PerformClick();
                dialog.Close();
            };
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            Assert.Null(store.CompanyRulesGroup(shown.Id));
            Assert.True(store.CustomRules(shown.Id).IsEmpty);
            Assert.Equal("Üht gruppi ei ole enam andmebaasis: see kustutati vahepeal (näiteks teises aknas). Midagi ei salvestatud: sulge aken ja ava „Kohandatud reeglid…“ uuesti.",
                UiText.Worded(Assert.Throws<RulesGroupException>(() => store.SaveRulesGroupRules(doomed.Id, CustomRules.None)))); // the store alone knows no name
            Assert.Empty(fixture.Failures);
        }));
    }

    [Fact]
    public void A_deleted_groups_log_counts_only_the_companies_left_in_no_group_and_its_name_is_free_again_in_the_same_save()
    {
        using var fixture = new WindowFixture();
        Ui.Run(() => fixture.Drive(form =>
        {
            var store = form.Services!.Store;
            var shown = form.View!.Company;
            var other = store.AddCompany(OtherCode, "Teine OÜ");
            var x = store.AddRulesGroup("X");
            var y = store.AddRulesGroup("Y");
            var d = store.AddRulesGroup("D");
            var a = store.AddRulesGroup("A");
            store.SetCompanyRulesGroup(shown.Id, x.Id);
            store.SetCompanyRulesGroup(other.Id, x.Id);
            form.Reload();
            Ui.Pump();
            var asked = new List<string>();
            var warned = new List<string>();
            form.CustomRulesOpening = dialog =>
            {
                Offscreen(dialog);
                dialog.Warning = warned.Add;
                dialog.AskingDelete = question => { asked.Add(question); return true; };
                Assert.Equal("X", dialog.ShownGroup);
                dialog.PickGroup("Y");
                dialog.Tick(WindowFixture.RegistryCode, true); // out of X before X is deleted: in Y, not in no group
                dialog.PickGroup("X");
                dialog.DeleteButton.PerformClick();
                Assert.Equal([UiText.RulesGroupDeleteQuestion("X", 1)], asked); // only the one still in it

                // the names freed by the deletes taken again in the same save: a new group, and another group renamed
                dialog.AskingName = (_, _) => "X";
                dialog.AddButton.PerformClick();
                dialog.PickGroup("D");
                dialog.DeleteButton.PerformClick(); // empty: no question
                dialog.PickGroup("A");
                dialog.AskingName = (_, _) => "D";
                dialog.RenameButton.PerformClick();
                dialog.SaveButton.PerformClick();
                Assert.Empty(warned); // the deletes written first: no name is taken when the new and the renamed take theirs
                Assert.Equal(DialogResult.OK, dialog.DialogResult);
                dialog.Close();
            };
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            var groups = store.RulesGroups();
            Assert.Equal([RulesGroup.BuiltInName, "D", "X", "Y"], groups.Select(g => g.Name));
            Assert.Equal(a.Id, groups.Single(g => g.Name == "D").Id);
            Assert.DoesNotContain(groups, g => g.Id == x.Id || g.Id == d.Id); // the new „X“ is another group
            Assert.Equal(y.Id, store.CompanyRulesGroup(shown.Id)!.Id);
            Assert.Null(store.CompanyRulesGroup(other.Id));
            Assert.True(Logged(form, UiText.RulesGroupDeleted("X", 1)));
            Assert.True(Logged(form, "Kohandatud reeglite grupp „X“ kustutatud; 1 ettevõte jäi ilma grupita (MTA reeglid)."));
            Assert.False(Logged(form, UiText.RulesGroupDeleted("X", 2))); // the company ticked into Y is said by Y's line
            Assert.True(Logged(form, UiText.CustomRulesSaved("Y", 1, [])));
            Assert.True(Logged(form, UiText.RulesGroupDeleted("D", 0)));
            Assert.Empty(fixture.Failures);
        }));
    }

    [Fact]
    public void A_group_only_looked_at_is_neither_written_nor_logged_and_keeps_a_setting_saved_by_hand()
    {
        using var fixture = new WindowFixture();
        Ui.Run(() => fixture.Drive(form =>
        {
            var store = form.Services!.Store;
            var handWritten = SalaryOff().WithExemption(NotAllowed().Code, ExemptionRule.On); // as a store edited by hand holds it
            var looked = store.AddRulesGroup("Vaadatud");
            store.SaveRulesGroupRules(looked.Id, handWritten);
            form.CustomRulesOpening = dialog =>
            {
                Offscreen(dialog);
                Assert.Equal(RulesGroup.BuiltInName, dialog.ShownGroup);
                dialog.PickGroup("Vaadatud"); // looked at, nothing changed
                Assert.Equal(ExemptionRule.Off, dialog.ShownRule("10"));
                dialog.PickGroup(RulesGroup.BuiltInName);
                dialog.Tick(WindowFixture.RegistryCode, true); // a change elsewhere, so the save writes something
                dialog.SaveButton.PerformClick();
                Assert.Equal(DialogResult.OK, dialog.DialogResult);
                dialog.Close();
            };
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            Assert.Equal(handWritten, store.RulesGroups().Single(g => g.Id == looked.Id).Rules);
            Assert.True(Logged(form, UiText.CustomRulesSaved(RulesGroup.BuiltInName, 1, [])));
            Assert.False(Logged(form, "grupile „Vaadatud“")); // no change said where none was made

            // changed there, the group takes the grid's picks: the setting the grid cannot show goes with that save
            form.CustomRulesOpening = dialog =>
            {
                Offscreen(dialog);
                dialog.PickGroup("Vaadatud");
                dialog.Pick(OtherAllowed().Code, ExemptionRule.On);
                dialog.PickGroup(RulesGroup.BuiltInName);
                dialog.SaveButton.PerformClick();
                dialog.Close();
            };
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            var picked = SalaryOff().WithExemption(OtherAllowed().Code, ExemptionRule.On);
            Assert.Equal(picked, store.RulesGroups().Single(g => g.Id == looked.Id).Rules);
            Assert.True(Logged(form, UiText.CustomRulesSaved("Vaadatud", 0, picked.InForce)));
            Assert.Empty(fixture.Failures);
        }));
    }

    [Fact]
    public void The_group_named_beside_the_companies_and_on_the_top_line_follows_a_tick_a_rename_and_a_delete()
    {
        using var fixture = new WindowFixture();
        Ui.Run(() => fixture.Drive(form =>
        {
            var store = form.Services!.Store;
            var shown = form.View!.Company;
            var group = store.AddRulesGroup("Ehitus");
            store.SetCompanyRulesGroup(shown.Id, group.Id);
            form.Reload();
            Ui.Pump();
            const string Code = WindowFixture.RegistryCode;
            form.CustomRulesOpening = dialog =>
            {
                Offscreen(dialog);
                Assert.Equal(UiText.CustomRulesCompany(shown.Name, Code, "Ehitus"), dialog.CompanyLineText);

                // renamed: the new name beside the group's company at once, with no other group shown in between
                dialog.AskingName = (_, _) => "Ehitus ja remont";
                dialog.RenameButton.PerformClick();
                Assert.Equal("Ehitus ja remont", dialog.GroupCellText(Code));
                Assert.Equal(UiText.CustomRulesCompany(shown.Name, Code, "Ehitus ja remont"), dialog.CompanyLineText);

                dialog.Tick(Code, false);
                Assert.Equal(UiText.CustomRulesCompany(shown.Name, Code, null), dialog.CompanyLineText);
                Assert.EndsWith("ei ole üheski grupis (MTA reeglid)", dialog.CompanyLineText, StringComparison.Ordinal);
                dialog.PickGroup(RulesGroup.BuiltInName);
                dialog.Tick(Code, true);
                Assert.Equal(UiText.CustomRulesCompany(shown.Name, Code, RulesGroup.BuiltInName), dialog.CompanyLineText);

                dialog.PickGroup("Ehitus ja remont");
                dialog.Tick(Code, true);
                dialog.AskingDelete = _ => true;
                dialog.DeleteButton.PerformClick();
                Assert.Equal(UiText.CustomRulesCompany(shown.Name, Code, null), dialog.CompanyLineText);
                dialog.CancelButtonControl.PerformClick();
                dialog.Close();
            };
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            Assert.Equal(("Ehitus", group.Id), (store.CompanyRulesGroup(shown.Id)!.Name, store.CompanyRulesGroup(shown.Id)!.Id)); // Loobu: nothing saved
            Assert.Empty(fixture.Failures);
        }));
    }

    [Fact]
    public void The_card_settled_before_the_dialog_is_shown_again_from_the_store_even_when_the_dialog_is_cancelled()
    {
        using var fixture = new WindowFixture();
        Ui.Run(() => fixture.Drive(form =>
        {
            var card = form.PersonEditor;
            form.CustomRulesOpening = dialog =>
            {
                Offscreen(dialog);
                dialog.CancelButtonControl.PerformClick();
                dialog.Close();
            };

            // dropped: the card no longer shows the edits it was told to forget
            card.FirstNameBox.Text = "Muudetud";
            Assert.True(card.IsDirty);
            form.AnsweringUnsaved = () => DialogResult.No;
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            Assert.Equal((false, "MARI"), (card.IsDirty, card.FirstNameBox.Text));

            // saved: the grid shows the person as saved, though the dialog was cancelled
            card.FirstNameBox.Text = "Muudetud";
            form.AnsweringUnsaved = () => DialogResult.Yes;
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            Assert.Equal("Muudetud", ((ReviewPerson)form.PersonsGrid.CurrentRow!.Tag!).FirstName);
            Assert.Equal((false, "Muudetud"), (card.IsDirty, card.FirstNameBox.Text));
            Assert.Empty(fixture.Failures);
        }));
    }

    [Fact]
    public void A_setting_saved_by_hand_on_a_type_MTA_refuses_is_shown_as_the_default_and_goes_at_the_next_save()
    {
        using var fixture = new WindowFixture();
        Ui.Run(() => fixture.Drive(form =>
        {
            var store = form.Services!.Store;
            var company = form.View!.Company;
            var refused = NotAllowed().Code;
            store.GiveRules(company.Id, SalaryOff().WithExemption(refused, ExemptionRule.On)); // as a store edited by hand holds it
            Assert.Equal([refused], store.CustomRules(company.Id).IgnoredOn);
            form.CustomRulesOpening = dialog =>
            {
                Offscreen(dialog);
                Assert.Equal(ExemptionRule.Default, dialog.ShownRule(refused)); // shut at the default: nothing a rule could change there
                Assert.Equal(ExemptionRule.Off, dialog.ShownRule("10"));
                var matrix = dialog.Grid.Rows.Cast<DataGridViewRow>().ToDictionary(r => ((PaymentType)r.Tag!).Code, r => (string?)r.Cells["matrix"].Value);
                Assert.Equal((UiText.MatrixYes, UiText.MatrixNo), (matrix["10"], matrix[refused]));
                Assert.Equal(StoreRules.OwnGroupName(company.Id), dialog.ShownGroup); // opened on the company's group
                dialog.SaveButton.PerformClick();
                dialog.Close();
            };
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            var saved = store.CustomRules(company.Id);
            Assert.False(saved.ExemptionByType.ContainsKey(refused));
            Assert.Empty(saved.IgnoredOn);
            Assert.Equal(SalaryOff(), saved);
            Assert.True(Logged(form, $"Kohandatud reeglid salvestatud grupile „{StoreRules.OwnGroupName(company.Id)}“ (1 ettevõte): maksuvaba tulu väljas liigil 10."));
            Assert.False(Logged(form, "Kohandatud reeglid: maksuvaba")); // the title named once in the line
            Assert.Empty(fixture.Failures);
        }));
    }

    [Fact]
    public void The_persons_grids_Maksuvaba_follows_the_rule_on_the_months_types_and_marks_where_it_changed_the_cards_word()
    {
        using var fixture = new WindowFixture();
        Ui.Run(() => fixture.Drive(form =>
        {
            // the fixture's salaried person has the card's application
            DataGridViewRow Salaried() => form.PersonsGrid.Rows.Cast<DataGridViewRow>().First(r => r.Tag is ReviewPerson { IsUnmatched: false, Person.BasicExemptionApplied: true } p
                && p.Payments.Any(x => x.TypeCode == "10" && x.Declare && x.InPeriod));
            var before = Salaried().Cells["exemption"];
            Assert.NotNull(before.Value);
            Assert.DoesNotContain("Kohandatud reegel", before.ToolTipText, StringComparison.Ordinal); // no rule: no mark
            Assert.False(before.Style.Font?.Bold ?? false);

            form.Services!.Store.GiveRules(form.View!.Company.Id, SalaryOff());
            form.Reload();
            Ui.Pump();
            var after = Salaried().Cells["exemption"];
            Assert.Null(after.Value); // „väljas“ on the salary: no line carries the exemption, so the column shows „ei“
            Assert.Equal(UiText.No, after.FormattedValue);
            Assert.Equal(UiText.ExemptionByCustomRuleTip(given: false), after.ToolTipText);
            Assert.True(after.Style.Font!.Bold);
            Assert.Empty(fixture.Failures);
        }));
    }

    [Fact]
    public void The_build_computes_with_the_rules_and_its_log_names_them_once()
    {
        using var fixture = new WindowFixture();
        Ui.Run(() => fixture.Drive(form =>
        {
            var panel = form.Declaration;
            form.Tabs.SelectedIndex = 1;
            Ui.Pump();
            panel.BuildButton.PerformClick();
            Ui.Until(() => !form.IsBusy && panel.LinesGrid.Rows.Count > 0, what: "the first build");
            var salary = panel.LinesGrid.Rows.Cast<DataGridViewRow>().Select(r => ((DeclaredLine)r.Tag!).Payment).First(p => p.Line.TypeCode == "10");
            Assert.True(salary.Result!.ExemptionUsed > 0m, "the fixture's salary uses the exemption by the card's application");
            Assert.False(Logged(form, "Kohandatud reeglid:")); // none in force, nothing said

            form.Services!.Store.GiveRules(form.View!.Company.Id, SalaryOff());
            form.Reload();
            Ui.Pump();
            var before = form.LogList.Items.Count;
            panel.BuildButton.PerformClick();
            Ui.Until(() => !form.IsBusy && form.LogList.Items.Count > before, what: "the build with the rules");
            Ui.Until(() => !form.IsBusy, what: "the build's end");
            Ui.Pump();
            var line = panel.LinesGrid.Rows.Cast<DataGridViewRow>().Select(r => ((DeclaredLine)r.Tag!).Payment).First(p => p.Line.TypeCode == "10");
            Assert.Equal(0m, line.Result!.ExemptionUsed); // „väljas“ wins over the card's application
            var said = form.LogList.Items.Cast<object>().Skip(before).Select(i => i.ToString()!).ToList();
            var group = StoreRules.OwnGroupName(form.View!.Company.Id);
            Assert.Single(said, s => s.EndsWith("  " + "   " + UiText.CustomRulesInForceText(SalaryOff().InForce, group), StringComparison.Ordinal)); // after the time
            Assert.Equal($"Kohandatud reeglid (grupp „{group}“): maksuvaba tulu väljas liigil 10", UiText.CustomRulesInForceText(SalaryOff().InForce, group));
            Assert.Equal("Kohandatud reeglid: maksuvaba tulu väljas liigil 10", UiText.CustomRulesInForceText(SalaryOff().InForce));
            Assert.Empty(fixture.Failures);
        }));
    }

    [Fact]
    public void The_rules_table_applies_the_companys_rules_marks_its_cells_and_names_the_rules_in_force()
    {
        using var fixture = new WindowFixture();
        Ui.Run(() => fixture.Drive(form =>
        {
            var on = OtherAllowed().Code;
            var shownLines = new List<string>();
            form.RulesOpening = dialog =>
            {
                Offscreen(dialog);
                DataGridViewRow Row(string code) => dialog.MatrixGrid.Rows.Cast<DataGridViewRow>().Single(r => (string?)r.Cells["code"].Value == code);
                shownLines.Add(dialog.CustomRulesText);
                var mvt = dialog.MatrixGrid.Columns["mvt"]!;
                if (dialog.CustomRulesText == UiText.CustomRulesNone)
                {
                    Assert.Equal("MVT_610", (string?)Row("10").Cells["mvt"].Value);
                    Assert.Equal(72, mvt.Width); // no rule: the table as before
                }
                else
                {
                    Assert.Equal(UiText.RulesCustomCell(UiText.RulesNone, ExemptionRule.Off), (string?)Row("10").Cells["mvt"].Value);
                    Assert.Equal("— (väljas, kohandatud)", (string?)Row("10").Cells["mvt"].Value);
                    var own = StoreRules.OwnGroupName(form.View!.Company.Id);
                    Assert.Equal(UiText.RulesCustomTip(ExemptionRule.Off, own), Row("10").Cells["mvt"].ToolTipText);
                    Assert.StartsWith($"Grupi „{own}“ kohandatud reegel: ", Row("10").Cells["mvt"].ToolTipText, StringComparison.Ordinal); // the group's rule, by its name
                    // „sees“: applied without the case's application, and marked
                    dialog.ExemptionBox.Checked = false;
                    Assert.Equal("MVT_610 (sees, kohandatud)", (string?)Row(on).Cells["mvt"].Value);
                    var other = PaymentTypes.All.First(t => t.BasicExemptionAllowed && t.Code != "10" && t.Code != on && t.Payee == Residency.Resident).Code;
                    Assert.Equal(UiText.RulesNone, (string?)Row(other).Cells["mvt"].Value); // a type the rules leave alone: the case's word
                    Ui.Pump();
                    // the marked cells are read whole: the column is as wide as its widest cell, the bold words included
                    Assert.True(Row(on).Cells["mvt"].PreferredSize.Width <= mvt.Width, $"{Row(on).Cells["mvt"].PreferredSize.Width} > {mvt.Width}");
                    Assert.True(Row("10").Cells["mvt"].PreferredSize.Width <= mvt.Width);
                }

                dialog.Close();
            };
            form.RulesButton.PerformClick();
            Ui.Pump();
            var rules = SalaryOff().WithExemption(on, ExemptionRule.On);
            form.Services!.Store.GiveRules(form.View!.Company.Id, rules);
            form.RulesButton.PerformClick();
            Ui.Pump();
            var group = StoreRules.OwnGroupName(form.View!.Company.Id);
            Assert.Equal([UiText.CustomRulesNone, UiText.CustomRulesInForceText(rules.InForce, group)], shownLines);
            Assert.Equal($"Kohandatud reeglid (grupp „{group}“): maksuvaba tulu väljas liigil 10; sees liigil {on}", shownLines[1]);
            Assert.Empty(fixture.Failures);
        }));
    }

    [Fact]
    public void The_calculator_follows_the_rule_of_the_type_chosen()
    {
        static string Line(CalculatorDialog dialog, string label) =>
            Assert.Single(dialog.OutputText.Split(Environment.NewLine), l => l.StartsWith(label, StringComparison.Ordinal))[28..].Trim(); // the figure alone: "700,00" ends with "0,00" too

        using var fixture = new WindowFixture();
        Ui.Run(() => fixture.Drive(form =>
        {
            var on = OtherAllowed().Code;
            form.Services!.Store.GiveRules(form.View!.Company.Id, SalaryOff().WithExemption(on, ExemptionRule.On));
            var opened = false;
            form.CalculatorOpening = dialog =>
            {
                opened = true;
                var said = new List<string>();
                dialog.Complaining = said.Add;
                int Index(string code) => dialog.TypeBox.Items.Cast<Choice>().Select(c => c.Value).ToList().IndexOf(code);

                // 10 „väljas“: the tick cleared and shut, the reason beside it, nothing exempted, an own figure not read
                dialog.TypeBox.SelectedIndex = Index("10");
                Assert.Equal((false, false), (dialog.ExemptionAppliedBox.Checked, dialog.ExemptionAppliedBox.Enabled));
                var own = StoreRules.OwnGroupName(form.View!.Company.Id);
                Assert.Equal(UiText.CalculatorRuleText(ExemptionRule.Off, own), dialog.RuleNoteText);
                Assert.StartsWith($"Grupi „{own}“ kohandatud reegel: ", dialog.RuleNoteText, StringComparison.Ordinal); // the group's rule, by its name
                Assert.False(dialog.ExemptionBox.Enabled);
                dialog.ExemptionBox.Text = "100";
                dialog.AmountBox.Text = "1000";
                dialog.DirectionBox.SelectedIndex = 1;
                dialog.ComputeNow();
                Assert.Empty(said);
                Assert.Equal(UiText.Money(0m), Line(dialog, UiText.ExemptionUsed));

                // „sees“: the tick set and shut, the legal allowance applied
                dialog.ExemptionBox.Text = "";
                dialog.TypeBox.SelectedIndex = Index(on);
                Assert.Equal((true, false), (dialog.ExemptionAppliedBox.Checked, dialog.ExemptionAppliedBox.Enabled));
                Assert.Equal(UiText.CalculatorRuleText(ExemptionRule.On, own), dialog.RuleNoteText);
                dialog.ComputeNow();
                Assert.Empty(said);
                Assert.Equal(UiText.Money(TaxRates.Year2026.BasicExemptionMonth), Line(dialog, UiText.ExemptionUsed));

                // a type the rules leave alone: the accountant's own tick back, open
                var free = PaymentTypes.All.First(t => t.BasicExemptionAllowed && t.Code != "10" && t.Code != on && t.Payee == Residency.Resident).Code;
                dialog.TypeBox.SelectedIndex = Index(free);
                Assert.Equal((true, true), (dialog.ExemptionAppliedBox.Checked, dialog.ExemptionAppliedBox.Enabled));
                Assert.Equal("", dialog.RuleNoteText);
                dialog.ExemptionAppliedBox.Checked = false;
                dialog.TypeBox.SelectedIndex = Index(on);
                Assert.True(dialog.ExemptionAppliedBox.Checked);
                dialog.TypeBox.SelectedIndex = Index(free);
                Assert.False(dialog.ExemptionAppliedBox.Checked); // the accountant's untick kept through the rule's forced tick
            };
            Assert.True(form.CalculatorButton.Enabled);
            form.CalculatorButton.PerformClick();
            Ui.Pump();
            Assert.True(opened);
            Assert.Empty(fixture.Failures);
        }));
    }

    [Fact]
    public void The_simulation_computes_the_example_with_the_companys_rules_and_says_them()
    {
        using var fixture = new WindowFixture();
        Ui.Run(() => fixture.Drive(form =>
        {
            decimal? used = null;
            string? review = null;
            string? line = null;
            form.SimulationOpening = dialog =>
            {
                Offscreen(dialog);
                dialog.RunButton.PerformClick();
                Ui.Pump();
                Assert.Null(dialog.Result!.Refusal);
                used = Assert.Single(dialog.Result.Lines).Result!.ExemptionUsed;
                review = dialog.ReviewText;
                line = dialog.RulesLineText;
                Assert.Equal(form.Services!.Store.CustomRules(form.View!.Company.Id), dialog.Result.CustomRules);
                Assert.Equal(form.Services!.Store.CompanyRulesGroup(form.View!.Company.Id)?.Name, dialog.Result.CustomRulesGroup);
                dialog.Close();
            };
            form.SimulationButton.PerformClick();
            Ui.Pump();
            Assert.True(used > 0m); // the example's card has the application
            Assert.DoesNotContain("Kohandatud reeglid", review, StringComparison.Ordinal);
            Assert.Equal("", line);

            form.Services!.Store.GiveRules(form.View!.Company.Id, SalaryOff());
            form.SimulationButton.PerformClick();
            Ui.Pump();
            Assert.Equal(0m, used);
            var group = StoreRules.OwnGroupName(form.View!.Company.Id);
            Assert.Contains(UiText.CustomRulesInForceText(SalaryOff().InForce, group) + " (valitud ettevõtte omad)", review, StringComparison.Ordinal);
            Assert.Equal(UiText.CustomRulesInForceText(SalaryOff().InForce, group), line);
            Assert.Contains($"(grupp „{group}“)", line, StringComparison.Ordinal);
            Assert.Empty(fixture.Failures);
        }));
    }

    [Fact]
    public void The_summary_header_names_the_rules_in_force_at_its_run_and_keeps_them()
    {
        using var fixture = new WindowFixture();
        var headers = new List<string>();
        var kept = new List<RunSummary>();
        Ui.Run(() => fixture.Drive(form =>
        {
            form.SummaryOpening = dialog => { headers.Add(dialog.HeaderText); kept.Add(dialog.Summary); };
            form.MatchButton.PerformClick();
            Ui.Until(() => !form.IsBusy, what: "the search without rules");
            Ui.Pump();
            Assert.DoesNotContain("Kohandatud reeglid", Assert.Single(headers), StringComparison.Ordinal);
            Assert.Empty(kept[0].RulesInForce);

            // in a group with no rules (the built-in one before any rule is set): none in force, and no group kept without them
            form.Services!.Store.SetCompanyRulesGroup(form.View!.Company.Id, RulesGroup.BuiltInId);
            form.Reload();
            Ui.Pump();
            Assert.Equal(RulesGroup.BuiltInName, form.View!.CustomRulesGroup);
            form.MatchButton.PerformClick();
            Ui.Until(() => !form.IsBusy, what: "the search in a group without rules");
            Ui.Pump();
            Assert.Equal(2, headers.Count);
            Assert.Empty(kept[1].RulesInForce);
            Assert.Null(kept[1].CustomRulesGroup);

            form.Services!.Store.GiveRules(form.View!.Company.Id, SalaryOff());
            form.Reload();
            Ui.Pump();
            form.MatchButton.PerformClick();
            Ui.Until(() => !form.IsBusy, what: "the search with the rules");
            Ui.Pump();
            Assert.Equal(3, headers.Count);
            var group = StoreRules.OwnGroupName(form.View!.Company.Id);
            Assert.Contains(UiText.CustomRulesInForceText(SalaryOff().InForce, group), headers[2], StringComparison.Ordinal);
            Assert.Equal(SalaryOff().InForce, kept[2].RulesInForce);
            Assert.Equal(group, kept[2].CustomRulesGroup);

            // the group renamed and the rules changed since: „Viimane kokkuvõte…“ still says what applied at its run, and by which group
            var store = form.Services.Store;
            store.RenameRulesGroup(store.CompanyRulesGroup(form.View!.Company.Id)!.Id, "Hiljem");
            store.GiveRules(form.View!.Company.Id, CustomRules.None);
            form.SummaryButton.PerformClick();
            Ui.Pump();
            Assert.Equal(4, headers.Count);
            Assert.Contains(UiText.CustomRulesInForceText(SalaryOff().InForce, group), headers[3], StringComparison.Ordinal);
            Assert.DoesNotContain("Hiljem", headers[3], StringComparison.Ordinal);
            Assert.Empty(fixture.Failures);
        }));
    }

    [Fact]
    public void The_rules_in_force_are_worded_as_the_owner_wrote_them()
    {
        var rules = new List<CustomRuleInForce>
        {
            new(CustomRules.ExemptionKind, ExemptionRule.Off, ["50", "57"]),
            new(CustomRules.ExemptionKind, ExemptionRule.On, ["10"]),
        };
        Assert.Equal("Kohandatud reeglid: maksuvaba tulu väljas liikidel 50, 57; sees liigil 10", UiText.CustomRulesInForceText(rules));
        Assert.Equal("Kohandatud reeglid (grupp „Grupp 1“): maksuvaba tulu väljas liikidel 50, 57; sees liigil 10", UiText.CustomRulesInForceText(rules, "Grupp 1"));
        Assert.Equal(UiText.CustomRulesNone, UiText.CustomRulesInForceText([]));
        Assert.Equal(UiText.CustomRulesNone, UiText.CustomRulesInForceText([], "Grupp 1")); // a group with no rules: none in force
        Assert.Equal("later On 10", UiText.CustomRuleText(new CustomRuleInForce("later", ExemptionRule.On, ["10"]))); // a later kind by its own names
    }
}
