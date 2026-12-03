using System.Globalization;
using SatellesTSD.Core.Declare;
using SatellesTSD.Core.Model;
using SatellesTSD.Core.Tax;

namespace SatellesTSD;

/// <summary>The upload checklist shown once a file is written: where it is, and what to do in e-MTA.</summary>
public sealed class ChecklistDialog : Form
{
    /// <summary>A refusal shown (Explorer could not be started). A message box by default; a window test sets it.</summary>
    internal Action<string>? Warning;

    public ChecklistDialog(ExportResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        Text = UiText.ChecklistTitle;
        Size = new Size(720, 420);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        var path = new TextBox { ReadOnly = true, Text = result.Path, Dock = DockStyle.Top, Margin = new Padding(8) };
        var summary = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 28, Padding = new Padding(8, 6, 8, 0), Text = $"{result.Lines} rida, uniqueID {result.Submission.UniqueId}" };
        var steps = new TextBox { ReadOnly = true, Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, Text = UiText.ChecklistSteps.Replace("\n", Environment.NewLine), BorderStyle = BorderStyle.None, BackColor = SystemColors.Control };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        var ok = new Button { Text = UiText.Ok, DialogResult = DialogResult.OK, AutoSize = true };
        var open = new Button { Text = UiText.OpenFolder, AutoSize = true };
        open.Click += (_, _) =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{result.Path}\"") { UseShellExecute = true });
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                if (Warning is { } take)
                {
                    take(e.Message);
                }
                else
                {
                    MessageBox.Show(this, e.Message, UiText.Problem, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        };
        buttons.Controls.AddRange([ok, open]);
        Controls.Add(steps);
        Controls.Add(summary);
        Controls.Add(path);
        Controls.Add(buttons);
        AcceptButton = ok;
    }
}

/// <summary>The reason a file changes a confirmed declaration (PARANDUSPOHJUS_1..4), the accountant's choice: one for
/// each section the file carries, of the reasons that fit that section (decision 154). A file of one section asks once.</summary>
public sealed class CorrectionReasonDialog : FieldDialog
{
    private readonly Dictionary<Section, ComboBox> _reasons = [];

    public CorrectionReasonDialog(IReadOnlyList<Section> sections) : base(UiText.CorrectionReasonTitle)
    {
        ArgumentNullException.ThrowIfNull(sections);
        Field("", new Label { Text = sections.Count > 1 ? UiText.CorrectionReasonPromptPerSection : UiText.CorrectionReasonPrompt, AutoSize = true, MaximumSize = new Size(320, 0) });
        foreach (var section in sections)
        {
            var box = Combo(PeriodSubmitter.ReasonsFor(section).Select(c => new Choice(c, UiText.ReasonText(c))));
            _reasons[section] = box;
            Field(sections.Count > 1 ? UiText.SectionShort(section) : UiText.CorrectionReasonTitle, box);
        }

        Buttons();
    }

    /// <summary>The reason picked for each section.</summary>
    public IReadOnlyDictionary<Section, string> Reasons => _reasons.ToDictionary(r => r.Key, r => ((Choice)r.Value.SelectedItem!).Value);

    internal IReadOnlyDictionary<Section, ComboBox> ReasonBoxes => _reasons;
}

/// <summary>The workbook's calculator on the new engine: one amount, net or gross, with the facts as toggles; the
/// month's minimum through the allocator with that one payment; nothing stored.</summary>
public sealed class CalculatorDialog : FieldDialog
{
    private const NumberStyles Plain = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;

    private readonly TaxRates _rates;
    private readonly TextBox _amount = new();
    private readonly ComboBox _direction = Combo([new Choice("net", UiText.AmountIsNet), new Choice("gross", UiText.AmountIsGross)]);
    private readonly ComboBox _residency = Combo([new Choice("R", UiText.Resident), new Choice("N", UiText.NonResident)]);
    private readonly ComboBox _type;
    private readonly CheckBox _exemptionApplied = new() { Text = UiText.ExemptionApplied, AutoSize = true, Checked = true };
    private readonly CheckBox _pensionAge = new() { Text = UiText.PensionAgeThisYearTick, AutoSize = true }; // MVT_650 (the fifth audit, item 13)
    private readonly CheckBox _pensionAgeReached = new() { Text = UiText.PensionAgeReachedTick, AutoSize = true }; // no TK (decision 208)
    private readonly TextBox _exemptionMonthly = new();
    private readonly ComboBox _member = Combo([new Choice("1", UiText.Yes), new Choice("0", UiText.No)]);
    private readonly ComboBox _rate = Combo([new Choice("0.02", "2 %"), new Choice("0.04", "4 %"), new Choice("0.06", "6 %")]);
    private readonly CheckBox _onPension = new() { Text = UiText.OnPension, AutoSize = true };
    private readonly CheckBox _minimum = new() { Text = UiText.SocialTaxMinimum, AutoSize = true, Checked = true };
    private readonly CheckBox _workAbility = new() { Text = UiText.ReducedWorkAbility, AutoSize = true };
    private readonly CheckBox _statePays = new() { Text = UiText.StatePaysSocialTax, AutoSize = true };
    private readonly TextBox _share = new() { Text = "1" };
    private readonly TextBox _output = new() { ReadOnly = true, Multiline = true, Height = 220, ScrollBars = ScrollBars.Vertical, Font = new Font(FontFamily.GenericMonospace, 9f) };
    private readonly ToolTip _tips = new();
    private readonly CustomRules _customRules;
    private readonly string? _customRulesGroup;
    private readonly Label _ruleNote = new() { AutoSize = true, MaximumSize = new Size(320, 0), ForeColor = SystemColors.GrayText };
    private bool _ownTick = true; // the application's tick as the accountant left it, given back on a type the rule leaves alone
    private bool _ruling; // the rule is setting the tick: not the accountant's own

    /// <param name="customRules">The custom rules of the company shown: the type chosen follows its own (on: the exemption
    /// applied, the tick set and shut; off: none, the tick cleared and shut; default: the tick as the accountant sets it).</param>
    /// <param name="customRulesGroup">The name of the company's group those rules are its by, named beside the tick; null = none.</param>
    public CalculatorDialog(TaxRates? rates = null, CustomRules? customRules = null, string? customRulesGroup = null) : base(UiText.CalculatorTitle)
    {
        _rates = rates ?? TaxRates.Year2026;
        _customRules = customRules ?? CustomRules.None;
        _customRulesGroup = customRulesGroup;
        _type = Combo(PaymentTypes.All.Select(t => new Choice(t.Code, $"{t.Code} {t.NameEt}")), "10");
        Field(UiText.Amount, _amount);
        Field("", _direction);
        Field(UiText.Residency, _residency);
        Field(UiText.PaymentType, _type);
        Field("", _exemptionApplied);
        Field("", _ruleNote);
        Field("", _pensionAge);
        Field("", _pensionAgeReached);
        Field(UiText.ExemptionMonthly, _exemptionMonthly);
        Field(UiText.PensionMemberLabel, _member);
        Field(UiText.PensionRate, _rate);
        Field("", _onPension);
        Field("", _minimum);
        Field("", _workAbility);
        Field("", _statePays);
        Field(UiText.MinimumShare, _share);
        var compute = new Button { Text = UiText.Compute, AutoSize = true };
        compute.Click += (_, _) => Compute();
        Field("", compute);
        Field("", _output);
        Buttons();
        AcceptButton = compute; // Enter computes; Esc and the buttons close
        // an age reached before the month is an age in the year too; no age in the year, none reached either
        _pensionAgeReached.CheckedChanged += (_, _) => { if (_pensionAgeReached.Checked) { _pensionAge.Checked = true; } };
        _pensionAge.CheckedChanged += (_, _) => { if (!_pensionAge.Checked) { _pensionAgeReached.Checked = false; } };
        // "Vanaduspensionil" ticked takes the minimum off, unticked gives it back (decision 237); the dialog fills nothing
        // and so does the work-ability status; its application opens only with it, as on the card
        _ = new PensionMinimumLink(_onPension, _minimum, () => false, _tips);
        _ = new WorkAbilityLink(_workAbility, _statePays, () => true);
        _tips.SetToolTip(_statePays, UiText.StatePaysSocialTaxNote);
        Disposed += (_, _) => _tips.Dispose();
        _residency.SelectedIndexChanged += (_, _) =>
        {
            // a type of the other residency cannot stand; a type that fits is left as chosen
            var residency = _residency.SelectedIndex == 1 ? Residency.NonResident : Residency.Resident;
            if (_type.SelectedItem is Choice current && PaymentTypes.TryGet(current.Value, out var type) && type!.Payee == residency)
            {
                return;
            }

            _type.SelectedIndex = Math.Max(0, Choice.IndexOf(_type.Items.Cast<Choice>(), residency == Residency.NonResident ? "120" : "10"));
        };
        _exemptionApplied.CheckedChanged += (_, _) => { if (!_ruling) { _ownTick = _exemptionApplied.Checked; } };
        _type.SelectedIndexChanged += (_, _) => FollowRule();
        FollowRule();
    }

    /// <summary>The setting of the company's custom rule for the type chosen (default with none).</summary>
    private ExemptionRule RuleOfType() =>
        _type.SelectedItem is Choice c && PaymentTypes.TryGet(c.Value, out var type) ? _customRules.ExemptionFor(type!) : ExemptionRule.Default;

    /// <summary>The application's tick and the own figure as the type's custom rule leaves them: set and shut for „on“ (the
    /// legal allowance applies, an own figure with it), cleared and shut for „off“ with the figure shut too (nothing of the
    /// exemption applies), the accountant's own tick back for a type the rule leaves alone.</summary>
    private void FollowRule()
    {
        var rule = RuleOfType();
        _ruling = true;
        try
        {
            _exemptionApplied.Checked = rule switch { ExemptionRule.On => true, ExemptionRule.Off => false, _ => _ownTick };
        }
        finally
        {
            _ruling = false;
        }

        _exemptionApplied.Enabled = rule == ExemptionRule.Default;
        _exemptionMonthly.Enabled = rule != ExemptionRule.Off;
        _ruleNote.Text = UiText.CalculatorRuleText(rule, _customRulesGroup);
        _ruleNote.Visible = rule != ExemptionRule.Default;
        _tips.SetToolTip(_exemptionApplied, rule == ExemptionRule.Default ? null : UiText.CalculatorRuleText(rule, _customRulesGroup));
    }

    // the window tests drive the dialog through these
    internal ComboBox TypeBox => _type;
    internal ComboBox ResidencyBox => _residency;
    internal string RuleNoteText => _ruleNote.Text;
    internal TextBox AmountBox => _amount;
    internal ComboBox DirectionBox => _direction;
    internal TextBox ExemptionBox => _exemptionMonthly;
    internal TextBox ShareBox => _share;
    internal CheckBox PensionAgeBox => _pensionAge;
    internal CheckBox PensionAgeReachedBox => _pensionAgeReached;
    internal CheckBox OnPensionBox => _onPension;
    internal CheckBox MinimumBox => _minimum;
    internal CheckBox WorkAbilityBox => _workAbility;
    internal CheckBox StatePaysBox => _statePays;
    internal ToolTip Tips => _tips;
    internal CheckBox ExemptionAppliedBox => _exemptionApplied;
    internal string OutputText => _output.Text;

    internal void ComputeNow() => Compute();

    private static bool TryNumber(string text, out decimal value) =>
        decimal.TryParse(text, Plain, CultureInfo.CurrentCulture, out value) || decimal.TryParse(text, Plain, CultureInfo.InvariantCulture, out value);

    /// <summary>What the dialog cannot use is said in Estonian before anything is computed; no figure is replaced
    /// silently, and the engine's English refusal of an exemption above the legal one is never reached (the fifth audit, item 13).</summary>
    private void Compute()
    {
        if (!TryNumber(_amount.Text, out var amount))
        {
            Complain(UiText.SimNotANumber(UiText.Amount, _amount.Text));
            return;
        }

        decimal? exemption = null;
        // the type's custom rule „off“: nothing of the exemption applies, so an own figure left in its shut box is not read
        if (RuleOfType() != ExemptionRule.Off && !string.IsNullOrWhiteSpace(_exemptionMonthly.Text))
        {
            if (!TryNumber(_exemptionMonthly.Text, out var e))
            {
                Complain(UiText.SimNotANumber(UiText.ExemptionMonthly, _exemptionMonthly.Text));
                return;
            }

            exemption = e;
        }

        // the engine's other refusals of an own figure, said here first: a figure without the application, and part of a cent
        if (exemption is not null && !_exemptionApplied.Checked)
        {
            Complain(UiText.CalculatorExemptionWithoutApplication);
            return;
        }

        if (exemption is { } cents && cents != Math.Round(cents, 2))
        {
            Complain(UiText.CalculatorExemptionSubCent(_exemptionMonthly.Text));
            return;
        }

        var legal = _pensionAge.Checked ? _rates.PensionAgeExemptionMonth : _rates.BasicExemptionMonth;
        if (exemption is { } own && (own < 0m || own > legal))
        {
            Complain(UiText.CalculatorExemptionOutOfRange(legal));
            return;
        }

        if (!TryNumber(_share.Text, out var share) || share <= 0m || share > 1m)
        {
            Complain(UiText.CalculatorShareInvalid(_share.Text));
            return;
        }

        var type = PaymentTypes.Get(((Choice)_type.SelectedItem!).Value);
        var facts = new PayeeTaxFacts(
            _residency.SelectedIndex == 1 ? Residency.NonResident : Residency.Resident,
            ResidenceCountry: _residency.SelectedIndex == 1 ? "XX" : null,
            FundedPensionMember: _member.SelectedIndex == 0,
            PensionRate: decimal.Parse(((Choice)_rate.SelectedItem!).Value, CultureInfo.InvariantCulture),
            OnOldAgeOrFlexiblePension: _onPension.Checked,
            PensionAgeThisYear: _pensionAge.Checked,
            BasicExemptionApplied: _exemptionApplied.Checked,
            BasicExemptionMonthly: exemption,
            SocialTaxMinimumApplies: _minimum.Checked,
            SocialTaxMinimumShare: share,
            PensionAgeReached: _pensionAgeReached.Checked,
            ReducedWorkAbility: _workAbility.Checked,
            StatePaysSocialTax: _workAbility.Checked && _statePays.Checked);
        // the company's rule reaches the engine through the application's tick, which FollowRule sets and shuts for the type:
        // one payment of one type, so „on“ is the tick with the legal allowance (or the own figure), „off“ no tick and no figure
        try
        {
            var allocator = new MonthAllocator(new TaxEngine(_rates));
            var today = DateOnly.FromDateTime(DateTime.Today);
            var allocation = allocator.Allocate([new MonthPayment("1", type, amount, _direction.SelectedIndex == 0, today)], facts);
            var r = allocation.Payments[0].Result;
            _output.Text = string.Join(Environment.NewLine,
            [
                $"{UiText.Gross,-28}{UiText.Money(r.Gross),14}",
                $"{UiText.Net,-28}{UiText.Money(r.Net),14}",
                $"{UiText.IncomeTax,-28}{UiText.Money(r.IncomeTax),14}",
                $"{UiText.ExemptionUsed,-28}{UiText.Money(r.ExemptionUsed),14}",
                $"{UiText.FundedPension,-28}{UiText.Money(r.FundedPension),14}",
                $"{UiText.UnemploymentEmployee,-28}{UiText.Money(r.UnemploymentEmployee),14}",
                $"{UiText.UnemploymentEmployer,-28}{UiText.Money(r.UnemploymentEmployer),14}",
                $"{UiText.SocialTax,-28}{UiText.Money(r.SocialTax),14}",
                $"{UiText.MinimumIncrease,-28}{UiText.Money(r.SocialTaxMinimumIncrease),14}",
                $"{UiText.WorkAbilityReduction,-28}{UiText.Money(r.WorkAbilityReduction),14}", // the base the SM above was not computed on
                $"{UiText.EmployerCost,-28}{UiText.Money(r.EmployerCost),14}",
            ]);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            _output.Text = UiText.Worded(e) ?? e.Message; // a coded refusal of the engine in Estonian, as the build says it
        }
    }
}
