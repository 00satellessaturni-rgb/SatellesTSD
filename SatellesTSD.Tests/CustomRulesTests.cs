using SatellesTSD.Core.Declare;
using SatellesTSD.Core.Matching;
using SatellesTSD.Core.Model;
using SatellesTSD.Core.Review;
using SatellesTSD.Core.Store;
using SatellesTSD.Core.Tax;
using SatellesTSD.Infrastructure;

namespace SatellesTSD.Tests;

/// <summary>The company's custom rules (Seaded → „Kohandatud reeglid…“), for now the basic exemption per payment type:
/// „sees“ applies it on the type for every person, the card's tick or not (only where matrix column V allows it); „väljas“
/// never applies it on the type, whatever the card says; „vaikimisi“ is the law's rule as before. The model and its JSON,
/// the engine and the month's pool, the review's checks, the store and its upgrade, the build, the rules table, the
/// simulation and the run summary's record.</summary>
public class CustomRulesTests
{
    private static readonly TaxRates Rates = TaxRates.Year2026;
    private static readonly MonthAllocator Allocator = new(new TaxEngine(Rates));
    private static readonly PaymentType Salary = PaymentTypes.Get("10");
    private static readonly PaymentType TaxOnly = PaymentTypes.Get("16");
    private static readonly PaymentType Rent = PaymentTypes.Get("50");
    private static readonly PaymentType SocialOnly = PaymentTypes.Get("37"); // column V says no, and no income tax
    private static readonly PaymentType ServiceFee = PaymentTypes.Get("180"); // column V says no, income tax 10 %
    private static readonly PaymentType NonResidentSalary = PaymentTypes.Get("120");

    /// <summary>A resident outside the II pillar, the minimum off: the income tax and the exemption alone tell the case.</summary>
    private static readonly PayeeTaxFacts Ticked = new(Residency.Resident, FundedPensionMember: false, BasicExemptionApplied: true, SocialTaxMinimumApplies: false);

    private static readonly PayeeTaxFacts Unticked = Ticked with { BasicExemptionApplied = false };

    private static CustomRules Rules(params (string Code, ExemptionRule Rule)[] settings) =>
        new(settings.ToDictionary(s => s.Code, s => s.Rule));

    private static MonthPayment Pay(string key, PaymentType type, decimal amount, int day = 10) =>
        new(key, type, amount, AmountIsNet: false, new DateOnly(2026, 10, day));

    // ---------------------------------------------------------------- the model

    [Fact]
    public void Only_what_differs_from_the_default_is_kept_and_an_empty_set_is_no_custom_rule()
    {
        Assert.True(CustomRules.None.IsEmpty);
        Assert.True(Rules(("10", ExemptionRule.Default), (" ", ExemptionRule.On)).IsEmpty);
        Assert.Equal(CustomRules.None, Rules(("10", ExemptionRule.Default)));

        var rules = Rules((" 10 ", ExemptionRule.On), ("50", ExemptionRule.Off));
        Assert.Equal(["10", "50"], rules.ExemptionByType.Keys);
        Assert.Equal((ExemptionRule.On, ExemptionRule.Off, ExemptionRule.Default), (rules.Saved("10"), rules.Saved("50"), rules.Saved("16")));
        Assert.True(rules.WithExemption("10", ExemptionRule.Default).WithExemption("50", ExemptionRule.Default).IsEmpty);
        Assert.Equal(rules, CustomRules.None.WithExemption("50", ExemptionRule.Off).WithExemption("10", ExemptionRule.On));
        Assert.NotEqual(rules, rules.WithExemption("10", ExemptionRule.Off));
    }

    [Fact]
    public void An_on_is_applied_only_where_column_V_allows_it_and_one_saved_elsewhere_is_ignored_and_listed()
    {
        var rules = Rules(("10", ExemptionRule.On), ("37", ExemptionRule.On), ("180", ExemptionRule.Off), ("999", ExemptionRule.On));

        Assert.Equal(ExemptionRule.On, rules.ExemptionFor(Salary));
        Assert.Equal(ExemptionRule.Default, rules.ExemptionFor(SocialOnly)); // V = EI: nothing can change it
        Assert.Equal(ExemptionRule.Default, rules.ExemptionFor(ServiceFee)); // an off on such a type changes nothing either
        Assert.Equal(["37", "999"], rules.IgnoredOn);
        Assert.True(rules.ExemptionApplies(Salary, cardTick: false));
        Assert.False(rules.ExemptionApplies(ServiceFee, cardTick: true));
        Assert.False(Rules(("180", ExemptionRule.On)).ExemptionApplies(ServiceFee, cardTick: false));
    }

    [Fact]
    public void The_rules_in_force_name_off_first_then_on_each_with_its_types_in_the_tables_order()
    {
        var rules = Rules(("57", ExemptionRule.Off), ("10", ExemptionRule.On), ("50", ExemptionRule.Off), ("37", ExemptionRule.On), ("180", ExemptionRule.Off));

        Assert.Equal(
            [new CustomRuleInForce(CustomRules.ExemptionKind, ExemptionRule.Off, ["50", "57"]), new CustomRuleInForce(CustomRules.ExemptionKind, ExemptionRule.On, ["10"])],
            rules.InForce);
        Assert.Empty(CustomRules.None.InForce);
        Assert.Empty(Rules(("37", ExemptionRule.On)).InForce); // ignored: nothing in force
    }

    [Fact]
    public void The_rules_come_back_from_their_json_and_a_text_that_is_none_or_a_later_kind_is_read_for_what_it_knows()
    {
        var rules = Rules(("10", ExemptionRule.On), ("50", ExemptionRule.Off));
        Assert.Equal("{\"version\":1,\"exemption\":{\"10\":\"On\",\"50\":\"Off\"}}", rules.ToJson());
        Assert.Equal(rules, CustomRules.FromJson(rules.ToJson()));
        Assert.Equal("{\"version\":1,\"exemption\":{}}", CustomRules.None.ToJson());

        // inside a line's facts snapshot, the store's own shape and nothing more (no worked-out properties)
        var facts = Unticked with { CustomRules = rules };
        var snapshot = System.Text.Json.JsonSerializer.Serialize(facts);
        Assert.Contains("\"CustomRules\":" + rules.ToJson(), snapshot, StringComparison.Ordinal);
        Assert.Equal(facts, System.Text.Json.JsonSerializer.Deserialize<PayeeTaxFacts>(snapshot));

        Assert.Equal(CustomRules.None, CustomRules.FromJson(null));
        Assert.Equal(CustomRules.None, CustomRules.FromJson("not json"));
        Assert.Equal(CustomRules.None, CustomRules.FromJson("[1,2]"));
        // a later shape: a kind and a setting this build does not know, a setting by number — skipped, the rest read
        Assert.Equal(Rules(("10", ExemptionRule.On)), CustomRules.FromJson("{\"version\":2,\"exemption\":{\"10\":\"On\",\"16\":\"Half\",\"50\":1,\"57\":\"2\"},\"minimum\":{\"10\":\"Off\"}}"));
    }

    // ---------------------------------------------------------------- the engine and the month's pool

    [Fact]
    public void Without_a_custom_rule_the_card_decides_as_before()
    {
        var ticked = Allocator.Allocate([Pay("a", Salary, 1000m)], Ticked);
        var unticked = Allocator.Allocate([Pay("a", Salary, 1000m)], Unticked);
        Assert.Equal(ticked.Payments[0].Result, Allocator.Allocate([Pay("a", Salary, 1000m)], Ticked with { CustomRules = CustomRules.None }).Payments[0].Result);

        Assert.Equal((ExemptionKind.Mvt610, Rates.BasicExemptionMonth), (ticked.Payments[0].Result.ExemptionKind, ticked.ExemptionOffered));
        Assert.Equal((ExemptionKind.None, 0m), (unticked.Payments[0].Result.ExemptionKind, unticked.ExemptionOffered));
    }

    [Fact]
    public void On_applies_the_legal_allowance_on_the_type_without_the_cards_tick()
    {
        var rules = Rules(("10", ExemptionRule.On));
        var month = Allocator.Allocate([Pay("a", Salary, 1000m)], Unticked with { CustomRules = rules });

        var result = Assert.Single(month.Payments).Result;
        Assert.Equal(ExemptionKind.Mvt610, result.ExemptionKind);
        Assert.Equal(Rates.BasicExemptionMonth, month.ExemptionOffered);
        // the very figures the card's tick gives
        Assert.Equal(Allocator.Allocate([Pay("a", Salary, 1000m)], Ticked).Payments[0].Result, result);

        // the pension age's allowance as ever (MVT_650)
        var older = Allocator.Allocate([Pay("a", Salary, 1000m)], Unticked with { CustomRules = rules, PensionAgeThisYear = true });
        Assert.Equal((ExemptionKind.Mvt650, Rates.PensionAgeExemptionMonth), (older.Payments[0].Result.ExemptionKind, older.ExemptionOffered));

        // with the tick and the card's own figure, the figure stands: it is the application's
        var own = Allocator.Allocate([Pay("a", Salary, 1000m)], Ticked with { CustomRules = rules, BasicExemptionMonthly = 300m });
        Assert.Equal((300m, 300m), (own.ExemptionOffered, own.Payments[0].Result.ExemptionUsed));
        // without the tick an own figure is refused as before
        Assert.ThrowsAny<InvalidOperationException>(() => Allocator.Allocate([Pay("a", Salary, 1000m)], Unticked with { CustomRules = rules, BasicExemptionMonthly = 300m }));
    }

    [Fact]
    public void Off_never_applies_the_exemption_on_the_type_and_the_months_pool_goes_to_the_other_types()
    {
        var rules = Rules(("10", ExemptionRule.Off));
        var month = Allocator.Allocate([Pay("a", Salary, 1000m, 5), Pay("b", TaxOnly, 500m, 20)], Ticked with { CustomRules = rules });

        var salary = month.Payments.Single(p => p.Payment.Key == "a").Result;
        var other = month.Payments.Single(p => p.Payment.Key == "b").Result;
        Assert.Equal((ExemptionKind.None, 0m), (salary.ExemptionKind, salary.ExemptionUsed));
        Assert.Equal(Math.Round((1000m - salary.UnemploymentEmployee) * 0.22m, 2, MidpointRounding.AwayFromZero), salary.IncomeTax); // taxed in full
        Assert.Equal((ExemptionKind.Mvt610, 500m), (other.ExemptionKind, other.ExemptionUsed)); // the pool was left whole for it
        Assert.Equal((Rates.BasicExemptionMonth, Rates.BasicExemptionMonth - 500m), (month.ExemptionOffered, month.ExemptionLeft));
    }

    [Fact]
    public void A_month_with_an_on_type_and_a_default_type_shares_one_pool_used_by_the_on_type_alone_when_unticked()
    {
        var month = Allocator.Allocate([Pay("a", Rent, 300m, 5), Pay("b", Salary, 1000m, 20)], Unticked with { CustomRules = Rules(("50", ExemptionRule.On)) });

        Assert.Equal(Rates.BasicExemptionMonth, month.ExemptionOffered);
        Assert.Equal(300m, month.Payments.Single(p => p.Payment.Key == "a").Result.ExemptionUsed);
        Assert.Equal(ExemptionKind.None, month.Payments.Single(p => p.Payment.Key == "b").Result.ExemptionKind);
        Assert.Equal(Rates.BasicExemptionMonth - 300m, month.ExemptionLeft);
    }

    [Fact]
    public void An_on_rule_on_a_type_the_month_does_not_pay_opens_no_pool_for_a_person_without_the_application()
    {
        // only an „on“ type paid in the month opens the legal allowance: a salary-only month under „sees“ on 50 is the card's
        var month = Allocator.Allocate([Pay("a", Salary, 1000m)], Unticked with { CustomRules = Rules(("50", ExemptionRule.On)) });

        Assert.Equal((0m, 0m), (month.ExemptionOffered, month.ExemptionLeft));
        Assert.Equal(ExemptionKind.None, Assert.Single(month.Payments).Result.ExemptionKind);
    }

    [Fact]
    public void An_on_saved_on_a_type_column_V_refuses_changes_nothing()
    {
        var month = Allocator.Allocate([Pay("a", ServiceFee, 1000m)], new PayeeTaxFacts(Residency.NonResident, CustomRules: Rules(("180", ExemptionRule.On))));

        Assert.Equal((ExemptionKind.None, 0m), (month.Payments[0].Result.ExemptionKind, month.ExemptionOffered));
        Assert.Equal(ExemptionKind.None, EffectiveFlags.Of(SocialOnly, Unticked with { CustomRules = Rules(("37", ExemptionRule.On)) }).ExemptionKind);
    }

    [Fact]
    public void A_payment_whose_own_facts_carry_other_rules_than_the_months_is_refused()
    {
        var own = Unticked with { CustomRules = Rules(("10", ExemptionRule.On)) };
        var e = Assert.Throws<InvalidOperationException>(() => Allocator.Allocate([new MonthPayment("a", Salary, 1000m, false, new DateOnly(2026, 10, 5), own)], Unticked));
        Assert.Contains(nameof(PayeeTaxFacts.CustomRules), e.Message, StringComparison.Ordinal);
        // none and an empty set are the same: no custom rule
        Allocator.Allocate([new MonthPayment("a", Salary, 1000m, false, new DateOnly(2026, 10, 5), Unticked with { CustomRules = CustomRules.None })], Unticked);
    }

    // ---------------------------------------------------------------- the checks

    [Fact]
    public void A_non_residents_exemption_applied_by_the_rule_outside_the_EEA_is_refused_and_says_the_rule()
    {
        var american = new PayeeTaxFacts(Residency.NonResident, ResidenceCountry: "us", SocialTaxMinimumApplies: false);

        var byRule = Assert.Single(PaymentChecks.Check(NonResidentSalary, american with { CustomRules = Rules(("120", ExemptionRule.On)) }, 1000m, Rates));
        Assert.Equal(PaymentChecks.ExemptionNotEea, byRule.Code);
        Assert.Equal(["US", PaymentChecks.ExemptionByCustomRule], byRule.Args);

        // the card ticked as well: the rule's „Vaikimisi“ alone would leave the exemption on by the tick, so its own figure
        var both = Assert.Single(PaymentChecks.Check(NonResidentSalary, american with { BasicExemptionApplied = true, CustomRules = Rules(("120", ExemptionRule.On)) }, 1000m, Rates));
        Assert.Equal(["US", PaymentChecks.ExemptionByCustomRuleAndCard], both.Args);
        Assert.Contains("untick the card's application and set the type's rule back to the default", both.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("untick", byRule.Message, StringComparison.Ordinal); // no application to untick
        Assert.All(new[] { byRule, both }, r => Assert.Contains("If the country is wrong, correct it on the card", r.Message, StringComparison.Ordinal));

        var byCard = Assert.Single(PaymentChecks.Check(NonResidentSalary, american with { BasicExemptionApplied = true }, 1000m, Rates));
        Assert.Equal(PaymentChecks.ExemptionNotEea, byCard.Code);
        Assert.Equal(["US"], byCard.Args);

        // off takes it away whatever the card says: nothing exempted, nothing refused
        Assert.Empty(PaymentChecks.Check(NonResidentSalary, american with { BasicExemptionApplied = true, CustomRules = Rules(("120", ExemptionRule.Off)) }, 1000m, Rates));
        Assert.Empty(PaymentChecks.Check(NonResidentSalary, american, 1000m, Rates));
    }

    // ---------------------------------------------------------------- the store

    [Fact]
    public void A_company_keeps_its_own_rules_an_empty_set_takes_them_away_and_all_companies_get_the_same_at_once()
    {
        using var store = SqliteStore.InMemory();
        var company = store.AddCompany("10235688", "Näidis OÜ");
        var other = store.AddCompany("12345678", "Muu OÜ");
        Assert.Equal(CustomRules.None, store.CustomRules(company.Id));

        var rules = Rules(("10", ExemptionRule.On), ("50", ExemptionRule.Off));
        store.SaveCustomRules(company.Id, rules);
        Assert.Equal(rules, store.CustomRules(company.Id));
        Assert.Equal(CustomRules.None, store.CustomRules(other.Id));

        store.SaveCustomRules(company.Id, rules.WithExemption("50", ExemptionRule.Default));
        Assert.Equal(Rules(("10", ExemptionRule.On)), store.CustomRules(company.Id));

        store.SaveCustomRulesToAll(Rules(("57", ExemptionRule.Off)));
        Assert.Equal(Rules(("57", ExemptionRule.Off)), store.CustomRules(company.Id));
        Assert.Equal(Rules(("57", ExemptionRule.Off)), store.CustomRules(other.Id));

        store.SaveCustomRules(other.Id, CustomRules.None);
        Assert.Equal(CustomRules.None, store.CustomRules(other.Id));
        Assert.Equal(1L, store.ScalarRaw<long>("SELECT COUNT(*) FROM custom_rules")); // no row = no custom rule

        store.SaveCustomRulesToAll(CustomRules.None);
        Assert.Equal(0L, store.ScalarRaw<long>("SELECT COUNT(*) FROM custom_rules"));

        Assert.Throws<KeyNotFoundException>(() => store.SaveCustomRules(Guid.NewGuid(), rules));
        store.ExecuteRaw($"INSERT INTO custom_rules (company_id, rules_json, changed_at) VALUES ('{company.Id:N}', 'not json', '2026-12-03T00:00:00.000Z')");
        Assert.Equal(CustomRules.None, store.CustomRules(company.Id)); // a text written by hand that is no rules': the law's rule
    }

    [Fact]
    public void A_v16_store_upgrades_to_v17_with_no_custom_rule_for_any_company()
    {
        var path = Path.Combine(Path.GetTempPath(), $"satellestsd-{Guid.NewGuid():N}.db");
        try
        {
            Guid companyId;
            using (var v16 = SqliteStore.OpenAtVersion(path, 16))
            {
                companyId = v16.AddCompany("10235688", "Näidis OÜ").Id;
                Assert.Equal(CustomRules.None, v16.CustomRules(companyId)); // read as none where the table is not there yet
                Assert.Equal(0L, v16.ScalarRaw<long>("SELECT COUNT(*) FROM sqlite_master WHERE name = 'custom_rules'"));
            }

            using var v17 = SqliteStore.Open(path);
            Assert.Equal((long)SqliteStore.SchemaVersion, v17.ScalarRaw<long>("SELECT MAX(version) FROM schema_version"));
            Assert.True(SqliteStore.SchemaVersion >= 17);
            Assert.Equal(CustomRules.None, v17.CustomRules(companyId));
            v17.SaveCustomRules(companyId, Rules(("10", ExemptionRule.On)));
            Assert.Equal(Rules(("10", ExemptionRule.On)), v17.CustomRules(companyId));
        }
        finally
        {
            File.Delete(path);
            File.Delete(SqliteStore.BackupPathFor(path));
        }
    }

    // ---------------------------------------------------------------- the review and the build

    /// <summary>The fixture's month searched, Mari's card saved with the facts given (outside the II pillar, no minimum).</summary>
    private static (SqliteStore Store, Company Company, Period Period, Person Mari) Month(bool exemption)
    {
        var (store, company, period, _) = ReviewFixtures.Setup();
        new MatchRunner(store).Run(period.Id);
        var workspace = new ReviewWorkspace(store, Rates);
        var mari = workspace.Load(period.Id).Persons[0].Person!;
        workspace.SavePerson(mari with { FundedPensionMember = false, SocialTaxMinimumApplies = false, BasicExemptionApplied = exemption, BasicExemptionMonthly = null }, confirmResidency: true);
        return (store, company, period, store.Persons(company.Id).Single(p => p.Id == mari.Id));
    }

    [Fact]
    public void The_build_computes_with_the_companys_rules_and_the_line_keeps_them_with_its_facts()
    {
        var (store, company, period, mari) = Month(exemption: false);
        using (store)
        {
            var declarer = new PeriodDeclarer(store, Rates);
            var without = declarer.Build(period.Id);
            Assert.Equal(CustomRules.None, without.CustomRules);
            var plain = declarer.Lines(period.Id).Single(l => l.Payment.PersonId == mari.Id).Payment;
            Assert.Equal(ExemptionKind.None, plain.Result!.ExemptionKind);
            Assert.Null(plain.Facts!.CustomRules); // no custom rule: the snapshot as before them
            Assert.True(declarer.DraftsCurrent(period.Id));

            // the rules reach the month at its next build: until then the drafts are not what a build would make
            var rules = Rules(("10", ExemptionRule.On));
            store.SaveCustomRules(company.Id, rules);
            Assert.False(declarer.DraftsCurrent(period.Id));
            var report = declarer.Build(period.Id);
            Assert.Equal(rules, report.CustomRules);
            var line = declarer.Lines(period.Id).Single(l => l.Payment.PersonId == mari.Id).Payment;
            Assert.Equal(ExemptionKind.Mvt610, line.Result!.ExemptionKind);
            Assert.True(line.Result.ExemptionUsed > 0m);
            Assert.Equal(Rates.BasicExemptionMonth, Assert.Single(report.Persons, p => p.PersonId == mari.Id).ExemptionOffered);
            Assert.Equal(rules, line.Facts!.CustomRules); // read back from the store's snapshot
            Assert.False(line.Facts.BasicExemptionApplied); // the card stays as it is
            Assert.DoesNotContain(report.Notes, n => n.Code == PeriodDeclarer.CustomRuleIgnored);

            // off over the card's tick
            store.SaveCustomRules(company.Id, Rules(("10", ExemptionRule.Off)));
            var ws = new ReviewWorkspace(store, Rates);
            ws.SavePerson(store.Persons(company.Id).Single(p => p.Id == mari.Id) with { BasicExemptionApplied = true });
            declarer.Build(period.Id);
            var off = declarer.Lines(period.Id).Single(l => l.Payment.PersonId == mari.Id).Payment;
            Assert.Equal((ExemptionKind.None, 0m), (off.Result!.ExemptionKind, off.Result.ExemptionUsed));
            Assert.True(off.Facts!.BasicExemptionApplied);
        }
    }

    [Fact]
    public void An_on_saved_on_a_type_that_cannot_have_it_is_said_once_by_the_build_and_ignored()
    {
        var (store, company, period, mari) = Month(exemption: false);
        using (store)
        {
            store.SaveCustomRules(company.Id, Rules(("37", ExemptionRule.On), ("999", ExemptionRule.On)));
            var report = new PeriodDeclarer(store, Rates).Build(period.Id);

            var note = Assert.Single(report.Notes, n => n.Code == PeriodDeclarer.CustomRuleIgnored);
            Assert.Equal(["37", "999"], note.Items);
            Assert.StartsWith(PeriodDeclarer.CustomRuleIgnored + ":", note.Text, StringComparison.Ordinal);
            var line = new PeriodDeclarer(store, Rates).Lines(period.Id).Single(l => l.Payment.PersonId == mari.Id).Payment;
            Assert.Equal(ExemptionKind.None, line.Result!.ExemptionKind);
            Assert.DoesNotContain(report.Persons.SelectMany(p => p.Notes), n => n.Code == PeriodDeclarer.CustomRuleIgnored);
        }
    }

    [Fact]
    public void The_review_loads_the_companys_rules_and_checks_the_payments_by_them()
    {
        var (store, company, period, _) = Month(exemption: false);
        using (store)
        {
            var workspace = new ReviewWorkspace(store, Rates);
            Assert.Equal(CustomRules.None, workspace.Load(period.Id).CustomRules);
            var rules = Rules(("10", ExemptionRule.On));
            store.SaveCustomRules(company.Id, rules);
            Assert.Equal(rules, workspace.Load(period.Id).CustomRules);
        }

        // a non-resident from outside the EEA, no tick on the card, the salary's type on by the rule: refused in the review
        var scenario = new SimScenario(2026, 10,
            new SimPerson("Mari", "Maasikas", ReviewFixtures.MariCode, Residency.NonResident, ResidenceCountry: "US", FundedPensionMember: null, PensionRate: null, BasicExemptionApplied: false, SocialTaxMinimumApplies: false),
            SimRegister.Listed, [new SimEmployment("1", new DateOnly(2024, 2, 15))], [new SimRow(new DateOnly(2026, 10, 5), "Mari Maasikas", 905.92m, "palk")]);
        var refused = Simulator.Run(scenario, customRules: Rules(("120", ExemptionRule.On)));
        var blocker = Assert.Single(Assert.Single(refused.Review!.Payments).Blockers);
        Assert.Equal((PaymentChecks.ExemptionNotEea, PaymentChecks.ExemptionByCustomRule), (blocker.Code, blocker.Args![1]));
        Assert.Empty(Assert.Single(Simulator.Run(scenario).Review!.Payments).Blockers);
    }

    [Fact]
    public void A_line_added_by_hand_is_checked_by_the_companys_rules_as_a_row_is()
    {
        // the review's hand-line path has its own call to the checks: the rules must reach it too
        var (store, company, period, mari) = Month(exemption: false);
        using (store)
        {
            var workspace = new ReviewWorkspace(store, Rates);
            workspace.SavePerson(mari with { Residency = Residency.NonResident, ResidenceCountry = "US" }, confirmResidency: true);
            store.SaveCustomRules(company.Id, Rules(("120", ExemptionRule.On)));
            workspace.AddHandLine(period.Id, mari.Id, new DateOnly(2026, 10, 20), 1000m, "Mari Maasikas", "hüvitis", typeCode: "120", declare: true);

            var view = workspace.Load(period.Id);
            var hand = Assert.Single(view.Persons.SelectMany(p => p.Payments), p => p.IsByHand);
            var blocker = Assert.Single(hand.Blockers, b => b.Code == PaymentChecks.ExemptionNotEea);
            Assert.Equal(["US", PaymentChecks.ExemptionByCustomRule], blocker.Args);

            // the refused payment makes no line, so the „Maksuvaba“ column shows no allowance by the rule next to the refusal
            var person = Assert.Single(view.Persons, p => p.PersonId == mari.Id);
            Assert.Equal(ShownExemption.None, person.ExemptionShownFor(2026, Rates, view.CustomRules));
        }
    }

    // ---------------------------------------------------------------- the „Maksuvaba“ column

    private static ReviewPayment Paid(string type, bool declare = true, bool inPeriod = true) => new()
    {
        PeriodId = Guid.Empty, Source = "LHV", Payee = "x", VerdictText = "", TypeCode = type, Declare = declare, InPeriod = inPeriod,
    };

    private static ReviewPerson Shown(Person person, params ReviewPayment[] payments) => new()
    {
        Person = person, PersonId = person.Id, SalaryBySource = new Dictionary<string, decimal>(), Payments = payments, Problems = [],
    };

    [Fact]
    public void The_exemption_column_follows_the_rule_where_it_touches_the_months_types_and_says_when_it_changed_the_cards_word()
    {
        var ticked = Person.New(Guid.NewGuid(), "Mari", "Maasikas", null) with { BasicExemptionApplied = true };
        var own = ticked with { BasicExemptionMonthly = 300m };
        var unticked = ticked with { BasicExemptionApplied = false };
        ShownExemption Of(Person person, CustomRules? rules, params ReviewPayment[] payments) => Shown(person, payments).ExemptionShownFor(2026, Rates, rules);

        // no rule: the card's word, exactly as before
        Assert.Equal(new ShownExemption(Rates.BasicExemptionMonth, false), Of(ticked, null, Paid("10")));
        Assert.Equal(new ShownExemption(300m, false), Of(own, CustomRules.None, Paid("10")));
        Assert.Equal(ShownExemption.None, Of(unticked, CustomRules.None, Paid("10")));
        Assert.Equal(ShownExemption.None, new ReviewPerson { SalaryBySource = new Dictionary<string, decimal>(), Payments = [], Problems = [], IsUnmatched = true }.ExemptionShownFor(2026, Rates, Rules(("10", ExemptionRule.On))));

        // a rule on a type the month does not pay: the card's word stands
        Assert.Equal(new ShownExemption(Rates.BasicExemptionMonth, false), Of(ticked, Rules(("50", ExemptionRule.Off)), Paid("10")));
        Assert.Equal(ShownExemption.None, Of(unticked, Rules(("50", ExemptionRule.On)), Paid("10")));

        // „väljas“ on every type paid: nothing, though the card has the application — marked
        Assert.Equal(new ShownExemption(null, true), Of(ticked, Rules(("10", ExemptionRule.Off)), Paid("10")));
        // „väljas“ on one, another type still exempted by the card: the application's figure, nothing changed
        Assert.Equal(new ShownExemption(300m, false), Of(own, Rules(("10", ExemptionRule.Off)), Paid("10"), Paid("16")));
        // „sees“ without the application: the law's allowance (the pension age's in its year), never an own figure — marked
        Assert.Equal(new ShownExemption(Rates.BasicExemptionMonth, true), Of(unticked, Rules(("10", ExemptionRule.On)), Paid("10")));
        Assert.Equal(new ShownExemption(Rates.PensionAgeExemptionMonth, true), Of(unticked with { PensionAgeYear = 2026 }, Rules(("10", ExemptionRule.On)), Paid("10")));
        // „sees“ with the application: the application's own figure, as the month's pool takes it
        Assert.Equal(new ShownExemption(300m, false), Of(own, Rules(("10", ExemptionRule.On)), Paid("10")));

        // only the payments the build takes count: marked to declare, of the month, of a known type
        Assert.Equal(ShownExemption.None, Of(unticked, Rules(("10", ExemptionRule.On)), Paid("10", declare: false)));
        Assert.Equal(ShownExemption.None, Of(unticked, Rules(("10", ExemptionRule.On)), Paid("10", inPeriod: false)));
        Assert.Equal(ShownExemption.None, Of(unticked, Rules(("10", ExemptionRule.On)), Paid("999")));

        // nor a payment the build leaves out (refused or held): its type's rule gives nothing
        var refused = Paid("10");
        Undeclared[] leftOut = [new Undeclared(refused, Undeclared.Refused, [PaymentChecks.ExemptionNotEea], false)];
        ReviewPerson With(params ReviewPayment[] payments) => new()
        {
            Person = unticked, PersonId = unticked.Id, SalaryBySource = new Dictionary<string, decimal>(), Payments = payments, Problems = [], Undeclared = leftOut,
        };
        Assert.Equal(ShownExemption.None, With(refused).ExemptionShownFor(2026, Rates, Rules(("10", ExemptionRule.On))));
        // the same type paid again and declared still counts
        Assert.Equal(new ShownExemption(Rates.BasicExemptionMonth, true), With(refused, Paid("10")).ExemptionShownFor(2026, Rates, Rules(("10", ExemptionRule.On))));
    }

    // ---------------------------------------------------------------- the rules table, the simulation, the summary

    [Fact]
    public void The_rules_table_applies_the_companys_rules_to_the_case_and_marks_the_customised_types()
    {
        var rules = Rules(("10", ExemptionRule.On), ("50", ExemptionRule.Off), ("37", ExemptionRule.On));
        var unticked = RulesMatrix.Rows(new RuleCase(BasicExemptionApplied: false), rules).ToDictionary(r => r.Type.Code);
        var ticked = RulesMatrix.Rows(new RuleCase(), rules).ToDictionary(r => r.Type.Code);

        Assert.Equal((ExemptionKind.Mvt610, ExemptionRule.On, true), (unticked["10"].Flags.ExemptionKind, unticked["10"].Exemption, unticked["10"].Customised));
        Assert.Equal((ExemptionKind.None, ExemptionRule.Off, true), (ticked["50"].Flags.ExemptionKind, ticked["50"].Exemption, ticked["50"].Customised));
        Assert.Equal((ExemptionKind.Mvt610, false), (ticked["16"].Flags.ExemptionKind, ticked["16"].Customised));
        Assert.Equal((ExemptionRule.Default, false, true), (ticked["37"].Exemption, ticked["37"].Customised, ticked["37"].ExemptionRuleIgnored));

        // without rules, the table as before
        Assert.Equal(RulesMatrix.Rows(new RuleCase()).Select(r => r.Flags), RulesMatrix.Rows(new RuleCase(), CustomRules.None).Select(r => r.Flags));
        Assert.All(RulesMatrix.Rows(new RuleCase()), r => Assert.False(r.Customised));
    }

    [Fact]
    public void The_simulation_computes_the_example_with_the_rules_it_is_given_and_says_them()
    {
        var scenario = new SimScenario(2026, 10,
            new SimPerson("Mari", "Maasikas", ReviewFixtures.MariCode, FundedPensionMember: false, PensionRate: null, BasicExemptionApplied: false, SocialTaxMinimumApplies: false),
            SimRegister.Listed, [new SimEmployment("1", new DateOnly(2024, 2, 15))], [new SimRow(new DateOnly(2026, 10, 5), "Mari Maasikas", 905.92m, "palk")]);

        var plain = Simulator.Run(scenario);
        Assert.Equal(CustomRules.None, plain.CustomRules);
        Assert.Equal(ExemptionKind.None, Assert.Single(plain.Lines).Result!.ExemptionKind);

        var rules = Rules(("10", ExemptionRule.On));
        var custom = Simulator.Run(scenario, customRules: rules);
        Assert.Equal(rules, custom.CustomRules);
        var line = Assert.Single(custom.Lines);
        Assert.Equal(ExemptionKind.Mvt610, line.Result!.ExemptionKind);
        Assert.Equal(905.92m, line.NetPaid); // the same net paid, a smaller gross: less income tax withheld
        Assert.True(line.Result.Gross < Assert.Single(plain.Lines).Result!.Gross);
    }

    [Fact]
    public void A_summary_keeps_the_rules_in_force_at_its_run_and_one_kept_before_them_reads_with_none()
    {
        var inForce = Rules(("50", ExemptionRule.Off), ("57", ExemptionRule.Off), ("10", ExemptionRule.On)).InForce;
        var summary = new RunSummary(Guid.NewGuid(), "Näidis OÜ", "10235688", Guid.NewGuid(), 2026, 10, new DateTime(2026, 12, 3, 9, 0, 0, DateTimeKind.Utc), true, false, true, [], inForce);

        var back = RunSummary.FromJson(summary.ToJson());
        Assert.Equal(summary, back);
        Assert.Equal(inForce, back!.RulesInForce);
        Assert.Contains("\"Setting\":\"Off\"", summary.ToJson(), StringComparison.Ordinal); // by name, never by number
        Assert.DoesNotContain(nameof(RunSummary.RulesInForce), summary.ToJson(), StringComparison.Ordinal); // kept once
        Assert.NotEqual(summary, summary with { CustomRules = null });

        // a summary kept before custom rules: no rules, no line
        var old = summary with { CustomRules = null };
        var oldJson = old.ToJson().Replace(",\"CustomRules\":null", "", StringComparison.Ordinal);
        Assert.DoesNotContain("CustomRules", oldJson, StringComparison.Ordinal);
        var read = RunSummary.FromJson(oldJson);
        Assert.NotNull(read);
        Assert.Empty(read!.RulesInForce);
    }
}
