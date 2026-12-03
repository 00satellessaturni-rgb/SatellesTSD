using SatellesTSD.Core.Matching;
using SatellesTSD.Core.Store;
using SatellesTSD.Core.Tax;

namespace SatellesTSD.Core.Review;

/// <summary>One payment as the review grid shows it: a row of the run with the run's defaults and the accountant's
/// overlay on top, or a line added by hand. The "Default…" members say what the review assumes; the plain members
/// what stands after the accountant's word. Plain classes, not records: grid rows are never compared.</summary>
public sealed class ReviewPayment
{
    public required Guid PeriodId { get; init; }

    /// <summary>The stored statement row; null for a line added by hand.</summary>
    public Guid? RowId { get; init; }

    /// <summary>The stored decision (overlay or hand line) when there is one.</summary>
    public Guid? LineId { get; init; }

    public bool IsByHand { get; init; }

    public required string Source { get; init; }

    public int? RowNo { get; init; }

    public DateOnly? Date { get; init; }

    public string? DateText { get; init; }

    public required string Payee { get; init; }

    public string? Description { get; init; }

    /// <summary>The amount as the sums take it: its absolute value, 0 when unreadable.</summary>
    public decimal Amount { get; init; }

    /// <summary>The text the statement had where no amount was read from it (shown in its place; empty when the
    /// statement had none); null when the amount was read.</summary>
    public string? AmountText { get; init; }

    /// <summary>Money out (Debit) or in (Credit) as the statement said it — by its D/C column, or by the amount's sign
    /// where the bank writes no such column; Unknown when the statement says neither, and for a line added by hand.</summary>
    public Import.Direction Direction { get; init; } = Import.Direction.Unknown;

    /// <summary>The statement never says the direction; it is the layout's assumption (<see cref="Import.StatementLayout.DirectionIsAssumed"/>).</summary>
    public bool DirectionAssumed { get; init; }

    /// <summary>The currency the statement gave the amount in; null when it gave none, and for a line added by hand.</summary>
    public string? Currency { get; init; }

    /// <summary>The amount was read and the row is not shared between two persons: it counts.</summary>
    public bool AmountOk { get; init; }

    /// <summary>The register person the run found the row for (their key); null for a row nobody matched.</summary>
    public string? RunPersonKey { get; init; }

    public Guid? DefaultPersonId { get; init; }

    public Guid? PersonId { get; init; }

    /// <summary>The run's "Kontroll/Kategooria" text, verbatim.</summary>
    public required string VerdictText { get; init; }

    /// <summary>The run's "Otsing*" masks.</summary>
    public string Masks { get; init; } = "";

    /// <summary>The categories the run found in the row at once (its verdict "viga: kategooria tuvastamine"), in the
    /// catalog's order; empty for any other verdict and for a line added by hand. The run's finding: it stays when the
    /// accountant has since picked one.</summary>
    public IReadOnlyList<string> ConflictingCategories { get; init; } = [];

    public string? DefaultCategory { get; init; }

    public string? Category { get; init; }

    public string? DefaultTypeCode { get; init; }

    public string? TypeCode { get; init; }

    /// <summary>The TÖR types in force on the payment's day when it is a salary and they declare under different codes
    /// (decision 209): the type was picked by the Seaded rule, or is asked (TWO_CONTRACTS); empty otherwise.</summary>
    public IReadOnlyList<string> ContractTypes { get; init; } = [];

    public bool DefaultDeclare { get; init; }

    public bool Declare { get; init; }

    /// <summary>A hand line of the same amount stands, or would stand but for the accountant's word, for the payee this
    /// month: whether the row is declared by default turns on the word being stored, so the word is kept as given (the
    /// fifth audit, item 11).</summary>
    public bool HandLineTwin { get; init; }

    /// <summary>The row (this share of it, a part too) is one a hand line of the same amount already declares for the payee
    /// this month, so it is not declared by default: the reason the Deklareerimata list gives for it (decision 257).</summary>
    public bool DeclaredByHandLine { get; init; }

    public bool InPeriod { get; init; }

    /// <summary>The run's own Counted flag (a Matched verdict, a readable amount, not shared).</summary>
    public bool Counted { get; init; }

    public IReadOnlyList<string> Flags { get; init; } = [];

    /// <summary>The run found the row for more than one person (SHARED_ROW): the row is shown once, nobody's until the
    /// accountant names one of these.</summary>
    public bool IsShared { get; init; }

    /// <summary>The persons the run found the row for, when it is shared.</summary>
    public IReadOnlyList<string> Candidates { get; init; } = [];

    /// <summary>What would be refused if the payment were declared as it stands; empty when nothing, or when it is not declared.</summary>
    public IReadOnlyList<Refusal> Checks { get; init; } = [];

    /// <summary>What would be refused if the payment were declared, whether it is declared or not: why a payment the
    /// review leaves undeclared by default stays out (no type, another currency, an unreadable amount).</summary>
    public IReadOnlyList<Refusal> Blockers { get; init; } = [];

    /// <summary>Why the payment is refused as OUTSIDE_TOR (a "TÖR-väline palgad" payment of no type to a person outside the
    /// month's register), null when it is not: the window words its tip by it.</summary>
    public OutsideTorReason? OutsideTor { get; init; }

    /// <summary>The declared payment's notices (<see cref="ReviewChecks.NoticesOf"/>: TYPE_TAXES_DIFFER, PAY_ON_FREE_WORK):
    /// shown only, they refuse nothing and change no figure; never part of <see cref="Checks"/>, <see cref="Blockers"/> or <see cref="Flags"/>.</summary>
    public IReadOnlyList<string> Notices { get; init; } = [];

    public string? Note { get; init; }

    public bool HasOverride { get; init; }

    /// <summary>The payment's place among the parts of its row (decision 150): 0 for a row not split, 1 for the row's own
    /// share of a split row (what the parts leave), 2 and on for the parts split off, in the order they were made; 0 for
    /// a line added by hand. A part's <see cref="LineId"/> is its own line, the identity it is edited and declared by.</summary>
    public int Part { get; init; }

    /// <summary>The statement's amount of the whole row, as the sums take it, whatever its parts; null for a line added by hand.</summary>
    public decimal? RowAmount { get; init; }

    /// <summary>A part split off a row, not the row's own share.</summary>
    public bool IsPart => Part >= 2;

    /// <summary>The word that numbers the parts of a split row in its reference: "LHV pank *1757 [12] osa 2".</summary>
    public const string PartWord = "osa";

    /// <summary>The workbook's "Dokument" cell: "LHV pank *1757 [12]", and " osa N" after it for each part of a split row.</summary>
    public string Reference => IsByHand ? ReviewWorkspace.ByHandSource : Part > 0 ? $"{Source} [{RowNo}] {PartWord} {Part}" : $"{Source} [{RowNo}]";
}

/// <summary>One row of the persons grid: a register person with their store person, the Vahearuanne's numbers and
/// their payments; or a store person outside the register who has lines; or the pseudo-row of the rows nobody matched.</summary>
public sealed class ReviewPerson
{
    /// <summary>The register key (personal code, or the names) when the person is in the run's register.</summary>
    public string? Key { get; init; }

    public Guid? PersonId { get; init; }

    public Person? Person { get; init; }

    public MatchPerson? Register { get; init; }

    public bool IsUnmatched { get; init; }

    /// <summary>The net salary per source — the Vahearuanne's cells, from what stands after the accountant's word.</summary>
    public required IReadOnlyDictionary<string, decimal> SalaryBySource { get; init; }

    /// <summary>"PALK NETO KOKKU".</summary>
    public decimal SalaryTotal { get; init; }

    public required IReadOnlyList<ReviewPayment> Payments { get; init; }

    public required IReadOnlyList<MatchProblem> Problems { get; init; }

    /// <summary>The person's income of the month that will not be declared as the review stands, and why — for the
    /// persons grid, so a refusal is seen without opening the person's payments. On the rows nobody matched, only the
    /// payments ticked to be declared (no one would carry them).</summary>
    public IReadOnlyList<Undeclared> Undeclared { get; init; } = [];

    /// <summary>The income not declared, added up by one rule for the grid and the report (decision 100): a euro amount
    /// that was read and is no copy of another source's row; null when nothing goes undeclared.</summary>
    public decimal? UndeclaredSum => Undeclared.Count == 0 ? null : Review.Undeclared.SumOf(Undeclared);

    /// <summary>The register entry standing for the person (the one "Kande olek" shows) when it is paused (kande olek 3), else null.</summary>
    public Import.TorEntry? PausedEntry => Register?.Entry is { StateId: Import.TorStates.Paused } entry ? entry : null;

    public string LastName => Person?.LastName ?? Register?.Person.LastName ?? "";

    public string FirstName => Person?.FirstName ?? Register?.Person.FirstName ?? "";

    public string? PersonalCode => Person?.PersonalCode ?? Register?.Person.PersonalCode;

    /// <summary>The month's basic exemption as the persons grid's and the report's „Maksuvaba“ column show it. Without a
    /// custom rule touching the person's types, the card's word as ever: the application's figure, else nothing. Where the
    /// company's rule touches a type of the month's payments the build declares (marked, not refused or held), the column follows the rule as the month's
    /// pool does (<see cref="Tax.MonthAllocator"/>, decision 272): the allowance when any of those types gets the exemption
    /// (<see cref="Tax.CustomRules.ExemptionApplies"/>) — the application's figure with the tick, else the law's allowance —
    /// and nothing when none does. <see cref="ShownExemption.ByCustomRule"/> says the rule changed what the card alone
    /// would show, so the window and the report can mark it.</summary>
    public ShownExemption ExemptionShownFor(int year, Tax.TaxRates rates, Tax.CustomRules? rules)
    {
        ArgumentNullException.ThrowIfNull(rates);
        if (Person is not { } person)
        {
            return ShownExemption.None;
        }

        decimal? byCard = person.BasicExemptionApplied ? person.ExemptionMonthInForce(year, rates) : null;
        if (rules is null || rules.IsEmpty)
        {
            return new ShownExemption(byCard, false); // no custom rule: exactly as before them
        }

        // only the payments the build declares: a refused or held one makes no line, so a rule on its type gives nothing —
        // counting it would show a rule's allowance next to the very refusal that keeps it off (EXEMPTION_NOT_EEA)
        var leftOut = Undeclared.Select(u => u.Payment).ToHashSet(ReferenceEqualityComparer.Instance);
        var types = Payments
            .Where(p => p.Declare && p.InPeriod && p.TypeCode is not null && !leftOut.Contains(p))
            .Select(p => Tax.PaymentTypes.TryGet(p.TypeCode!, out var type) ? type : null)
            .OfType<Tax.PaymentType>()
            .Distinct()
            .ToList();
        if (!types.Any(t => rules.ExemptionFor(t) != Tax.ExemptionRule.Default))
        {
            return new ShownExemption(byCard, false); // the rules leave the person's types alone: the card's word stands
        }

        decimal? shown = !types.Any(t => rules.ExemptionApplies(t, person.BasicExemptionApplied)) ? null
            : person.BasicExemptionApplied ? byCard
            : person.LegalExemptionMonth(year, rates);
        return new ShownExemption(shown, shown != byCard);
    }
}

/// <summary>The month's basic exemption a person's „Maksuvaba“ column shows (<see cref="ReviewPerson.ExemptionShownFor"/>):
/// the monthly figure, or none; <see cref="ByCustomRule"/> when the company's custom rule, not the card alone, decided it.</summary>
public sealed record ShownExemption(decimal? Amount, bool ByCustomRule)
{
    public static ShownExemption None { get; } = new(null, false);
}

/// <summary>The non-residents of a month whose basic exemption's application is unticked: <see cref="Due"/> those it is
/// (or would be) ticked for, <see cref="OutsideEea"/> those left out for a country of tax residence outside the EEA on the
/// card (decision 144).</summary>
public sealed record ExemptionTicks(IReadOnlyList<Person> Due, IReadOnlyList<Person> OutsideEea);

/// <summary>An income payment of the month left out of the declaration: <see cref="Reason"/> says how (the person excluded
/// on the card, the payment refused when declared, unticked by the accountant, or not declared by default), <see
/// cref="Codes"/> the refusals behind it. <see cref="ByChoice"/>: no error — the accountant's own word, or a row in another currency, which is declared in euros on a
/// line added by hand (decision 87).</summary>
public sealed record Undeclared(ReviewPayment Payment, string Reason, IReadOnlyList<string> Codes, bool ByChoice)
{
    public const string Excluded = "EXCLUDED";
    public const string Refused = "REFUSED";
    public const string Unticked = "UNTICKED";
    public const string NotDeclared = "NOT_DECLARED";

    /// <summary>Under the totals per type: a payment without fault held back with its type by another one refused (decision 79).</summary>
    public const string Held = "HELD";

    public const string TypeHeld = "TYPE_HELD";

    /// <summary>The income not declared, added up by one rule for the grid, the report and the export (decision 100): a
    /// euro amount that was read, is no copy of another source's row and is no money in.</summary>
    public static decimal SumOf(IEnumerable<Undeclared> list) =>
        list.Where(u => u.Payment.AmountText is null && ReviewChecks.IsEuro(u.Payment.Currency) && !u.Payment.Flags.Contains(MatchProblem.DuplicateRow, StringComparer.Ordinal) && u.Payment.Direction != Import.Direction.Credit).Sum(u => u.Payment.Amount);
}

/// <summary>A period as the window shows it: the run (or none yet), the catalog the run was made with, the persons in
/// register order, the hand-added persons with lines after them, the rows nobody matched last.</summary>
public sealed class ReviewView
{
    public required Period Period { get; init; }

    public required Company Company { get; init; }

    public bool Editable => Period.State == PeriodState.Draft;

    public MatchResult? Run { get; init; }

    public StoredMatchRun? StoredRun { get; init; }

    /// <summary>Whether the period's files changed after the run: a statement sheet with a layout linked or unlinked since,
    /// or the register sheets not the one the run read. The lines would then miss what the run never saw — "Otsi maksed
    /// uuesti" (with one register sheet linked).</summary>
    public bool RunIsStale { get; init; }

    /// <summary>The catalog the run was made with (the category picker's list), else the one in force.</summary>
    public required MatchCatalog Catalog { get; init; }

    public required IReadOnlyList<ImportFile> Files { get; init; }

    /// <summary>The source names in the run's order, "by hand" last when hand lines exist — the Vahearuanne's columns.</summary>
    public required IReadOnlyList<string> Sources { get; init; }

    public required IReadOnlyList<ReviewPerson> Persons { get; init; }

    /// <summary>Every person of the company, for the pickers.</summary>
    public required IReadOnlyList<Person> StorePersons { get; init; }

    public required IReadOnlyList<MatchProblem> Problems { get; init; }

    /// <summary>The run's rows that are not payment rows (balances, fees, blank lines) and so are not shown.</summary>
    public int RowsLeftOut { get; init; }

    /// <summary>The company's custom rules the review checked the payments by, as the store held them at the load (none when
    /// none are saved); the run summary records <see cref="Tax.CustomRules.InForce"/> from them.</summary>
    public Tax.CustomRules CustomRules { get; init; } = Tax.CustomRules.None;

    /// <summary>The name of the company's group of custom rules at the load (<see cref="Store.RulesGroup"/>), null when it is
    /// in none: whatever names the rules in force names the group too.</summary>
    public string? CustomRulesGroup { get; init; }

    /// <summary>The payments marked to declare that the lines will not hold, as the review stands: the ticked payments the
    /// review refuses and, under the totals cut, those held with their type by a refused one. What the accountant chose is
    /// not counted (excluded, unticked, another currency, money in), nor what is not declared by default; the build's own
    /// holds stay in its log (decision 122). The export asks about them first (decision 239).</summary>
    public IReadOnlyList<Undeclared> MarkedButLeftOut =>
        Persons.SelectMany(p => p.Undeclared).Where(u => !u.ByChoice && u.Reason is Undeclared.Refused or Undeclared.Held).ToList();

    public ReviewPerson Unmatched => Persons.Last(p => p.IsUnmatched);
}
