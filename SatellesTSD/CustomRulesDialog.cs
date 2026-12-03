using SatellesTSD.Core.Model;
using SatellesTSD.Core.Store;
using SatellesTSD.Core.Tax;

namespace SatellesTSD;

/// <summary>The company's custom rules (Seaded › „Kohandatud reeglid…“): for now the basic exemption per payment type —
/// „Vaikimisi“ (the law's rule as the app applies it: MTA's matrix column V and the card's application), „Sees“ (applied for
/// every person, the card's tick or not) or „Väljas“ (never applied on the type). „Sees“ and „Väljas“ are offered only where
/// column V allows the exemption: MTA refuses MVT on the other types, so a rule there could change nothing. Kept per company
/// in the store; saved by default to every company of the store (the owner's answer: one office, one policy), unticked to
/// the company shown alone. A month's lines take the rules at its next build — nothing is rebuilt by a save, so a month past
/// Draft is never touched.</summary>
public sealed class CustomRulesDialog : Form
{
    private const string ColCode = "code";
    private const string ColName = "name";
    private const string ColMatrix = "matrix";
    private const string ColExemption = "exemption";

    private static readonly IReadOnlyList<Choice> AllChoices =
        [.. new[] { ExemptionRule.Default, ExemptionRule.On, ExemptionRule.Off }.Select(r => new Choice(r.ToString(), UiText.ExemptionRuleText(r)))];

    private static readonly IReadOnlyList<Choice> DefaultOnly = [new Choice(nameof(ExemptionRule.Default), UiText.ExemptionRuleText(ExemptionRule.Default))];

    private readonly IStore _store;
    private readonly Company _company;
    private readonly Action<string> _log;
    private readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false,
        RowHeadersVisible = false,
        SelectionMode = DataGridViewSelectionMode.CellSelect,
        EditMode = DataGridViewEditMode.EditOnEnter, // one click opens the list
        BackgroundColor = SystemColors.Window,
        ShowCellToolTips = true,
    };

    private readonly CheckBox _applyAll = new() { Text = UiText.CustomRulesApplyAll, AutoSize = true, Checked = true };
    private readonly Button _reset = new() { Text = UiText.CustomRulesReset, AutoSize = true };
    private readonly Button _save = new() { Text = UiText.Save, AutoSize = true };
    private readonly Button _cancel = new() { Text = UiText.CustomRulesCancel, AutoSize = true, DialogResult = DialogResult.Cancel };
    private readonly Label _nextBuild = new() { Text = UiText.CustomRulesNextBuild, Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 0, 6, 6) };

    public CustomRulesDialog(IStore store, Company company, Action<string> log)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _company = company ?? throw new ArgumentNullException(nameof(company));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        Text = UiText.CustomRulesTitle;
        Size = new Size(820, 620);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false; // a modal dialog with no taskbar button, minimized, would strand itself
        ShowInTaskbar = false;

        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = ColCode, HeaderText = UiText.RulesCode, Width = 56, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = ColName, HeaderText = UiText.RulesName, ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = ColMatrix, HeaderText = UiText.CustomRulesMatrix, Width = 140, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewComboBoxColumn
        {
            Name = ColExemption, HeaderText = UiText.CustomRulesExemption, Width = 130, FlatStyle = FlatStyle.Flat,
            DataSource = AllChoices.ToList(), ValueMember = nameof(Choice.Value), DisplayMember = nameof(Choice.Text),
        });
        _grid.DataError += (_, e) => { e.ThrowException = false; };

        var saved = _store.CustomRules(_company.Id);
        foreach (var type in PaymentTypes.All)
        {
            var index = _grid.Rows.Add(type.Code, type.NameEt, type.BasicExemptionAllowed ? UiText.MatrixYes : UiText.MatrixNo);
            var row = _grid.Rows[index];
            row.Tag = type;
            var cell = (DataGridViewComboBoxCell)row.Cells[ColExemption];
            if (!type.BasicExemptionAllowed)
            {
                // nothing a rule could change here: the default alone, shut; a setting saved by hand on it goes at the next save
                cell.DataSource = DefaultOnly.ToList();
                cell.ValueMember = nameof(Choice.Value);
                cell.DisplayMember = nameof(Choice.Text);
                cell.ReadOnly = true;
                cell.Style.ForeColor = SystemColors.GrayText;
                foreach (DataGridViewCell each in row.Cells)
                {
                    each.ToolTipText = UiText.CustomRulesNotAllowedTip;
                }
            }

            cell.Value = saved.ExemptionFor(type).ToString();
        }

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(6) };
        top.Controls.Add(new Label { Text = UiText.CustomRulesCompany(_company.Name, _company.RegistryCode), AutoSize = true, Font = new Font(Font, FontStyle.Bold) });
        var intro = new Label { Text = UiText.CustomRulesIntro, AutoSize = true, MaximumSize = new Size(780, 0), Padding = new Padding(0, 4, 0, 0) };
        top.Controls.Add(intro);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.AddRange([_cancel, _save, _reset, _applyAll]);
        _applyAll.Padding = new Padding(0, 5, 12, 0);
        Controls.Add(_grid);
        Controls.Add(_nextBuild);
        Controls.Add(top);
        Controls.Add(buttons);
        CancelButton = _cancel;
        _reset.Click += (_, _) => Reset();
        _save.Click += (_, _) => Save();
        Resize += (_, _) => intro.MaximumSize = new Size(Math.Max(200, ClientSize.Width - 24), 0);
    }

    internal DataGridView Grid => _grid;
    internal CheckBox ApplyAllBox => _applyAll;
    internal Button ResetButton => _reset;
    internal Button SaveButton => _save;
    internal Button CancelButtonControl => _cancel;
    internal string NextBuildText => _nextBuild.Text;

    /// <summary>A refusal shown. A message box by default.</summary>
    internal Action<string>? Warning;

    /// <summary>The setting picked for a type, by its code (the window tests pick through it as a click would).</summary>
    internal void Pick(string code, ExemptionRule rule)
    {
        var cell = Row(code).Cells[ColExemption];
        if (cell.ReadOnly)
        {
            throw new InvalidOperationException($"Type {code} takes no rule.");
        }

        cell.Value = rule.ToString();
    }

    /// <summary>The setting the grid shows for a type.</summary>
    internal ExemptionRule ShownRule(string code) => Enum.Parse<ExemptionRule>((string)Row(code).Cells[ColExemption].Value!);

    /// <summary>Whether a type's setting can be changed (column V allows the exemption).</summary>
    internal bool Choosable(string code) => !Row(code).Cells[ColExemption].ReadOnly;

    /// <summary>The rules as the grid now stands: only where column V allows a rule, only what differs from the default.</summary>
    internal CustomRules Picked()
    {
        _grid.EndEdit();
        var byType = new Dictionary<string, ExemptionRule>(StringComparer.Ordinal);
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.Tag is PaymentType { BasicExemptionAllowed: true } type && row.Cells[ColExemption].Value is string value
                && Enum.TryParse<ExemptionRule>(value, out var rule))
            {
                byType[type.Code] = rule;
            }
        }

        return new CustomRules(byType);
    }

    private DataGridViewRow Row(string code) => _grid.Rows.Cast<DataGridViewRow>().Single(r => ((PaymentType)r.Tag!).Code == code);

    /// <summary>Every type back to the default; nothing is saved until „Salvesta“.</summary>
    private void Reset()
    {
        _grid.EndEdit();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            row.Cells[ColExemption].Value = nameof(ExemptionRule.Default);
        }
    }

    private void Save()
    {
        var rules = Picked();
        try
        {
            string companies;
            if (_applyAll.Checked)
            {
                _store.SaveCustomRulesToAll(rules);
                companies = UiText.CustomRulesForAll(_store.Companies().Count);
            }
            else
            {
                _store.SaveCustomRules(_company.Id, rules);
                companies = UiText.CustomRulesForCompany(_company.Name);
            }

            _log(UiText.CustomRulesSaved(companies, rules.InForce));
        }
        catch (Exception e)
        {
            Tell(UiText.Worded(e) ?? e.Message);
            return; // the picks stay for a second try
        }

        DialogResult = DialogResult.OK;
    }

    private void Tell(string message)
    {
        if (Warning is { } take)
        {
            take(message);
            return;
        }

        MessageBox.Show(this, message, UiText.Problem, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}
