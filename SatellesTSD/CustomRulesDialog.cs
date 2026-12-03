using SatellesTSD.Core.Model;
using SatellesTSD.Core.Store;
using SatellesTSD.Core.Tax;

namespace SatellesTSD;

/// <summary>The custom rules' groups (Seaded › „Kohandatud reeglid…“): the rules are kept per group of companies, a company
/// is in one group at a time or in none (the law's rule alone). On the left the groups — the built-in one first, never
/// renamed or deleted — with Lisa / Nimeta ümber / Kustuta; on the right the picked group's rules (for now the basic
/// exemption per payment type: „Vaikimisi“, „Sees“, „Väljas“, the last two only where MTA's column V allows the exemption,
/// as no rule could change anything elsewhere) and the store's companies ticked where they are in it — a company in
/// another group shows that group's name beside it, and ticking it here moves it. Everything is a draft until „Salvesta“,
/// which writes it all in one transaction (one refusal undoes the whole save); „Loobu“ drops it. A month's lines take the
/// rules at its next build — nothing is rebuilt by a save, so a month past Draft is never touched.</summary>
public sealed class CustomRulesDialog : Form
{
    private const string ColCode = "code";
    private const string ColName = "name";
    private const string ColMatrix = "matrix";
    private const string ColExemption = "exemption";
    private const string ColIn = "in";
    private const string ColCompany = "company";
    private const string ColRegistry = "registry";
    private const string ColGroup = "group";

    private static readonly IReadOnlyList<Choice> AllChoices =
        [.. new[] { ExemptionRule.Default, ExemptionRule.On, ExemptionRule.Off }.Select(r => new Choice(r.ToString(), UiText.ExemptionRuleText(r)))];

    private static readonly IReadOnlyList<Choice> DefaultOnly = [new Choice(nameof(ExemptionRule.Default), UiText.ExemptionRuleText(ExemptionRule.Default))];

    private readonly IStore _store;
    private readonly Action<string> _log;
    private readonly IReadOnlyList<Company> _companies;
    private readonly List<GroupDraft> _groups;
    private readonly List<GroupDraft> _deleted = [];

    /// <summary>Each company's group as the dialog now has it (a draft's id; null = none), and as the store had it at opening.</summary>
    private readonly Dictionary<Guid, Guid?> _member = [];
    private readonly Dictionary<Guid, Guid?> _savedMember = [];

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

    private readonly DataGridView _members = new()
    {
        Dock = DockStyle.Fill,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false,
        RowHeadersVisible = false,
        SelectionMode = DataGridViewSelectionMode.CellSelect,
        BackgroundColor = SystemColors.Window,
    };

    private readonly ListBox _list = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly Button _add = new() { Text = UiText.RulesGroupAdd, AutoSize = true };
    private readonly Button _rename = new() { Text = UiText.RulesGroupRename, AutoSize = true };
    private readonly Button _delete = new() { Text = UiText.RulesGroupDelete, AutoSize = true };
    private readonly Label _rulesOf = new() { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(2, 4, 2, 4) };
    private readonly Button _reset = new() { Text = UiText.CustomRulesReset, AutoSize = true };
    private readonly Button _save = new() { Text = UiText.Save, AutoSize = true };
    private readonly Button _cancel = new() { Text = UiText.CustomRulesCancel, AutoSize = true, DialogResult = DialogResult.Cancel };
    private readonly Label _nextBuild = new() { Text = UiText.CustomRulesNextBuild, Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(2, 4, 2, 4) };
    private readonly SplitContainer _groupsSplit = new() { Name = "groupsSplit", Dock = DockStyle.Fill, Orientation = Orientation.Vertical, FixedPanel = FixedPanel.Panel1 };
    private readonly SplitContainer _membersSplit = new() { Name = "membersSplit", Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
    private readonly Label _companyLine = new() { AutoSize = true };
    private readonly Company _company;
    private GroupDraft _shown;
    private bool _filling;

    /// <param name="company">The company shown in the main window: its group is picked at opening (the built-in one when it
    /// is in none), and the line at the top says where it is now.</param>
    public CustomRulesDialog(IStore store, Company company, Action<string> log)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _company = company ?? throw new ArgumentNullException(nameof(company));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        Text = UiText.CustomRulesTitle;
        Size = new Size(1100, 720);
        MinimumSize = new Size(760, 520);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false; // a modal dialog with no taskbar button, minimized, would strand itself
        ShowInTaskbar = false;

        _groups = [.. _store.RulesGroups().Select(g => new GroupDraft(g.Id, g.Name, g.BuiltIn, false, g.Rules))];
        _companies = [.. _store.Companies().OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.RegistryCode, StringComparer.Ordinal)];
        var held = _store.CompanyRulesGroups();
        foreach (var each in _companies)
        {
            Guid? group = held.TryGetValue(each.Id, out var id) ? id : null;
            _member[each.Id] = group;
            _savedMember[each.Id] = group;
        }

        var own = _savedMember.GetValueOrDefault(company.Id) is { } ownId ? _groups.FirstOrDefault(g => g.Id == ownId) : null;
        _shown = own ?? _groups.FirstOrDefault(g => g.BuiltIn) ?? _groups.First();

        BuildRulesGrid();
        BuildMembersGrid();

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(6) };
        _companyLine.Font = new Font(Font, FontStyle.Bold);
        top.Controls.Add(_companyLine); // its text by FillList, after every change of the draft
        var groupsIntro = new Label { Text = UiText.CustomRulesGroupsIntro, AutoSize = true, MaximumSize = new Size(1060, 0), Padding = new Padding(0, 4, 0, 0) };
        var intro = new Label { Text = UiText.CustomRulesIntro, AutoSize = true, MaximumSize = new Size(1060, 0), Padding = new Padding(0, 4, 0, 0) };
        top.Controls.AddRange([groupsIntro, intro]);

        var groupButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = true };
        groupButtons.Controls.AddRange([_add, _rename, _delete]);
        var groupsBox = new GroupBox { Text = UiText.RulesGroupsTitle, Dock = DockStyle.Fill, Padding = new Padding(6) };
        groupsBox.Controls.Add(_list);
        groupsBox.Controls.Add(groupButtons);
        _groupsSplit.Panel1.Controls.Add(groupsBox);

        _membersSplit.Panel1.Controls.Add(_grid);
        _membersSplit.Panel1.Controls.Add(_rulesOf);
        _membersSplit.Panel1.Controls.Add(_nextBuild);
        _membersSplit.Panel2.Controls.Add(_members);
        _membersSplit.Panel2.Controls.Add(new Label { Text = UiText.RulesGroupCompanies, Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(2, 6, 2, 4) });
        _groupsSplit.Panel2.Controls.Add(_membersSplit);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.AddRange([_cancel, _save, _reset]);
        Controls.Add(_groupsSplit);
        Controls.Add(top);
        Controls.Add(buttons);
        CancelButton = _cancel;

        _list.SelectedIndexChanged += (_, _) =>
        {
            if (!_filling && _list.SelectedItem is GroupDraft picked && picked != _shown)
            {
                KeepPicks();
                ShowGroup(picked);
            }
        };
        _add.Click += (_, _) => AddGroup();
        _rename.Click += (_, _) => RenameGroup();
        _delete.Click += (_, _) => DeleteGroup();
        _reset.Click += (_, _) => Reset();
        _save.Click += (_, _) => Save();
        Resize += (_, _) =>
        {
            groupsIntro.MaximumSize = new Size(Math.Max(200, ClientSize.Width - 24), 0);
            intro.MaximumSize = new Size(Math.Max(200, ClientSize.Width - 24), 0);
        };
        Load += (_, _) =>
        {
            // laid out once shown: the list as wide as its names need, the rules over the companies; a kept splitter wins after
            _groupsSplit.SplitterDistance = Math.Clamp(280, 60, Math.Max(60, _groupsSplit.Width - 260));
            _membersSplit.SplitterDistance = Math.Clamp(_membersSplit.Height * 3 / 5, 60, Math.Max(60, _membersSplit.Height - 120));
        };

        FillList();
        ShowGroup(_shown);
    }

    internal DataGridView Grid => _grid;
    internal DataGridView MembersGrid => _members;
    internal ListBox GroupList => _list;
    internal Button AddButton => _add;
    internal Button RenameButton => _rename;
    internal Button DeleteButton => _delete;
    internal Button ResetButton => _reset;
    internal Button SaveButton => _save;
    internal Button CancelButtonControl => _cancel;
    internal string NextBuildText => _nextBuild.Text;
    internal string RulesOfText => _rulesOf.Text;

    /// <summary>The line at the top about the company shown.</summary>
    internal string CompanyLineText => _companyLine.Text;

    /// <summary>The group whose rules and companies are shown.</summary>
    internal string ShownGroup => _shown.Name;

    /// <summary>The groups' names as the list orders them.</summary>
    internal IReadOnlyList<string> GroupNames => [.. _list.Items.Cast<GroupDraft>().Select(g => g.Name)];

    /// <summary>A group's line in the list, by its name.</summary>
    internal string GroupListText(string name) => _list.Items.Cast<GroupDraft>().Single(g => g.Name == name).ToString();

    /// <summary>A refusal shown. A message box by default.</summary>
    internal Action<string>? Warning;

    /// <summary>Answers the name asked for a new or renamed group (the title, the name now) in place of the small dialog; null = cancelled.</summary>
    internal Func<string, string, string?>? AskingName;

    /// <summary>Answers the question before a group with companies is deleted, in place of the message box.</summary>
    internal Func<string, bool>? AskingDelete;

    /// <summary>Picks a group in the list by its name, as a click would.</summary>
    internal void PickGroup(string name) => _list.SelectedItem = _list.Items.Cast<GroupDraft>().Single(g => g.Name == name);

    /// <summary>Ticks or unticks a company (by its registry code) in the group shown, as a click would.</summary>
    internal void Tick(string registryCode, bool ticked)
    {
        _members.EndEdit();
        MemberRow(registryCode).Cells[ColIn].Value = ticked;
    }

    internal bool Ticked(string registryCode) => MemberRow(registryCode).Cells[ColIn].Value is true;

    /// <summary>The group the companies' list names beside a company now.</summary>
    internal string GroupCellText(string registryCode) => (string)MemberRow(registryCode).Cells[ColGroup].Value!;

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

    private void BuildRulesGrid()
    {
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = ColCode, HeaderText = UiText.RulesCode, Width = 56, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = ColName, HeaderText = UiText.RulesName, ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = ColMatrix, HeaderText = UiText.CustomRulesMatrix, Width = 140, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewComboBoxColumn
        {
            Name = ColExemption, HeaderText = UiText.CustomRulesExemption, Width = 130, FlatStyle = FlatStyle.Flat,
            DataSource = AllChoices.ToList(), ValueMember = nameof(Choice.Value), DisplayMember = nameof(Choice.Text),
        });
        _grid.DataError += (_, e) => { e.ThrowException = false; };
        foreach (var type in PaymentTypes.All)
        {
            var index = _grid.Rows.Add(type.Code, type.NameEt, type.BasicExemptionAllowed ? UiText.MatrixYes : UiText.MatrixNo);
            var row = _grid.Rows[index];
            row.Tag = type;
            if (!type.BasicExemptionAllowed)
            {
                // nothing a rule could change here: the default alone, shut; a setting saved by hand on it goes at the next save with its group shown
                var cell = (DataGridViewComboBoxCell)row.Cells[ColExemption];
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
        }
    }

    private void BuildMembersGrid()
    {
        _members.Columns.Add(new DataGridViewCheckBoxColumn { Name = ColIn, HeaderText = "", Width = 32 });
        _members.Columns.Add(new DataGridViewTextBoxColumn { Name = ColCompany, HeaderText = UiText.RulesGroupCompanyColumn, ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _members.Columns.Add(new DataGridViewTextBoxColumn { Name = ColRegistry, HeaderText = UiText.RulesGroupCodeColumn, ReadOnly = true, Width = 110 });
        _members.Columns.Add(new DataGridViewTextBoxColumn { Name = ColGroup, HeaderText = UiText.RulesGroupNowColumn, ReadOnly = true, Width = 220 });
        foreach (var company in _companies)
        {
            var index = _members.Rows.Add(false, company.Name, company.RegistryCode, "");
            _members.Rows[index].Tag = company;
        }

        // a click on the box takes at once, not when the cell is left
        _members.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_members.IsCurrentCellDirty)
            {
                _members.CommitEdit(DataGridViewDataErrorContexts.Commit);
            }
        };
        _members.CellValueChanged += (_, e) =>
        {
            if (_filling || e.RowIndex < 0 || _members.Columns[e.ColumnIndex].Name != ColIn)
            {
                return;
            }

            var row = _members.Rows[e.RowIndex];
            var company = (Company)row.Tag!;
            if (row.Cells[ColIn].Value is true)
            {
                _member[company.Id] = _shown.Id; // one group at a time: out of the one it was in
            }
            else if (_member[company.Id] == _shown.Id)
            {
                _member[company.Id] = null; // unticked: in no group, the law's rule
            }

            _filling = true;
            try
            {
                row.Cells[ColGroup].Value = GroupText(_member[company.Id]);
            }
            finally
            {
                _filling = false;
            }

            FillList(); // the counts beside the groups' names
        };
    }

    private DataGridViewRow Row(string code) => _grid.Rows.Cast<DataGridViewRow>().Single(r => ((PaymentType)r.Tag!).Code == code);

    private DataGridViewRow MemberRow(string registryCode) => _members.Rows.Cast<DataGridViewRow>().Single(r => ((Company)r.Tag!).RegistryCode == registryCode);

    private string GroupText(Guid? groupId) => groupId is { } id && _groups.FirstOrDefault(g => g.Id == id) is { } group ? group.Name : UiText.RulesGroupNoGroup;

    private int Count(GroupDraft group) => _member.Values.Count(id => id == group.Id);

    /// <summary>The list again: the built-in group first, then the others by name, as the store orders them; the group shown stays picked.</summary>
    private void FillList()
    {
        _filling = true;
        try
        {
            _groups.Sort((a, b) => a.BuiltIn != b.BuiltIn ? (a.BuiltIn ? -1 : 1) : StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
            foreach (var group in _groups)
            {
                group.Companies = Count(group);
            }

            _list.BeginUpdate();
            _list.Items.Clear();
            _list.Items.AddRange([.. _groups]);
            _list.SelectedItem = _shown;
            _list.EndUpdate();

            // the company shown, where the draft now has it: a tick, a rename or a delete beside it never leaves the line
            // saying otherwise than the list below it
            var own = _member.GetValueOrDefault(_company.Id) is { } ownId ? _groups.FirstOrDefault(g => g.Id == ownId) : null;
            _companyLine.Text = UiText.CustomRulesCompany(_company.Name, _company.RegistryCode, own?.Name);
        }
        finally
        {
            _filling = false;
        }
    }

    /// <summary>The grid's picks kept on the group shown before another is shown (or the whole is saved). A group only looked
    /// at keeps its rules as they were: the grid cannot show a setting saved by hand on a type that takes none, so its picks
    /// would drop it, and the save would write the group and log it as saved for a look. At „Salvesta“ the group shown takes
    /// the picks as they stand — the save the build's CUSTOM_RULE_IGNORED note asks for, which takes such a setting away.</summary>
    private void KeepPicks(bool saving = false)
    {
        var picked = Picked();
        if (saving || !picked.InForce.SequenceEqual(_shown.Rules.InForce))
        {
            _shown.Rules = picked;
        }
    }

    private void ShowGroup(GroupDraft group)
    {
        _shown = group;
        _filling = true;
        try
        {
            _rulesOf.Text = UiText.RulesGroupRulesOf(group.Name);
            foreach (DataGridViewRow row in _grid.Rows)
            {
                row.Cells[ColExemption].Value = group.Rules.ExemptionFor((PaymentType)row.Tag!).ToString();
            }

            foreach (DataGridViewRow row in _members.Rows)
            {
                var company = (Company)row.Tag!;
                row.Cells[ColIn].Value = _member[company.Id] == group.Id;
                row.Cells[ColGroup].Value = GroupText(_member[company.Id]);
            }

            // the built-in group is a group like the others, but always there: never renamed, never deleted
            _rename.Enabled = !group.BuiltIn;
            _delete.Enabled = !group.BuiltIn;
            _list.SelectedItem = group;
        }
        finally
        {
            _filling = false;
        }
    }

    /// <summary>What is wrong with a name for a group, worded as the store's refusal of it would be; null for none.</summary>
    private string? NameProblem(string? name, GroupDraft? self)
    {
        if (RulesGroup.CleanName(name) is not { } clean)
        {
            return UiText.Worded(new RulesGroupException(RulesGroupException.NameEmpty, "RULES_GROUP_NAME_EMPTY: blank"));
        }

        return _groups.FirstOrDefault(g => g != self && RulesGroup.SameName(g.Name, clean)) is { } other
            ? UiText.Worded(new RulesGroupException(RulesGroupException.NameTaken, "RULES_GROUP_NAME_TAKEN: taken") { Subject = other.Name })
            : null;
    }

    private string? AskName(string title, string current)
    {
        if (AskingName is { } take)
        {
            return take(title, current);
        }

        using var dialog = new RulesGroupNameDialog(title, current);
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.GroupName : null;
    }

    private void AddGroup()
    {
        var name = AskName(UiText.RulesGroupNewTitle, "");
        if (name is null)
        {
            return;
        }

        if (NameProblem(name, null) is { } problem)
        {
            Tell(problem);
            return;
        }

        KeepPicks();
        var group = new GroupDraft(Guid.NewGuid(), RulesGroup.CleanName(name)!, false, true, CustomRules.None);
        _groups.Add(group);
        ShowGroup(group);
        FillList();
    }

    private void RenameGroup()
    {
        if (_shown.BuiltIn)
        {
            Tell(UiText.Worded(new RulesGroupException(RulesGroupException.BuiltIn, "RULES_GROUP_BUILT_IN: rename") { Subject = _shown.Name, Variant = RulesGroupException.RenameVariant })!);
            return;
        }

        var name = AskName(UiText.RulesGroupRenameTitle, _shown.Name);
        if (name is null)
        {
            return;
        }

        if (NameProblem(name, _shown) is { } problem)
        {
            Tell(problem);
            return;
        }

        _shown.Name = RulesGroup.CleanName(name)!;
        _rulesOf.Text = UiText.RulesGroupRulesOf(_shown.Name);
        foreach (DataGridViewRow row in _members.Rows)
        {
            row.Cells[ColGroup].Value = GroupText(_member[((Company)row.Tag!).Id]); // the new name beside its companies
        }

        FillList();
    }

    /// <summary>A group with companies is deleted after a question naming how many (they go to no group, the law's rule); an
    /// empty one at once — nothing is written before „Salvesta“, and „Loobu“ brings it back.</summary>
    private void DeleteGroup()
    {
        if (_shown.BuiltIn)
        {
            Tell(UiText.Worded(new RulesGroupException(RulesGroupException.BuiltIn, "RULES_GROUP_BUILT_IN: delete") { Subject = _shown.Name, Variant = RulesGroupException.DeleteVariant })!);
            return;
        }

        var count = Count(_shown);
        if (count > 0 && !(AskingDelete ?? AskDelete)(UiText.RulesGroupDeleteQuestion(_shown.Name, count)))
        {
            return;
        }

        var gone = _shown;
        foreach (var company in _member.Where(m => m.Value == gone.Id).Select(m => m.Key).ToList())
        {
            _member[company] = null;
        }

        _groups.Remove(gone);
        if (!gone.IsNew)
        {
            _deleted.Add(gone);
        }

        ShowGroup(_groups.FirstOrDefault(g => g.BuiltIn) ?? _groups.First());
        FillList();
    }

    private bool AskDelete(string question) =>
        MessageBox.Show(this, question, UiText.CustomRulesTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

    /// <summary>Every type of the group shown back to the default; nothing is saved until „Salvesta“.</summary>
    private void Reset()
    {
        _grid.EndEdit();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            row.Cells[ColExemption].Value = nameof(ExemptionRule.Default);
        }
    }

    /// <summary>Every change of the dialog in one transaction: the groups deleted (their companies to none), renamed, added,
    /// their rules, then the companies moved. A refusal undoes all of it, and the dialog stays open with the picks.</summary>
    private void Save()
    {
        KeepPicks(saving: true);
        var added = new Dictionary<Guid, Guid>();
        Guid Real(Guid id) => added.TryGetValue(id, out var real) ? real : id;
        try
        {
            _store.InTransaction(() =>
            {
                added.Clear(); // a retry after a refusal starts again: the refused transaction added nothing
                foreach (var gone in _deleted)
                {
                    _store.DeleteRulesGroup(gone.Id);
                }

                // renamed through a name of its own first, so two groups may swap their names in one save
                var renamed = _groups.Where(g => !g.IsNew && !g.BuiltIn && g.Name != g.SavedName).ToList();
                foreach (var group in renamed)
                {
                    _store.RenameRulesGroup(group.Id, group.Id.ToString("N"));
                }

                foreach (var group in renamed)
                {
                    _store.RenameRulesGroup(group.Id, group.Name);
                }

                foreach (var group in _groups.Where(g => g.IsNew))
                {
                    added[group.Id] = _store.AddRulesGroup(group.Name).Id;
                }

                foreach (var group in _groups.Where(g => g.IsNew ? !g.Rules.IsEmpty : g.Rules != g.SavedRules))
                {
                    _store.SaveRulesGroupRules(Real(group.Id), group.Rules);
                }

                foreach (var company in _companies.Where(c => _member[c.Id] != _savedMember[c.Id]))
                {
                    _store.SetCompanyRulesGroup(company.Id, _member[company.Id] is { } id ? Real(id) : null);
                }
            });
        }
        catch (RulesGroupException gone) when (gone.Code == RulesGroupException.Gone && gone.Subject is null)
        {
            // deleted meanwhile elsewhere: named as this dialog knows it (the store knows only its id)
            var name = _groups.Concat(_deleted).FirstOrDefault(g => g.Id == gone.GroupId)?.SavedName;
            Tell(UiText.Worded(new RulesGroupException(gone.Code, gone.Message) { Subject = name, GroupId = gone.GroupId })!);
            return;
        }
        catch (Exception e)
        {
            Tell(UiText.Worded(e) ?? e.Message);
            return; // the picks stay for a second try
        }

        foreach (var line in Said())
        {
            _log(line);
        }

        DialogResult = DialogResult.OK;
    }

    /// <summary>The log's lines of a save: each group deleted, each group whose name, rules or companies changed, and each
    /// company that left every group without its group being deleted.</summary>
    private List<string> Said()
    {
        var said = new List<string>();
        foreach (var gone in _deleted)
        {
            // only the companies it leaves in no group: one ticked into another group before or after the delete is said by that group's line
            said.Add(UiText.RulesGroupDeleted(gone.SavedName, _savedMember.Count(m => m.Value == gone.Id && _member[m.Key] is null)));
        }

        foreach (var group in _groups)
        {
            var moved = _companies.Any(c => _member[c.Id] != _savedMember[c.Id] && (_member[c.Id] == group.Id || _savedMember[c.Id] == group.Id));
            if (group.IsNew || group.Name != group.SavedName || group.Rules != group.SavedRules || moved)
            {
                said.Add(UiText.CustomRulesSaved(group.Name, Count(group), group.Rules.InForce));
            }
        }

        foreach (var company in _companies.Where(c => _member[c.Id] is null && _savedMember[c.Id] is { } was && _groups.Any(g => g.Id == was)))
        {
            said.Add(UiText.RulesGroupLeft(company.Name));
        }

        return said;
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

    /// <summary>A group as the dialog holds it until „Salvesta“: its name and rules now, and as the store had them.</summary>
    private sealed class GroupDraft(Guid id, string name, bool builtIn, bool isNew, CustomRules rules)
    {
        public Guid Id { get; } = id;
        public string Name { get; set; } = name;
        public string SavedName { get; } = name;
        public bool BuiltIn { get; } = builtIn;
        public bool IsNew { get; } = isNew;
        public CustomRules Rules { get; set; } = rules;
        public CustomRules SavedRules { get; } = rules;
        public int Companies { get; set; }

        public override string ToString() => UiText.RulesGroupListText(Name, BuiltIn, Companies);
    }
}

/// <summary>A rules group's name, asked for a new group or a rename.</summary>
public sealed class RulesGroupNameDialog : FieldDialog
{
    private readonly TextBox _name = new();

    public RulesGroupNameDialog(string title, string current) : base(title)
    {
        _name.Text = current;
        Field(UiText.RulesGroupNameLabel, _name);
        Buttons();
    }

    public string GroupName => _name.Text;

    protected override bool Accept()
    {
        if (RulesGroup.CleanName(_name.Text) is null)
        {
            Complain(UiText.Worded(new RulesGroupException(RulesGroupException.NameEmpty, "RULES_GROUP_NAME_EMPTY: blank"))!);
            return false;
        }

        return true;
    }
}
