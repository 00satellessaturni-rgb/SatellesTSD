using SatellesTSD.Core.Declare;
using SatellesTSD.Core.Model;
using SatellesTSD.Core.Review;
using SatellesTSD.Core.Tax;

namespace SatellesTSD.WindowTests;

/// <summary>The company's custom rules as the window runs them (the owner's words of 2026-12-03: "custom configurable matrix
/// in Settings -> for now, option to set tax exemption default/on/off for certain income codes; summary window also displays
/// when custom rules are enabled"): the Seaded dialog, saved to every company by default or to the one shown, the review and
/// the build following them, the rules table marking the company's own cells, the Calculator and the simulation computing
/// with them, and the summary keeping the rules in force at its run.</summary>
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

    [Fact]
    public void The_dialog_lists_every_type_offers_on_and_off_only_where_MTA_allows_and_saves_to_every_company_by_default()
    {
        using var fixture = new WindowFixture();
        Ui.Run(() => fixture.Drive(form =>
        {
            var store = form.Services!.Store;
            var other = store.AddCompany("87654321", "Teine OÜ");
            var shown = form.View!.Company;
            var opened = 0;
            Assert.True(form.CustomRulesItem.Enabled);
            form.CustomRulesOpening = dialog =>
            {
                opened++;
                Offscreen(dialog);
                Assert.Equal(PaymentTypes.All.Count, dialog.Grid.Rows.Count);
                Assert.True(dialog.ApplyAllBox.Checked); // the owner's answer: ticked by default
                Assert.Equal(UiText.CustomRulesNextBuild, dialog.NextBuildText);
                Assert.Contains("„Koosta read“", dialog.NextBuildText, StringComparison.Ordinal);
                Assert.True(dialog.Choosable("10"));
                Assert.False(dialog.Choosable(NotAllowed().Code)); // MTA refuses MVT there: nothing a rule could change
                Assert.Throws<InvalidOperationException>(() => dialog.Pick(NotAllowed().Code, ExemptionRule.On));
                Assert.All(PaymentTypes.All, t => Assert.Equal(ExemptionRule.Default, dialog.ShownRule(t.Code)));
                dialog.Pick("10", ExemptionRule.Off);
                dialog.Pick(OtherAllowed().Code, ExemptionRule.On);
                dialog.SaveButton.PerformClick();
                Assert.Equal(DialogResult.OK, dialog.DialogResult);
                dialog.Close();
            };
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            Assert.Equal(1, opened);
            var expected = SalaryOff().WithExemption(OtherAllowed().Code, ExemptionRule.On);
            Assert.Equal(expected, store.CustomRules(shown.Id));
            Assert.Equal(expected, store.CustomRules(other.Id)); // every company of the store
            Assert.True(Logged(form, UiText.CustomRulesSaved(UiText.CustomRulesForAll(2), expected.InForce)));
            Assert.Equal(expected, form.View!.CustomRules); // the review follows at once

            // opened again: the saved rules shown; unticked, the default put back for the company shown alone
            form.CustomRulesOpening = dialog =>
            {
                opened++;
                Offscreen(dialog);
                Assert.Equal(ExemptionRule.Off, dialog.ShownRule("10"));
                Assert.Equal(ExemptionRule.On, dialog.ShownRule(OtherAllowed().Code));
                dialog.ResetButton.PerformClick();
                Assert.All(PaymentTypes.All, t => Assert.Equal(ExemptionRule.Default, dialog.ShownRule(t.Code)));
                Assert.Equal(expected, store.CustomRules(shown.Id)); // nothing saved before „Salvesta“
                dialog.ApplyAllBox.Checked = false;
                dialog.SaveButton.PerformClick();
                dialog.Close();
            };
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            Assert.True(store.CustomRules(shown.Id).IsEmpty);
            Assert.Equal(expected, store.CustomRules(other.Id));
            Assert.True(Logged(form, UiText.CustomRulesSaved(UiText.CustomRulesForCompany(shown.Name), [])));
            Assert.True(form.View!.CustomRules.IsEmpty);

            // Loobu: nothing saved
            form.CustomRulesOpening = dialog =>
            {
                Offscreen(dialog);
                dialog.Pick("10", ExemptionRule.Off);
                dialog.CancelButtonControl.PerformClick();
                dialog.Close();
            };
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            Assert.True(store.CustomRules(shown.Id).IsEmpty);
            Assert.Empty(fixture.Failures);
        }));
        Assert.True(AppSettings.Load(fixture.SettingsPath).Dialogs!.ContainsKey("customRules"));

        // no company shown: the item is off
        using var empty = new WindowFixture(empty: true);
        Ui.Run(() => empty.Drive(form => Assert.False(form.CustomRulesItem.Enabled)));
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
            store.SaveCustomRules(company.Id, SalaryOff().WithExemption(refused, ExemptionRule.On)); // as a store edited by hand holds it
            Assert.Equal([refused], store.CustomRules(company.Id).IgnoredOn);
            form.CustomRulesOpening = dialog =>
            {
                Offscreen(dialog);
                Assert.Equal(ExemptionRule.Default, dialog.ShownRule(refused)); // shut at the default: nothing a rule could change there
                Assert.Equal(ExemptionRule.Off, dialog.ShownRule("10"));
                var matrix = dialog.Grid.Rows.Cast<DataGridViewRow>().ToDictionary(r => ((PaymentType)r.Tag!).Code, r => (string?)r.Cells["matrix"].Value);
                Assert.Equal((UiText.MatrixYes, UiText.MatrixNo), (matrix["10"], matrix[refused]));
                dialog.ApplyAllBox.Checked = false;
                dialog.SaveButton.PerformClick();
                dialog.Close();
            };
            form.CustomRulesItem.PerformClick();
            Ui.Pump();
            var saved = store.CustomRules(company.Id);
            Assert.False(saved.ExemptionByType.ContainsKey(refused));
            Assert.Empty(saved.IgnoredOn);
            Assert.Equal(SalaryOff(), saved);
            Assert.True(Logged(form, $"Kohandatud reeglid salvestatud ettevõttele {company.Name}: maksuvaba tulu väljas liigil 10."));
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

            form.Services!.Store.SaveCustomRules(form.View!.Company.Id, SalaryOff());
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

            form.Services!.Store.SaveCustomRules(form.View!.Company.Id, SalaryOff());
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
            Assert.Single(said, s => s.EndsWith("  " + "   " + UiText.CustomRulesInForceText(SalaryOff().InForce), StringComparison.Ordinal)); // after the time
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
                    Assert.Equal(UiText.RulesCustomTip(ExemptionRule.Off), Row("10").Cells["mvt"].ToolTipText);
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
            form.Services!.Store.SaveCustomRules(form.View!.Company.Id, rules);
            form.RulesButton.PerformClick();
            Ui.Pump();
            Assert.Equal([UiText.CustomRulesNone, UiText.CustomRulesInForceText(rules.InForce)], shownLines);
            Assert.Equal($"Kohandatud reeglid: maksuvaba tulu väljas liigil 10; sees liigil {on}", shownLines[1]);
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
            form.Services!.Store.SaveCustomRules(form.View!.Company.Id, SalaryOff().WithExemption(on, ExemptionRule.On));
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
                Assert.Equal(UiText.CalculatorRuleText(ExemptionRule.Off), dialog.RuleNoteText);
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
                Assert.Equal(UiText.CalculatorRuleText(ExemptionRule.On), dialog.RuleNoteText);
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
                dialog.Close();
            };
            form.SimulationButton.PerformClick();
            Ui.Pump();
            Assert.True(used > 0m); // the example's card has the application
            Assert.DoesNotContain("Kohandatud reeglid", review, StringComparison.Ordinal);
            Assert.Equal("", line);

            form.Services!.Store.SaveCustomRules(form.View!.Company.Id, SalaryOff());
            form.SimulationButton.PerformClick();
            Ui.Pump();
            Assert.Equal(0m, used);
            Assert.Contains(UiText.CustomRulesInForceText(SalaryOff().InForce), review, StringComparison.Ordinal);
            Assert.Equal(UiText.CustomRulesInForceText(SalaryOff().InForce), line);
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

            form.Services!.Store.SaveCustomRules(form.View!.Company.Id, SalaryOff());
            form.Reload();
            Ui.Pump();
            form.MatchButton.PerformClick();
            Ui.Until(() => !form.IsBusy, what: "the search with the rules");
            Ui.Pump();
            Assert.Equal(2, headers.Count);
            Assert.Contains(UiText.CustomRulesInForceText(SalaryOff().InForce), headers[1], StringComparison.Ordinal);
            Assert.Equal(SalaryOff().InForce, kept[1].RulesInForce);

            // the rules changed since: „Viimane kokkuvõte…“ still says what applied at its run
            form.Services.Store.SaveCustomRules(form.View!.Company.Id, CustomRules.None);
            form.SummaryButton.PerformClick();
            Ui.Pump();
            Assert.Equal(3, headers.Count);
            Assert.Contains(UiText.CustomRulesInForceText(SalaryOff().InForce), headers[2], StringComparison.Ordinal);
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
        Assert.Equal(UiText.CustomRulesNone, UiText.CustomRulesInForceText([]));
        Assert.Equal("later On 10", UiText.CustomRuleText(new CustomRuleInForce("later", ExemptionRule.On, ["10"]))); // a later kind by its own names
    }
}
