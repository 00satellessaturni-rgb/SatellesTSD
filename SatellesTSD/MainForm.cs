using System.ComponentModel;
using System.Globalization;
using SatellesTSD.Core.Declare;
using SatellesTSD.Core.Import;
using SatellesTSD.Core.Lookups;
using SatellesTSD.Core.Matching;
using SatellesTSD.Core.Report;
using SatellesTSD.Core.Review;
using SatellesTSD.Core.Store;
using SatellesTSD.Core.Tax;
using SatellesTSD.Infrastructure;
using SatellesTSD.Infrastructure.Updates;
using ReleaseState = SatellesTSD.Infrastructure.Updates.UpdateState;

namespace SatellesTSD;

/// <summary>The main window — the workbook's "Run main" and its review in one place: the store, the company and the
/// period on top; the persons grid (after the Vahearuanne) over the selected person's payments (the Otsingu kontroll's
/// rows with the accountant's edits); the person panel at the side; what the runs said at the bottom.</summary>
public sealed class MainForm : Form
{
    private const string ColCategory = "category";
    private const string ColType = "type";
    private const string ColDeclare = "declare";
    private const string ColPerson = "person";
    private const string ColNote = "note";
    private const string ColAmount = "amount";

    /// <summary>The combos' "nobody" / "no category" value; "" is "back to the default".</summary>
    private const string None = "-";

    /// <summary>A payment found again after a reload: a row's own share by the row, a part of a split row and a hand line by their line.</summary>
    private readonly record struct PaymentKey(Guid? RowId, Guid? LineId, bool IsPart = false)
    {
        public static PaymentKey Of(ReviewPayment payment) => new(payment.RowId, payment.LineId, payment.IsPart);
    }

    private readonly string _settingsPath;
    private readonly AppSettings _settings;
    private readonly string? _storeOverride;
    private AppServices? _services;
    private readonly ToolStripSeparator _updateSeparator = new(); // shown with the update item, hidden with it
    private ReviewView? _view;
    private Period? _period;
    private CancellationTokenSource? _lookups;
    private bool _filling;
    private bool _busy;

    private readonly ToolStrip _toolbar = new() { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top, LayoutStyle = ToolStripLayoutStyle.Flow };
    private readonly ToolStripLabel _storeLabel = new(UiText.NoStore);
    private readonly ToolStripComboBox _companyBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 240 };
    private readonly ToolStripComboBox _yearBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 70 };
    private readonly ToolStripComboBox _monthBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 50 };
    // the commands, in the menus by their group: the store, the company, the period, the person, the tools
    private readonly MenuStrip _menu = new();
    private readonly ToolStripMenuItem _openStoreButton = new(UiText.OpenStore);
    private readonly ToolStripMenuItem _newStoreButton = new(UiText.NewStore);
    private readonly ToolStripMenuItem _closeButton = new(UiText.Close);
    private readonly ToolStripMenuItem _newCompanyButton = new(UiText.NewCompany);
    private readonly ToolStripMenuItem _editCompanyButton = new(UiText.EditCompany);
    private readonly ToolStripMenuItem _closeCompanyButton = new(UiText.CloseCompany);
    private readonly Label _salaryTotal = new() { Dock = DockStyle.Bottom, Height = 24, TextAlign = ContentAlignment.MiddleRight, Padding = new Padding(0, 0, 8, 0), Font = new Font(Control.DefaultFont, FontStyle.Bold) };
    private readonly ToolStripMenuItem _importButton = new(UiText.ImportFiles);
    private readonly ToolStripMenuItem _filesButton = new(UiText.Files);
    private readonly ToolStripMenuItem _matchButton = new(UiText.RunMatch);
    private readonly ToolStripMenuItem _lookupButton = new(UiText.RunLookups);
    private readonly ToolStripMenuItem _summaryButton = new(UiText.LastSummary);
    private readonly ToolStripMenuItem _cancelButton = new(UiText.Cancel) { Enabled = false };
    private readonly ToolStripMenuItem _addLineButton = new(UiText.AddLine);
    private readonly ToolStripMenuItem _exemptionOffButton = new(UiText.ExemptionOffNonResidents);
    private readonly ToolStripMenuItem _exemptionOnButton = new(UiText.ExemptionOnNonResidents);
    private readonly ToolStripMenuItem _workAbilityAmountButton = new(UiText.WorkAbilityAmountMenu);
    private readonly ToolStripMenuItem _removeLineButton = new(UiText.RemoveLine) { Enabled = false };
    private readonly ToolStripMenuItem _newPersonButton = new(UiText.NewPerson);
    private readonly ToolStripMenuItem _calculatorButton = new(UiText.Calculator);
    private readonly ToolStripMenuItem _rulesButton = new(UiText.Rules);
    private readonly ToolStripMenuItem _simulationButton = new(UiText.Simulation);
    private readonly ToolStripMenuItem _nonResidentsButton = new(UiText.NonResidentsMenu);
    private readonly ToolStripMenuItem _declareTotalsItem = new(UiText.DeclareTotalsPerType) { ToolTipText = UiText.DeclareTotalsPerTypeTip }; // one toggle: unticked = each payment its own line
    private readonly ToolStripMenuItem _twoContractsMenu = new(UiText.TwoContractsMenu);
    private readonly ToolStripMenuItem _twoSalaryItem = new(UiText.TwoContractsSalary);
    private readonly ToolStripMenuItem _twoAskItem = new(UiText.TwoContractsAsk);
    private readonly ToolStripMenuItem _twoLatestItem = new(UiText.TwoContractsLatest);
    private readonly ToolStripMenuItem _customRulesItem = new(UiText.CustomRulesMenu);
    private readonly ToolStripMenuItem _layoutsItem = new(UiText.Layouts);
    private readonly ToolStripMenuItem _phrasesItem = new(UiText.Phrases);
    private readonly ToolStripMenuItem _logOneRowItem = new(UiText.LogHeightOneRow) { ToolTipText = UiText.LogHeightOneRowTip }; // one toggle: unticked = the default height
    private readonly ToolStripMenuItem _salaryOnlyItem = new(UiText.PersonsSalaryOnly);
    private readonly ToolStripMenuItem _reportButton = new(UiText.ExportReport);
    private readonly ToolStripMenuItem _updateButton = new(UiText.CheckUpdates);

    // the grids' tools: a search box over each, and the payments shown by the person picked or by category
    private readonly TextBox _personsSearch = new() { Width = 220 };
    private readonly TextBox _paymentsSearch = new() { Width = 220 };
    private readonly TabControl _scopeTabs = new() { Dock = DockStyle.Top, Height = 26, Multiline = false };
    private sealed record Scope(string Kind, string? Category);
    private const string ScopeSelected = "selected";
    private const string ScopeAll = "all";
    private const string ScopeUnknown = "unknown";
    private const string ScopeCategory = "category";
    private const string ScopeConflict = "conflict";
    private UpdateCheck? _updateCheck;
    private bool _checkingUpdates;
    private bool _handedOver;
    private readonly ToolStripLabel _stateLabel = new("") { Font = new Font(Control.DefaultFont, FontStyle.Bold) };
    // a register run's progress on the toolbar: shown while it runs, with its own stop button beside the menu's
    private readonly ToolStripSeparator _progressSeparator = new() { Visible = false };
    private readonly ToolStripProgressBar _progressBar = new() { Visible = false, Minimum = 0, AutoSize = false, Width = 160 };
    private readonly ToolStripLabel _progressLabel = new("") { Visible = false };
    private readonly ToolStripButton _stopButton = new(UiText.Cancel) { Visible = false };
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly DeclarationPanel _declaration = new() { Dock = DockStyle.Fill };
    private readonly DataGridView _personsGrid = Grid();
    private readonly DataGridView _paymentsGrid = Grid();
    private readonly PersonPanel _personPanel = new() { Dock = DockStyle.Fill };
    private readonly ListBox _log = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
    private readonly Panel _logPanel = new() { Dock = DockStyle.Bottom, Height = LogDefaultHeight };
    private readonly SplitContainer _outer = new() { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, FixedPanel = FixedPanel.Panel2 }; // the card keeps its width when the window is resized
    private readonly SplitContainer _grids = new() { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, FixedPanel = FixedPanel.Panel1 }; // the persons grid keeps its height: a wrapped toolbar or the log takes from the payments

    /// <summary>The release version from the project file ("0.10.0"), as the title and the release folder name it.</summary>
    public static string AppVersion => typeof(MainForm).Assembly.GetName().Version is { } v ? v.ToString(3) : "0";

    public MainForm(string settingsPath, AppSettings settings, string? storeOverride)
    {
        _settingsPath = settingsPath;
        _settings = settings;
        _storeOverride = storeOverride;
        // a store named on the command line that is not the remembered one is a one-off: the settings keep the store, the
        // company and the month they had until a store is chosen in the window (decision 147)
        _remembered = (settings.StorePath, settings.LastCompany, settings.LastYear, settings.LastMonth);
        _oneOff = storeOverride is not null && !FileIdentity.Same(storeOverride, settings.StorePath);
        if (_oneOff)
        {
            _settings.LastCompany = null; // the other store's company means nothing here: the one-off store shows its first
        }

        // the published program alone looks for updates: a build folder's copy or a test host's window never touches the share
        UpdatesEnabled = Environment.ProcessPath is { } exe && string.Equals(Path.GetFileName(exe), Updater.ExeName, StringComparison.OrdinalIgnoreCase)
            && typeof(MainForm).Assembly.Location.Length == 0;
        Text = TitleText();
        Size = new Size(1500, 900);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = WindowLayout.MinimumSize;
        // the size and place the window was closed with; a place no screen shows any more opens centred
        if (WindowLayout.Fit(settings.WindowX, settings.WindowY, settings.WindowWidth, settings.WindowHeight, Screen.AllScreens.Select(s => s.WorkingArea).ToList(), WindowLayout.InvisibleFrame) is { } fit)
        {
            Size = fit.Size;
            if (fit.Location is { } at)
            {
                StartPosition = FormStartPosition.Manual;
                Location = at;
            }

            if (settings.WindowMaximized)
            {
                WindowState = FormWindowState.Maximized;
                _lastShownState = FormWindowState.Maximized;
            }
        }

        // the menus hold the commands by their group; the toolbar below them holds what is chosen: the store, the company, the month
        var storeMenu = new ToolStripMenuItem(UiText.MenuStore);
        storeMenu.DropDownItems.AddRange([_openStoreButton, _newStoreButton, _updateSeparator, _updateButton, new ToolStripSeparator(), _closeButton]);
        var companyMenu = new ToolStripMenuItem(UiText.MenuCompany);
        companyMenu.DropDownItems.AddRange([_newCompanyButton, _editCompanyButton, _filesButton, new ToolStripSeparator(), _closeCompanyButton]);
        _editCompanyButton.Click += (_, _) => EditCompany();
        var periodMenu = new ToolStripMenuItem(UiText.MenuPeriod);
        periodMenu.DropDownItems.AddRange([_importButton, _matchButton, _lookupButton, _summaryButton, new ToolStripSeparator(), _cancelButton]);
        var personMenu = new ToolStripMenuItem(UiText.MenuPerson);
        personMenu.DropDownItems.AddRange([_newPersonButton, _addLineButton, _removeLineButton, new ToolStripSeparator(), _exemptionOffButton, _exemptionOnButton, new ToolStripSeparator(), _workAbilityAmountButton]);
        _workAbilityAmountButton.Click += (_, _) => TypeWorkAbilityAmount();
        _exemptionOffButton.Click += (_, _) => ExemptionOffNonResidents();
        _exemptionOnButton.Click += (_, _) => ExemptionOnNonResidents();
        var toolsMenu = new ToolStripMenuItem(UiText.MenuTools);
        toolsMenu.DropDownItems.AddRange([_reportButton, _calculatorButton, _rulesButton, _simulationButton, new ToolStripSeparator(), _nonResidentsButton]);
        _rulesButton.Click += (_, _) => ShowRules();
        _simulationButton.Click += (_, _) => ShowSimulation();
        _nonResidentsButton.Click += (_, _) => ShowNonResidents();
        // how the window is laid out, kept across sessions: the log's height (one of the two items is checked)
        var viewMenu = new ToolStripMenuItem(UiText.MenuView);
        viewMenu.DropDownItems.AddRange([_logOneRowItem, new ToolStripSeparator(), _salaryOnlyItem]);
        viewMenu.DropDown.ShowItemToolTips = true;
        // the settings kept across sessions: the declaration's cut (one of the two items is checked)
        var settingsMenu = new ToolStripMenuItem(UiText.MenuSettings);
        _twoContractsMenu.DropDownItems.AddRange([_twoSalaryItem, _twoAskItem, _twoLatestItem]);
        settingsMenu.DropDownItems.AddRange([_declareTotalsItem, new ToolStripSeparator(), _twoContractsMenu, _customRulesItem, new ToolStripSeparator(), _layoutsItem, _phrasesItem]);
        settingsMenu.DropDown.ShowItemToolTips = true;
        _customRulesItem.Click += (_, _) => ShowCustomRules();
        _phrasesItem.Click += (_, _) => ShowPhrases();
        _layoutsItem.Click += (_, _) => ShowLayouts();
        _menu.Items.AddRange([storeMenu, companyMenu, periodMenu, personMenu, toolsMenu, viewMenu, settingsMenu]);
        _logOneRowItem.Click += (_, _) => SetLogOneRow(!_settings.LogOneRow);
        _salaryOnlyItem.Click += (_, _) => SetPersonsSalaryOnly(!_settings.PersonsSalaryOnly);
        _salaryOnlyItem.Checked = _settings.PersonsSalaryOnly;
        _declareTotalsItem.Click += (_, _) => SetDeclarationMode(totals: !_settings.DeclareTotalsPerType);
        ShowDeclarationMode();
        _twoSalaryItem.Click += (_, _) => SetTwoContracts(Core.Review.TwoContractsRule.SalaryToEmploymentContract);
        _twoAskItem.Click += (_, _) => SetTwoContracts(Core.Review.TwoContractsRule.Ask);
        _twoLatestItem.Click += (_, _) => SetTwoContracts(Core.Review.TwoContractsRule.LatestStart);
        ShowTwoContracts();
        MainMenuStrip = _menu;
        _toolbar.Items.AddRange(
        [
            new ToolStripLabel(UiText.Store), _storeLabel, new ToolStripSeparator(),
            new ToolStripLabel(UiText.Company), _companyBox, new ToolStripSeparator(),
            new ToolStripLabel(UiText.Period), _yearBox, _monthBox, new ToolStripSeparator(), _stateLabel,
            _progressSeparator, _progressLabel, _progressBar, _stopButton,
        ]);
        _stopButton.Click += (_, _) => _lookups?.Cancel();
        _undeclaredTips = new GridTips(_personsGrid, "undeclared");
        Disposed += (_, _) => _undeclaredTips.Dispose();
        _problemTips = new GridTips(_personsGrid, "problems"); // the problems' texts, the cell holding the codes only
        Disposed += (_, _) => _problemTips.Dispose();
        Disposed += (_, _) => _boldGridFont?.Dispose();
        _checkTips = new GridTips(_paymentsGrid, "check"); // the refusals' texts in Estonian: longer than the grid's own tooltip shows whole
        Disposed += (_, _) => _checkTips.Dispose();
        _updateButton.Click += async (_, _) => await CheckForUpdatesAsync(manual: true);
        _closeButton.Click += (_, _) => Close();

        VisibleSplitter(_grids);
        VisibleSplitter(_outer);
        _grids.Panel1.Controls.Add(_personsGrid);
        _grids.Panel1.Controls.Add(SearchBar(_personsSearch));
        _grids.Panel1.Controls.Add(_salaryTotal);
        _grids.Panel2.Controls.Add(_paymentsGrid);
        _grids.Panel2.Controls.Add(SearchBar(_paymentsSearch));
        _grids.Panel2.Controls.Add(_scopeTabs);
        _personsSearch.TextChanged += (_, _) => { Filter(_personsGrid, _personsSearch.Text); UpdateSalaryTotal(); };
        _paymentsSearch.TextChanged += (_, _) => Filter(_paymentsGrid, _paymentsSearch.Text);
        _scopeTabs.SelectedIndexChanged += (_, _) =>
        {
            if (_filling)
            {
                return;
            }

            // the payment current stays current when the tab picked still shows it; the remove command follows
            var key = KeyOf(SelectedPayment);
            FillPayments();
            SelectPayment(key);
            _removeLineButton.Enabled = Editable && !_busy && SelectedPayment is { IsByHand: true };
        };
        var reviewTab = new TabPage(UiText.ReviewTab);
        reviewTab.Controls.Add(_grids);
        var declarationTab = new TabPage(UiText.DeclarationTab);
        declarationTab.Controls.Add(_declaration);
        _tabs.TabPages.Add(reviewTab);
        _tabs.TabPages.Add(declarationTab);
        _outer.Panel1.Controls.Add(_tabs);
        _outer.Panel2.Controls.Add(_personPanel);
        _logPanel.Controls.Add(_log);
        ShowLogHeight();
        Controls.Add(_outer);
        Controls.Add(_logPanel);
        Controls.Add(_toolbar);
        Controls.Add(_menu);

        BuildPaymentColumns();

        _openStoreButton.Click += (_, _) => OpenStoreDialog(false);
        _newStoreButton.Click += (_, _) => OpenStoreDialog(true);
        _newCompanyButton.Click += (_, _) => NewCompany();
        _companyBox.SelectedIndexChanged += (_, _) => PeriodPicked(company: true);
        _yearBox.SelectedIndexChanged += (_, _) => PeriodPicked(company: false);
        _monthBox.SelectedIndexChanged += (_, _) => PeriodPicked(company: false);
        _importButton.Click += async (_, _) => await ImportAsync();
        _filesButton.Click += (_, _) => ShowFiles();
        _matchButton.Click += async (_, _) => await RunMatchAsync();
        _lookupButton.Click += async (_, _) => await RunLookupsAsync();
        _summaryButton.Click += (_, _) => ShowLastSummary();
        _cancelButton.Click += (_, _) => _lookups?.Cancel();
        _addLineButton.Click += (_, _) => AddLine();
        _removeLineButton.Click += (_, _) => RemoveLine();
        _newPersonButton.Click += (_, _) => NewPerson();
        _closeCompanyButton.Click += (_, _) => CloseCompany();
        // a row made current in code raises the selection's event while the old row is still the current one, a click
        // the current cell's first: both are listened to, and a person is shown once per row (the row already shown is
        // skipped — ShowSelectedPerson notes it, the fills' own calls included)
        void RowChanged()
        {
            if (!_filling && !ReferenceEquals(_personsGrid.CurrentRow, _shownRow))
            {
                ShowSelectedPerson();
            }
        }

        _personsGrid.SelectionChanged += (_, _) => RowChanged();
        _personsGrid.CurrentCellChanged += (_, _) => RowChanged();
        _paymentsGrid.SelectionChanged += (_, _) => { if (!_filling) { _removeLineButton.Enabled = Editable && !_busy && SelectedPayment is { IsByHand: true }; } };
        // a current cell set by the program raises SelectionChanged while the old row is still current: the command follows the row here too
        _paymentsGrid.CurrentCellChanged += (_, _) => { if (!_filling) { _removeLineButton.Enabled = Editable && !_busy && SelectedPayment is { IsByHand: true }; } };
        // a tick or a pick is a decision at once; a note is one when its editing ends
        _paymentsGrid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_paymentsGrid.IsCurrentCellDirty && _paymentsGrid.CurrentCell is DataGridViewCheckBoxCell or DataGridViewComboBoxCell)
            {
                _paymentsGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            }
        };
        _paymentsGrid.CellValueChanged += (_, e) => OnPaymentEdited(e.RowIndex, e.ColumnIndex);
        _paymentsGrid.CellParsing += (_, e) => OnAmountTyped(e);
        _paymentsGrid.CellBeginEdit += (_, e) =>
        {
            // a row is split by typing a smaller amount on it; nothing to split where no amount was read, nor on a copy (a part
            // left on a copy is still taken out with 0)
            if (e.ColumnIndex >= 0 && _paymentsGrid.Columns[e.ColumnIndex].Name == ColAmount && _paymentsGrid.Rows[e.RowIndex].Tag is ReviewPayment payment && !AmountEditable(payment))
            {
                e.Cancel = true;
            }
        };
        _paymentsGrid.DataError += (_, e) => { e.ThrowException = false; };
        _personsGrid.DataError += (_, e) => { e.ThrowException = false; };
        _personPanel.SaveRequested += SavePerson;
        _personPanel.LookUpRequested += async person => await LookUpOneAsync(person);
        _calculatorButton.Click += (_, _) => ShowCalculator();
        _reportButton.Click += async (_, _) => await ExportReportAsync();
        _declaration.BuildRequested += async () => await BuildLinesAsync();
        _declaration.ExportRequested += async () => await ExportAsync();
        _declaration.WithdrawRequested += Withdraw;
        _declaration.UploadedRequested += () => Declare(s => s.Submitter.MarkUploaded(_view!.Period.Id), UiText.MarkUploaded);
        _declaration.FeedbackRequested += async submission => await ReadFeedbackAsync(submission);
        _declaration.ConfirmedRequested += MarkConfirmed;
        _declaration.ReopenRequested += () => { if (Confirm(UiText.ReopenConfirm, UiText.Reopen)) { Declare(s => s.Submitter.Reopen(_view!.Period.Id), UiText.Reopen); } };
        _declaration.UndoReopenRequested += async () => await UndoReopenAsync();
        _declaration.ResolveRequested += (payment, onServer) => Resolve(payment, onServer);
        _declaration.HistoryRequested += ShowHistory;
        FormClosing += OnClosing;
    }

    // ---------------------------------------------------------------- the window tests' seams

    internal bool IsBusy => _busy;
    internal ToolStripItem ImportButton => _importButton;

    internal ToolStripItem CloseCompanyButton => _closeCompanyButton;

    internal ToolStripComboBox CompanyBox => _companyBox;

    internal ToolStripComboBox MonthBox => _monthBox;

    internal Label SalaryTotalLabel => _salaryTotal;


    internal ToolStripMenuItem DeclareTotalsItem => _declareTotalsItem;

    internal ToolStripMenuItem TwoContractsMenu => _twoContractsMenu;

    internal ToolStripMenuItem TwoSalaryItem => _twoSalaryItem;

    internal ToolStripMenuItem TwoAskItem => _twoAskItem;

    internal ToolStripMenuItem TwoLatestItem => _twoLatestItem;
    internal ToolStripMenuItem LayoutsItem => _layoutsItem;

    internal ToolStripMenuItem PhrasesItem => _phrasesItem;

    internal ToolStripMenuItem RulesButton => _rulesButton;
    internal ToolStripMenuItem SimulationButton => _simulationButton;

    /// <summary>Takes the rules panel instead of showing it (the tests drive it). Shown modal by default.</summary>
    internal Action<RulesDialog>? RulesOpening;

    /// <summary>The custom rules of the company shown and the name of the group they are its by, as the store holds them now
    /// (none with no company, a company in no group, or a store that cannot be read just now — the tools then show the law's
    /// rule alone, as without custom rules). Read in one call, so the name is always the rules' own group's.</summary>
    private (CustomRules Rules, string? Group) ShownCustomRules()
    {
        if (_services is null || SelectedCompany is not { } company)
        {
            return (CustomRules.None, null);
        }

        try
        {
            return _services.Store.CompanyRulesGroup(company.Id) is { } group ? (group.Rules, group.Name) : (CustomRules.None, null);
        }
        catch (Exception e)
        {
            Log($"{UiText.CustomRulesTitle}: {UiText.Problem}: {UiText.Worded(e) ?? e.Message}");
            return (CustomRules.None, null);
        }
    }

    internal ToolStripMenuItem CustomRulesItem => _customRulesItem;
    internal ToolStripMenuItem CalculatorButton => _calculatorButton;

    /// <summary>Takes the custom rules' dialog instead of showing it (the tests drive it). Shown modal by default.</summary>
    internal Action<CustomRulesDialog>? CustomRulesOpening;

    /// <summary>Takes the Calculator instead of showing it (the tests drive it). Shown modal by default.</summary>
    internal Action<CalculatorDialog>? CalculatorOpening;

    /// <summary>The custom rules' groups (Seaded › „Kohandatud reeglid…“), opened on the company shown's group. A save reloads
    /// the month shown, so the review's checks follow the new rules at once; the lines follow at the month's next build —
    /// nothing is rebuilt here.</summary>
    private void ShowCustomRules()
    {
        if (_services is null || _busy || SelectedCompany is not { } company)
        {
            return;
        }

        var settled = _personPanel.IsDirty; // the card's edits are saved or dropped below, whichever way the dialog ends
        if (!SettleCard()) // the card's own edits first: the reload after a save would drop them
        {
            return;
        }

        var result = DialogResult.None;
        try
        {
            using var dialog = new CustomRulesDialog(_services.Store, company, Log);
            DialogLayout.Keep(dialog, _settings, "rulesGroups"); // a new key: the groups' dialog is wider, with splitters, than the one-company dialog kept under "customRules"
            if (CustomRulesOpening is { } take)
            {
                take(dialog);
                result = dialog.DialogResult;
            }
            else
            {
                result = dialog.ShowDialog(this);
            }
        }
        finally
        {
            // a save changes the review's checks; a settled card must be shown again from the store (a saved person in the
            // grids, dropped edits off the card) even when the dialog is cancelled or fails — as every other settle does
            if ((result == DialogResult.OK || settled) && _view is not null)
            {
                ReloadView(_personPanel.PresentedId); // the person picked stays picked
            }
        }
    }

    /// <summary>The Calculator, following the custom rule of the type chosen for the company shown.</summary>
    private void ShowCalculator()
    {
        var (rules, group) = ShownCustomRules();
        using var dialog = new CalculatorDialog(customRules: rules, customRulesGroup: group);
        if (CalculatorOpening is { } take)
        {
            take(dialog);
            return;
        }

        dialog.ShowDialog(this);
    }

    /// <summary>The rules matrix of the month's year, or of 2026 with no month in hand (decision 203), with the company's
    /// custom rules applied.</summary>
    private void ShowRules()
    {
        var year = _view?.Period.Year ?? 2026;
        var (rules, group) = ShownCustomRules();
        using var dialog = new RulesDialog(TaxRates.For(year), year, rules, group);
        DialogLayout.Keep(dialog, _settings, "rules");
        if (RulesOpening is { } take)
        {
            take(dialog);
            return;
        }

        dialog.ShowDialog(this);
    }

    /// <summary>Takes the simulation instead of showing it (the tests drive it). Shown modal by default.</summary>
    internal Action<SimulationDialog>? SimulationOpening;

    /// <summary>The simulation (decision 204), opened on the month in hand or on the last month: one example person run
    /// through the app's own path on a store of its own.</summary>
    private void ShowSimulation()
    {
        var month = _view?.Period is { } period ? (period.Year, period.Month) : (DateTime.Today.AddMonths(-1).Year, DateTime.Today.AddMonths(-1).Month);
        var (rules, group) = ShownCustomRules();
        using var dialog = new SimulationDialog(month.Item1, month.Item2, Path.Combine(AppContext.BaseDirectory, "schemas", "apa-tsd"), _services?.Store.SavedMatchCatalog(), _settings.TwoContractsRule, rules, group);
        DialogLayout.Keep(dialog, _settings, "simulation");
        if (SimulationOpening is { } take)
        {
            take(dialog);
            return;
        }

        dialog.ShowDialog(this);
    }

    /// <summary>Takes the category phrases' dialog instead of showing it (the tests drive it). Shown modal by default.</summary>
    internal Action<PhrasesDialog>? PhrasesOpening;

    /// <summary>Takes the statement layouts' dialog instead of showing it (the tests drive it). Shown modal by default.</summary>
    internal Action<LayoutsDialog>? LayoutsOpening;
    internal ToolStripMenuItem LogOneRowItem => _logOneRowItem;
    internal ToolStripMenuItem SalaryOnlyItem => _salaryOnlyItem;
    internal Panel LogPanel => _logPanel;
    internal ListBox LogList => _log;
    internal MenuStrip Menus => _menu;
    internal TextBox PersonsSearch => _personsSearch;
    internal TextBox PaymentsSearch => _paymentsSearch;
    internal TabControl ScopeTabs => _scopeTabs;
    internal DataGridView PersonsGrid => _personsGrid;
    internal DataGridView PaymentsGrid => _paymentsGrid;
    internal TabControl Tabs => _tabs;
    internal DeclarationPanel Declaration => _declaration;
    internal PersonPanel PersonEditor => _personPanel;
    internal SplitContainer GridsSplit => _grids;
    internal SplitContainer OuterSplit => _outer;
    internal AppServices? Services => _services;
    internal ReviewView? View => _view;

    /// <summary>Answers a confirmation question in place of the message box (the window tests set it).</summary>
    internal Func<string, string, bool>? Confirming;

    /// <summary>Takes a failure in place of the message box (the window tests set it).</summary>
    internal Action<Exception>? Failing;

    /// <summary>Takes a plain notice in place of the message box (the window tests set it).</summary>
    internal Action<string>? Informing;

    /// <summary>Answers a question of several choices in place of the choice dialog — the text, the title, the choices; the
    /// index of the one taken, -1 for none (the window tests set it).</summary>
    internal Func<string, string, IReadOnlyList<string>, int>? Choosing;

    /// <summary>Names a store file in place of the open (false) or the create (true) file dialog; null = cancelled (the window
    /// tests set it).</summary>
    internal Func<bool, string?>? ChoosingStoreFile;

    /// <summary>The choice taken, -1 for none (the dialog closed with X or Esc).</summary>
    private int Choose(string text, string title, IReadOnlyList<string> choices) =>
        Choosing is { } answer ? answer(text, title, choices) : ChoiceDialog.Ask(this, text, title, choices);

    /// <summary>Whether a store's copy was made by the update that failed here, in place of the look at the update's
    /// note and the copy's time — for a test.</summary>
    internal Func<string, string?>? FailedUpdateProbe;

    /// <summary>The copy of the store from before an upgrade that an update which failed here left behind (on the
    /// update's record), or null: only that copy is offered to go back to (decision 156).</summary>
    private string? FailedUpdateCopy(string storePath) => FailedUpdateProbe is { } probe ? probe(storePath) : Updater.FailedUpdateCopy(ExePath, storePath, SqliteStore.SchemaVersion);

    /// <summary>What became of the offer to go back to the store's copy, for what is said after it.</summary>
    private enum RestoreOffer
    {
        NotOffered,
        Declined,
        Failed,
    }

    private RestoreOffer _restoreOffer;
    private bool _restoredNow; // the store was put back from its copy and is being opened again

    /// <summary>Makes the services for a store path in place of the real ones — a test's registers, never the live
    /// sites. Set before the window is shown: the store opens as it loads.</summary>
    internal Func<string, AppServices>? ServicesFactory;

    /// <summary>The persons grid's "Deklareerimata" tooltip: each payment left out and why.</summary>
    private readonly GridTips _undeclaredTips;
    private readonly GridTips _problemTips;

    /// <summary>The persons grid's bold for a „Maksuvaba“ cell a custom rule decided; made once, kept for every redraw.</summary>
    private Font? _boldGridFont;

    internal GridTips UndeclaredTips => _undeclaredTips;

    /// <summary>The persons grid's "Probleemid" tooltip: each problem's code and text.</summary>
    internal GridTips ProblemTips => _problemTips;

    private readonly GridTips _checkTips;

    /// <summary>The payments grid's "Kontroll" tooltip: each refusal's code and text, the notices, the Seaded rule's pick.</summary>
    internal GridTips CheckTips => _checkTips;

    internal ToolStripProgressBar ProgressBar => _progressBar;

    internal ToolStripLabel ProgressLabel => _progressLabel;

    internal ToolStripButton StopButton => _stopButton;

    internal ToolStripMenuItem LookupButton => _lookupButton;
    internal ToolStripMenuItem OpenStoreButton => _openStoreButton;
    internal ToolStripMenuItem MatchButton => _matchButton;
    internal ToolStripMenuItem SummaryButton => _summaryButton;

    private void Inform(string text, string title)
    {
        if (Informing is { } take)
        {
            take(text);
            return;
        }

        MessageBox.Show(this, text, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <summary>A notice of something that went wrong short of a failure (a check that got no answer): the same seam as
    /// <see cref="Inform"/>, a warning's icon on the box.</summary>
    private void Warn(string text, string title)
    {
        if (Informing is { } take)
        {
            take(text);
            return;
        }

        MessageBox.Show(this, text, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    /// <summary>Names a folder in place of the folder dialog (the description shown; null = cancelled): the window tests set it.</summary>
    internal Func<string, string?>? ChoosingFolder;

    /// <summary>Names a feedback report in place of the file dialog (null = cancelled): the window tests set it.</summary>
    internal Func<string?>? ChoosingFeedback;

    /// <summary>The folder the accountant picks, starting from the one last used; null when the dialog is cancelled.</summary>
    private string? ChooseFolder(string description)
    {
        if (ChoosingFolder is { } choose)
        {
            return choose(description);
        }

        using var folders = new FolderBrowserDialog { Description = description, UseDescriptionForTitle = true, SelectedPath = _settings.ExportFolder ?? "" };
        return folders.ShowDialog(this) == DialogResult.OK ? folders.SelectedPath : null;
    }

    internal ToolStripMenuItem RemoveLineButton => _removeLineButton;

    internal ToolStripMenuItem NewCompanyButton => _newCompanyButton;

    internal ToolStripMenuItem ExemptionOffButton => _exemptionOffButton;

    internal ToolStripMenuItem ExemptionOnButton => _exemptionOnButton;

    internal ToolStripMenuItem WorkAbilityAmountButton => _workAbilityAmountButton;

    /// <summary>Answers the month's-amount dialog for a test: given the reckoned part and the amount typed earlier, the
    /// amount to keep (null = the reckoned part), or false to call it off.</summary>
    internal Func<Core.Tax.WorkAbilityMonth, decimal?, (bool Ok, decimal? Amount)>? TypingWorkAbilityAmount;

    internal ToolStripMenuItem NonResidentsButton => _nonResidentsButton;

    /// <summary>Handed the non-residents list before it is shown, in place of showing it (a window test reads and drives it).</summary>
    internal Action<NonResidentsDialog>? NonResidentsOpening;

    /// <summary>The non-residents of every company of the store, listed (decision 174). Read from the store as saved: the
    /// card's own edits are settled first.</summary>
    private void ShowNonResidents()
    {
        if (_services is null || _busy)
        {
            return;
        }

        if (_personPanel.IsDirty)
        {
            if (ResolveDirtyPanel() == Unsaved.Kept)
            {
                return;
            }

            ReloadView();
            if (_services is null)
            {
                return;
            }
        }

        IReadOnlyList<Core.Report.NonResidentRow> rows;
        try
        {
            rows = Core.Report.NonResidentOverview.Build(_services.Store);
        }
        catch (Exception e)
        {
            Fail(e);
            return;
        }

        Log(UiText.NonResidentsLogged(rows.Select(r => r.Company.Id).Distinct().Count(), rows.Count, rows.Count(r => r.Applied), rows.Count(r => r.Used)));
        using var dialog = new NonResidentsDialog(rows, Log);
        DialogLayout.Keep(dialog, _settings, "nonResidents");
        if (NonResidentsOpening is { } take)
        {
            take(dialog);
            return;
        }

        dialog.ShowDialog(this);
    }

    /// <summary>Takes the basic exemption's application off every non-resident of the month shown, after one question
    /// that names how many (decision 173).</summary>
    private void ExemptionOffNonResidents()
    {
        if (_services is null || _view is null || _busy)
        {
            return;
        }

        if (!SettleCard()) // the card's own edits first: the command changes the persons as saved
        {
            return;
        }

        try
        {
            var periodId = _view.Period.Id;
            var due = _services.Workspace.NonResidentsWithExemption(periodId);
            if (due.Count == 0)
            {
                Inform(UiText.ExemptionOffNone, UiText.ExemptionOffNonResidents);
                return;
            }

            if (!Confirm(UiText.ExemptionOffQuestion(due.Count), UiText.ExemptionOffNonResidents))
            {
                return;
            }

            var changed = _services.Workspace.ClearExemptionOfNonResidents(periodId);
            Log($"{UiText.ExemptionOffNonResidents}: {changed.Count} — {string.Join(", ", changed.Select(p => $"{p.LastName} {p.FirstName}"))}");
        }
        catch (Exception e)
        {
            Fail(e);
        }
        finally
        {
            // whichever way it went — nobody to change, the question declined, done or failed: the card was settled above,
            // so the card and the grids are shown again from the store
            ReloadView(_personPanel.PresentedId);
        }
    }

    /// <summary>Ticks the basic exemption's application for every non-resident of the month shown who has it unticked,
    /// leaving out those whose card names a country outside the EEA, after one question that names how many of each.</summary>
    private void ExemptionOnNonResidents()
    {
        if (_services is null || _view is null || _busy)
        {
            return;
        }

        if (!SettleCard()) // the card's own edits first: the command changes the persons as saved
        {
            return;
        }

        try
        {
            var periodId = _view.Period.Id;
            var due = _services.Workspace.NonResidentsWithoutExemption(periodId);
            if (due.Due.Count == 0)
            {
                Inform(UiText.ExemptionOnNone(due.OutsideEea.Count), UiText.ExemptionOnNonResidents);
                return;
            }

            if (!Confirm(UiText.ExemptionOnQuestion(due.Due.Count, due.OutsideEea.Count), UiText.ExemptionOnNonResidents))
            {
                return;
            }

            var given = _services.Workspace.GiveExemptionToNonResidents(periodId);
            Log($"{UiText.ExemptionOnNonResidents}: {given.Due.Count} — {string.Join(", ", given.Due.Select(p => $"{p.LastName} {p.FirstName}"))}");
            if (given.OutsideEea.Count > 0)
            {
                Log($"{UiText.ExemptionOnNonResidents}: {UiText.ExemptionOnLeftOut} — {string.Join(", ", given.OutsideEea.Select(p => $"{p.LastName} {p.FirstName} ({p.ResidenceCountry!.Trim().ToUpperInvariant()})"))}");
            }
        }
        catch (Exception e)
        {
            Fail(e);
        }
        finally
        {
            ReloadView(_personPanel.PresentedId);
        }
    }

    internal ToolStripMenuItem ReportButton => _reportButton;

    internal void Reload() => ReloadView();

    internal void RefillCompanies() => FillCompanies();

    /// <summary>Whether the window looks for updates in the release folder: only the published program does.</summary>
    internal bool UpdatesEnabled;

    // ---------------------------------------------------------------- updates from the release folder

    private string TitleText()
    {
        var title = $"{UiText.Title} v{AppVersion}";
        return _updateCheck is { State: ReleaseState.Available, Release: { } release } ? $"{title} — {UiText.UpdateAvailableTitle} v{release.Version.ToString(3)}" : title;
    }

    private static string ExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, Updater.ExeName);

    /// <summary>The running version with every part, for the comparison (the title shows three).</summary>
    private static Version CurrentVersion => typeof(MainForm).Assembly.GetName().Version is { } v ? Updater.Normal(v) : new Version(0, 0, 0, 0);

    /// <summary>Looks in the release folder, off the UI thread with a timeout, and says what it found: in the title and
    /// on the button; at start the offer opens by itself when it may, by hand the answer is told either way. The copy
    /// that installed this one, if any, is told the window runs once the check is over.</summary>
    private async Task CheckForUpdatesAsync(bool manual)
    {
        if (!UpdatesEnabled || _checkingUpdates)
        {
            StartupFinished(true);
            return;
        }

        _checkingUpdates = true;
        _updateButton.Text = UiText.CheckingUpdates;
        UpdateState();
        UpdateCheck result;
        try
        {
            var folder = Updater.ReleaseFolderFor(ExePath);
            result = await Updater.CheckAsync(folder, CurrentVersion);
        }
        catch (Exception e)
        {
            result = new UpdateCheck(ReleaseState.Failed, Updater.DefaultReleaseFolder, null, e.Message);
        }
        finally
        {
            _checkingUpdates = false;
        }

        if (IsDisposed)
        {
            return;
        }

        _updateCheck = result;
        ShowUpdateState();
        Log(result.State switch
        {
            ReleaseState.Available => $"{UiText.CheckUpdates}: {UiText.UpdateAvailableTitle} v{result.Release!.Version.ToString(3)}",
            ReleaseState.UpToDate => $"{UiText.CheckUpdates}: {UiText.UpToDate}",
            _ => $"{UiText.CheckUpdates}: {Words(result)} {result.Detail}",
        });
        StartupFinished(result.State != ReleaseState.Failed);

        if (manual)
        {
            switch (result.State)
            {
                case ReleaseState.Available:
                    OfferUpdate(fromStart: false);
                    break;
                case ReleaseState.UpToDate:
                    var elsewhere = !string.Equals(result.Folder, Updater.DefaultReleaseFolder, StringComparison.OrdinalIgnoreCase);
                    Inform(UiText.UpToDate + (elsewhere ? $"\n\n{UiText.UpdateFolderOverride}\n{result.Folder}" : ""), UiText.UpdateTitle);
                    break;
                default:
                    Warn($"{Words(result)}\n{result.Detail}\n\n{UiText.UpdateFolderLine} {result.Folder}", UiText.UpdateTitle);
                    break;
            }
        }
        else if (result.State == ReleaseState.Available && MayOfferAtStart(result.Release!))
        {
            OfferUpdate(fromStart: true);
        }
    }

    private static string Words(UpdateCheck result) => result.State switch
    {
        ReleaseState.NoRelease => UiText.NoRelease,
        ReleaseState.Unreachable => UiText.UpdatesUnreachable,
        ReleaseState.BadRelease => UiText.UpdatesBad,
        _ => UiText.UpdatesFailed,
    };

    /// <summary>Whether the check at start may open the update window by itself: only while this window is in front
    /// with no dialog of its own open and no run going, for a copy that is updated in place, and not for the build
    /// that already failed to start here — the title and the button still offer it in every case.</summary>
    private bool MayOfferAtStart(ReleaseManifest release) =>
        !_busy && ActiveForm == this && WindowState != FormWindowState.Minimized && OwnedForms.Length == 0
        && Updater.InstallBlockOf(ExePath, System.Diagnostics.Debugger.IsAttached) == InstallBlock.None && !Updater.FailedHere(ExePath, release);

    private void ShowUpdateState()
    {
        Text = TitleText();
        var available = _updateCheck is { State: ReleaseState.Available, Release: { } release };
        _updateButton.Text = available ? $"Uuenda v{_updateCheck!.Release!.Version.ToString(3)}…" : UiText.CheckUpdates;
        _updateButton.ToolTipText = _updateCheck is { State: not (ReleaseState.Available or ReleaseState.UpToDate) } failed ? $"{Words(failed)} {failed.Detail}" : "";
        UpdateState();
    }

    /// <summary>After an update the copy that installed this one waits for the signal; given once the window is up and
    /// its first check is over — or, when the check itself faulted, the window ends so that the old copy puts itself back.</summary>
    private static void StartupFinished(bool checkWorked)
    {
        if (Program.ReadySignal is not { } signal)
        {
            return;
        }

        if (!checkWorked)
        {
            Environment.Exit(Updater.FailedExitCode);
        }

        Updater.SignalReady(signal);
        Program.ReadySignal = null;
    }

    private void OfferUpdate(bool fromStart)
    {
        if (_busy || _updateCheck is not { State: ReleaseState.Available, Release: { } release })
        {
            return;
        }

        if (OwnedForms.Length > 0)
        {
            // a dialog of this window is open (Failid, Kirjeldused: they hold the store the update would close): the offer
            // stays in the title and the menu, and is taken up once the dialog is closed (decision 169)
            Log(UiText.UpdateAfterDialog);
            return;
        }

        switch (Updater.InstallBlockOf(ExePath, System.Diagnostics.Debugger.IsAttached))
        {
            case InstallBlock.BuildFolder:
                Inform(UiText.UpdateBlockedBuild, UiText.UpdateTitle);
                return;
            case InstallBlock.NetworkDrive:
                Inform($"{UiText.UpdateBlockedNetwork}\n{ExePath}", UiText.UpdateTitle);
                return;
        }

        if (_personPanel.IsDirty)
        {
            if (ResolveDirtyPanel() == Unsaved.Kept)
            {
                return; // the edits stay on the card; the update waits
            }

            ReloadView();
        }

        // the new version reads the settings and opens the store when it starts: both are let go of just before
        var storePath = _services?.StorePath;
        // the store the new version will open: the one in hand, else the one the settings remember (a store that could
        // not be reached at the start is still the one it upgrades); its copies as they stand before this update
        // a one-off of the command line is handed on to the new version; a store chosen in the window is the settings' to
        // name, and the command line's is handed on no more (decision 167)
        var handOn = StoreHandedOn(_oneOff, storePath, _storeOverride);
        var upgraded = handOn ?? storePath ?? _settings.StorePath;
        var copiesBefore = Updater.StoreCopiesOf(upgraded);
        CommitPendingNote(); // a note being typed is saved before the update may close the window
        using var dialog = new UpdateDialog(ExePath, _updateCheck.Folder, release, CurrentVersion, fromStart, () =>
        {
            KeepLayout(); // the new version opens as this one was left
            SaveSettings();
            _lookups?.Cancel();
            _services?.Dispose();
            _services = null;
            _view = null;
            _period = null;
        })
        {
            StoreToHandOn = handOn,
        };
        UpdateOpening?.Invoke(dialog);
        dialog.ShowDialog(this);
        if (dialog.Started || dialog.LeftRunning)
        {
            // the new version runs — answered, or left running without an answer (decision 157): this window closes
            // without taking the store up again and without saving over what the new one may have changed
            _handedOver = true;
            Close();
            return;
        }

        if (dialog.FreshCheck is { } fresh)
        {
            // the offer as the window last found it: a withdrawn or overtaken one leaves the title and the button
            // (the fifth audit, item 25)
            _updateCheck = fresh;
            ShowUpdateState();
        }

        // the update did not go through. The copy the new version made of the store (one that was not there before, or
        // is another file now) goes on record: only a copy on record is offered to go back to (decision 156)
        if (upgraded is not null && Updater.CopyMadeSince(copiesBefore, upgraded) is { } made)
        {
            Updater.NoteStoreCopy(ExePath, upgraded, made);
        }

        if (_services is null && storePath is not null)
        {
            // the store is taken up again — put back from its copy when the new version had already upgraded it beyond
            // this build
            OpenStore(storePath);
        }
    }

    /// <summary>A store this build cannot open because a newer one upgraded it: offers the copy that build left beside
    /// it before upgrading, and takes the store up again from it.</summary>
    private bool OfferStoreRestore(string path, Exception failure)
    {
        // only the copy the update that failed here made, for the program that update put back (decision 156): any
        // other older copy of the program — a second computer not yet updated, an old folder, this one weeks after a
        // failed update — is told to update, never to go back to a copy of weeks ago
        _restoreOffer = RestoreOffer.NotOffered;
        if (_restoredNow || !SqliteStore.IsNewerThanThisBuild(failure) || FailedUpdateCopy(path) is not { } backup)
        {
            return false; // a copy put back just now that is itself too new is not offered again: the window says to update
        }

        var aside = SqliteStore.FreeAsidePathFor(SqliteStore.AsidePathFor(path)); // the very name the store will go aside under
        var made = File.GetLastWriteTime(backup);
        if (!Confirm($"{UiText.StoreNewerRestore}\n{backup}\n{UiText.StoreBackupMade(made)}\n\n{UiText.StoreNewerRestoreQuestion}\n{aside}", UiText.Title))
        {
            _restoreOffer = RestoreOffer.Declined;
            return false;
        }

        try
        {
            var setAside = SqliteStore.RestoreBackup(path, backup, aside);
            Log($"{UiText.StoreRestored}: {backup} ({UiText.StoreSetAside}: {setAside})");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _restoreOffer = RestoreOffer.Failed;
            Fail(e);
            return false;
        }
    }

    private void Resolve(StoredPayment payment, bool onServer, Action? then = null)
    {
        if (Confirm(onServer ? UiText.ResolveAcceptedConfirm : UiText.ResolveRejectedConfirm, onServer ? UiText.ResolveAccepted : UiText.ResolveRejected))
        {
            Declare(s => s.Submitter.Resolve(payment.Id, onServer), $"{payment.LineNumber}: {(onServer ? UiText.ResolveAccepted : UiText.ResolveRejected)}");
            then?.Invoke();
        }
    }

    /// <summary>The history dialog of a key, wired to the window: a resolve asked there goes through the same
    /// confirmation and store call as the grid's, then the dialog reads the versions again.</summary>
    internal HistoryDialog CreateHistory(DeclaredLine line)
    {
        if (_services is null)
        {
            throw new InvalidOperationException("No store is open.");
        }

        var dialog = new HistoryDialog(_services, line);
        DialogLayout.Keep(dialog, _settings, "history");
        dialog.ResolveRequested += (version, onServer) => Resolve(version, onServer, dialog.Reload);
        return dialog;
    }

    private void ShowHistory(DeclaredLine line)
    {
        if (_services is null || _view is null || _busy)
        {
            return;
        }

        using var dialog = CreateHistory(line);
        dialog.ShowDialog(this);
        ReloadView();
    }

    // ---------------------------------------------------------------- the declaration

    private void PresentDeclaration()
    {
        if (_services is null || _view is null)
        {
            _declaration.Present(null, [], []);
            return;
        }

        try
        {
            _declaration.Present(_view, _services.Declarer.Lines(_view.Period.Id), _services.Store.Submissions(_view.Period.Id));
        }
        catch (Exception e)
        {
            Fail(e);
            _declaration.Present(_view, [], []);
        }
    }

    /// <summary>A question answered Yes or No, where No is an answer of its own and not a way out.</summary>
    private bool AskYesNo(string question, string title, MessageBoxIcon icon = MessageBoxIcon.Question) =>
        Confirming is { } answer ? answer(question, title) : MessageBox.Show(this, question, title, MessageBoxButtons.YesNo, icon) == DialogResult.Yes;

    private bool Confirm(string question, string title) =>
        Confirming is { } answer ? answer(question, title) : MessageBox.Show(this, question, title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;

    /// <summary>A short store action on the declaration side, logged under its name, the view reloaded.</summary>
    private void Declare(Action<AppServices> action, string name)
    {
        if (_services is null || _view is null || _busy)
        {
            return;
        }

        try
        {
            action(_services);
            Log(name);
        }
        catch (Exception e)
        {
            Fail(e);
        }

        ReloadView();
    }

    /// <returns>Whether the lines were built: false when nothing was built (the month not editable, the card not settled, a
    /// refusal, a failure), which "Loobu parandamisest" stops on.</returns>
    private async Task<bool> BuildLinesAsync()
    {
        if (_services is null || _view is null || !Editable)
        {
            return false;
        }

        if (!SettleCard())
        {
            return false;
        }

        var services = _services;
        var periodId = _view.Period.Id;
        var mode = DeclarationMode;
        var built = false;
        await RunBusyAsync(async () =>
        {
            BuildReport report;
            try
            {
                report = await Task.Run(() => services.Declarer.Build(periodId, mode));
            }
            catch (DeclareException e) when (e.Code == PeriodDeclarer.ModeChanged)
            {
                // the month is on the server in the other cut: said in the accountant's words, with the way out; the log keeps
                // the Core's text beside it, as Fail does (decision 242)
                var said = UiText.DeclareRefused(e) ?? UiText.DeclareModeRefused;
                Log($"{UiText.BuildLines}: {said} ({e.Message})");
                Inform(said, UiText.BuildLines);
                return;
            }
            catch (DeclareException e) when (e.Code == PeriodDeclarer.RunStale)
            {
                // a file linked or unlinked after the search: the lines would miss what the search never saw
                var said = UiText.DeclareRefused(e) ?? UiText.RunStaleRefused;
                Log($"{UiText.BuildLines}: {said} ({e.Message})");
                Inform(said, UiText.BuildLines);
                return;
            }
            catch (DeclareException e) when (e.Code == PeriodDeclarer.RatesMissing)
            {
                // a year this version has no rates for: said, never computed with another year's figures
                var said = UiText.DeclareRefused(e) ?? UiText.RatesMissing;
                Log($"{UiText.BuildLines}: {said} ({e.Message})");
                Inform(said, UiText.BuildLines);
                return;
            }

            built = true;
            Log($"{UiText.BuildLines} ({(mode == Core.Declare.DeclarationMode.TotalsPerType ? UiText.ModeTotals : UiText.ModeEach)}): {report.Count(LineChange.New)} uut, {report.Count(LineChange.Replaced)} asendatud, {report.Count(LineChange.Changed)} muudatust (M), {report.Count(LineChange.Cancelled)} tühistust (T), {report.Count(LineChange.Kept)} jäi, {report.Count(LineChange.Deleted)} kustutatud");
            if (report.CustomRules.InForce is { Count: > 0 } rules)
            {
                Log("   " + UiText.CustomRulesInForceText(rules, report.CustomRulesGroup)); // once a build: the company's own rules the lines were computed with
            }
            foreach (var person in report.Persons)
            {
                if (person.PersonId is null && person.Name.Length == 0 && person.Lines.Count > 0)
                {
                    Log($"   {UiText.NoPerson}:"); // lines retired whose person built nothing this month
                }
                else if (person.Lines.Count > 0 || person.Notes.Count > 0)
                {
                    var month = person.MinimumDue > 0 ? $"; SM miinimum {UiText.Money(person.MinimumDue)} (osa {person.MinimumShare:0.##}), puudujääk {UiText.Money(person.MinimumShortfall)}" : "";
                    Log($"   {person.Name}: maksuvaba {UiText.Money(person.ExemptionOffered)} → üle {UiText.Money(person.ExemptionLeft)}{month}");
                    if (person.WorkAbilityReductionOffered > 0m)
                    {
                        Log($"      {UiText.WorkAbilityMonthText(person)}"); // where the minimum's month is said, the state's part is too
                    }
                }

                foreach (var line in person.Lines)
                {
                    Log($"      {line.Key} {UiText.ActionText(line.Action)} {UiText.ChangeText(line.Change)} — {Core.Report.ReportText.SourceText(line.Source)}{(line.Note is null ? "" : $" ({UiText.LineNoteText(line.Note)})")}");
                }

                // the build's notes in Estonian, the code verbatim before each (decision 46); one not worded in the Core's English
                foreach (var note in person.Notes)
                {
                    Log("      " + UiText.BuildNoteLine(note));
                }
            }

            foreach (var note in report.Notes)
            {
                Log("   " + UiText.BuildNoteLine(note));
            }
        });
        ReloadView();
        return built;
    }

    /// <summary>"Loobu parandamisest": the lines built first, as "Koosta read" builds them, so a review changed since the
    /// reopen is checked against the server; the period is Confirmed again only when no draft is left (the fifth audit,
    /// item 8).</summary>
    private async Task UndoReopenAsync()
    {
        if (_services is null || _view is null || _busy || !Confirm(UiText.UndoReopenConfirm, UiText.UndoReopen))
        {
            return;
        }

        if (!await BuildLinesAsync())
        {
            return;
        }

        if (_services is null || _view is null)
        {
            return;
        }

        try
        {
            var periodId = _view.Period.Id;
            _services.Submitter.UndoReopen(periodId);
            Log(UiText.UndoReopenDone(_services.Store.Periods(_view.Period.CompanyId).First(p => p.Id == periodId).State));
        }
        catch (DeclareException e) when (e.Code == PeriodSubmitter.LinesPending)
        {
            var exportedOnly = e.Subject == nameof(PeriodState.Exported); // never marked uploaded: nothing is known to be in e-MTA
            Log($"{UiText.UndoReopen}: {UiText.UndoReopenDraftsLog(e.DraftLines, exportedOnly)} ({e.Message})");
            Inform(UiText.UndoReopenHasDrafts(e.DraftLines.Count, exportedOnly), UiText.UndoReopen);
        }
        catch (Exception e)
        {
            Fail(e);
        }

        ReloadView();
    }

    private async Task ExportAsync()
    {
        if (_services is null || _view is null)
        {
            return;
        }

        if (_personPanel.IsDirty)
        {
            if (ResolveDirtyPanel() == Unsaved.Kept) // the card's edits are in the export or dropped, never saved into a locked month after it
            {
                return; // or kept on the card: nothing is exported
            }

            ReloadView(); // the card and the grids show what the store holds, whichever way it went — even if the export stops here
            if (_services is null || _view is null)
            {
                return;
            }
        }

        if (_view.Editable && _view.RunIsStale)
        {
            // a file linked or unlinked after the search: the drafts miss (or double) payments, whatever the build would say
            Log($"{UiText.Export}: {UiText.RunStale}");
            Inform(UiText.RunStaleExport, UiText.Export);
            return;
        }

        // The lines are those "Koosta read" made: a review changed after it (a card, a type, a link) would not be in them.
        var checkServices = _services;
        var checkPeriod = _view.Period.Id;
        var mode = DeclarationMode;
        var draftsCut = checkServices.Declarer.DraftsCut(checkPeriod);
        if (draftsCut is { } cut && cut != mode)
        {
            // the Seaded cut switched after "Koosta read": the drafts are of the other cut — said as such, not as a review change
            Log($"{UiText.Export}: {(cut == Core.Declare.DeclarationMode.TotalsPerType ? UiText.ModeTotals : UiText.ModeEach)} → {(mode == Core.Declare.DeclarationMode.TotalsPerType ? UiText.ModeTotals : UiText.ModeEach)}");
            if (!Confirm(UiText.CutChangedSinceBuild, UiText.Export))
            {
                return;
            }
        }

        // the review's own changes are checked in the drafts' own cut, whatever Seaded says now
        var checkMode = draftsCut ?? mode;
        bool? current = null;
        await RunBusyAsync(async () => current = await Task.Run(() => checkServices.Declarer.DraftsCurrent(checkPeriod, checkMode)));
        if (current is null)
        {
            Log(UiText.ReviewNotChecked);
        }
        else if (current == false && !Confirm(UiText.ReviewChangedSinceBuild, UiText.Export))
        {
            return;
        }

        if (_services is null || _view is null)
        {
            return;
        }

        if (_view.Editable && _view.MarkedButLeftOut is { Count: > 0 } leftOut)
        {
            // payments marked to declare that the review refuses (or holds with their type): the file goes without them.
            // A question, nothing blocked — the rest of the month may be filed on time while one card waits (decision 239)
            var leftOutSum = Core.Review.Undeclared.SumOf(leftOut);
            Log($"{UiText.Export}: {UiText.MarkedButLeftOutLog(leftOut.Count, leftOutSum)}");
            if (!Confirm(UiText.MarkedButLeftOutAtExport(leftOut.Count, leftOutSum), UiText.Export))
            {
                return;
            }
        }

        if (ChooseFolder(UiText.ExportFolder) is not { } exportFolder)
        {
            return;
        }

        _settings.ExportFolder = exportFolder;
        SaveSettings();
        IReadOnlyDictionary<Core.Model.Section, string>? reasons = null;
        if (_services.Submitter.NeedsCorrectionReason(_view.Period.Id))
        {
            // one reason for each section the file will carry (decision 154)
            using var dialog = new CorrectionReasonDialog(_services.Submitter.DraftSections(_view.Period.Id));
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            reasons = dialog.Reasons;
        }

        var services = _services;
        var periodId = _view.Period.Id;
        var folder = exportFolder;
        ExportResult? result = null;
        await RunBusyAsync(async () =>
        {
            result = await Task.Run(() => services.Submitter.Export(periodId, folder, reasons));
            Log($"{UiText.Export}: {result.Path} ({result.Lines} rida, uniqueID {result.Submission.UniqueId})");
        });
        ReloadView();
        if (result is not null)
        {
            using var checklist = new ChecklistDialog(result);
            checklist.ShowDialog(this);
        }
    }

    /// <summary>The report-details workbook into a folder of the accountant's choosing (the XML's folder is offered),
    /// built off the UI thread under the busy state like the other store runs; the panel's edits saved first so the
    /// workbook shows what the grid shows.</summary>
    private async Task ExportReportAsync()
    {
        if (_services is null || _view is null || _busy)
        {
            return;
        }

        if (_personPanel.IsDirty)
        {
            if (ResolveDirtyPanel() == Unsaved.Kept)
            {
                return; // the edits stay on the card; no report is written
            }

            ReloadView(); // whichever way it went, the grid shows what the store holds before the folder is asked
            if (_services is null || _view is null)
            {
                return;
            }
        }

        if (_view.Editable && _view.RunIsStale)
        {
            // the search did not see every linked file (or there was none): the workbook would miss payments — said, the accountant decides
            Log($"{UiText.ExportReport}: {UiText.RunStale}");
            if (!Confirm(UiText.RunStaleReport, UiText.ExportReport))
            {
                return;
            }
        }

        if (ChooseFolder(UiText.ReportFolder) is not { } folder)
        {
            return;
        }

        _settings.ExportFolder = folder;
        SaveSettings();
        var services = _services;
        var periodId = _view.Period.Id;
        ReportExportResult? result = null;
        await RunBusyAsync(async () =>
        {
            result = await Task.Run(() =>
            {
                var book = services.Reports.Build(periodId);
                return ReportWriter.Write(book, folder);
            });
            Log($"{UiText.ExportReport}: {result.Path} ({result.Sheets} lehte)");
        });
        ReloadView();
        if (result is not null && AskYesNo($"{UiText.ReportSaved}\n{result.Path}\n\n{UiText.OpenFolderQuestion}", UiText.ExportReport, MessageBoxIcon.Information))
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{result.Path}\"") { UseShellExecute = true });
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Fail(e);
            }
        }
    }

    private void Withdraw(Submission submission)
    {
        if (Confirm(UiText.WithdrawConfirm, UiText.Withdraw))
        {
            Core.Declare.WithdrawnFile? file = null;
            Declare(s => file = s.Submitter.Withdraw(submission.Id, _settings.ExportFolder), $"{UiText.Withdraw}: {submission.FileName}");
            if (file is not null)
            {
                Log(UiText.WithdrawnFileNote(file)); // what became of the file written: set aside, or left where a mistaken upload could find it
            }
        }
    }

    private void MarkConfirmed()
    {
        if (_services is null || _view is null || _busy)
        {
            return;
        }

        try
        {
            _services.Submitter.MarkConfirmed(_view.Period.Id);
            Log(UiText.MarkConfirmed);
        }
        catch (DeclareException e) when (e.Code == PeriodSubmitter.LinesPending && e.DraftLines.Count > 0)
        {
            // drafts never sent: a force would not pass them, so no question — said, in Estonian (decision 183)
            Log($"{UiText.Problem}: {UiText.ConfirmRefused(e)}");
            Warn(UiText.ConfirmRefused(e), UiText.MarkConfirmed);
        }
        catch (DeclareException e) when (e.Code == PeriodSubmitter.LinesPending)
        {
            if (AskYesNo(UiText.ConfirmRefused(e) + Environment.NewLine + Environment.NewLine + UiText.ConfirmForce, UiText.MarkConfirmed))
            {
                try
                {
                    _services.Submitter.MarkConfirmed(_view.Period.Id, force: true);
                    Log(UiText.MarkConfirmed);
                }
                catch (Exception inner)
                {
                    Fail(inner);
                }
            }
        }
        catch (Exception e)
        {
            Fail(e);
        }

        ReloadView();
    }

    private async Task ReadFeedbackAsync(Submission submission)
    {
        if (_services is null || _view is null)
        {
            return;
        }

        // a report carries no uniqueID: the accountant names the file it answers
        if (!Confirm($"{UiText.ApplyReportTo} {submission.FileName} ({submission.CreatedAt.ToLocalTime():dd.MM.yyyy HH:mm})?", UiText.ReadFeedback))
        {
            return;
        }

        string? chosen;
        if (ChoosingFeedback is { } choose)
        {
            chosen = choose();
        }
        else
        {
            using var dialog = new OpenFileDialog { Filter = UiText.FeedbackFilter, InitialDirectory = _settings.ExportFolder ?? "" };
            chosen = dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
        }

        if (chosen is not { } path)
        {
            return;
        }

        if (!SettleCard()) // before the report is read into the store
        {
            return;
        }

        var services = _services;
        await RunBusyAsync(async () =>
        {
            var outcomes = await Task.Run(() => services.Submitter.ReadFeedback(submission.Id, path));
            foreach (var outcome in outcomes)
            {
                Log(outcome.Confirmation is { } confirmation
                    ? UiText.ConfirmationReportLine(outcome.Source, confirmation)
                    : $"{UiText.ReadFeedback} {outcome.Source}: {outcome.Recorded} rida; {string.Join(", ", outcome.Statuses.Select(kv => $"{UiText.PaymentStatusText(kv.Key)} {kv.Value}"))}");
                if (outcome.RefusedOverLines.Count > 0)
                {
                    Log("   " + UiText.RefusedOverNote(outcome.RefusedOverLines)); // the server still holds the earlier version (decision 205)
                }

                foreach (var general in outcome.General)
                {
                    Log("   " + UiText.GeneralText(general)); // a finding about the file or a section, on no line
                }
            }
        });
        ReloadView();
    }

    private bool Editable => _view?.Editable == true;

    private bool HasCompany => _services is not null && _companyBox.SelectedItem is Choice;

    private Company? SelectedCompany => _services is not null && _companyBox.SelectedItem is Choice c ? _services.Store.FindCompany(c.Value) : null;

    private ReviewPerson? SelectedPerson => _personsGrid.CurrentRow?.Tag as ReviewPerson;

    private ReviewPayment? SelectedPayment => _paymentsGrid.CurrentRow?.Tag as ReviewPayment;

    private static PaymentKey? KeyOf(ReviewPayment? payment) => payment is null ? null : PaymentKey.Of(payment);

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // the card's width and the persons grid's height as they were left, else the defaults
        _outer.SplitterDistance = WindowLayout.Distance(_settings.CardWidth is { } card ? _outer.Width - _outer.SplitterWidth - card : null,
            Math.Max(400, _outer.Width - 440), _outer.Width, _outer.SplitterWidth, LeastPanel);
        _grids.SplitterDistance = WindowLayout.Distance(_settings.PersonsGridHeight, Math.Max(120, _grids.Height / 3), _grids.Height, _grids.SplitterWidth, LeastPanel / 2);
        // a fixed panel keeps its size only while it fits: a shorter or narrower window never pushes the other panel and
        // the splitter out of sight
        _outer.SizeChanged += (_, _) => FitSplitter(_outer, LeastPanel);
        _grids.SizeChanged += (_, _) => FitSplitter(_grids, LeastPanel / 2);
        var path = _storeOverride ?? _settings.StorePath;
        if (path is not null && File.Exists(path))
        {
            OpenStore(path);
        }
        else
        {
            if (path is not null)
            {
                // a moved or renamed store is never replaced by a silent empty one
                Log($"{UiText.StoreMissing} {path}");
            }

            AskForMissingStore(path);
        }

        // the release folder is asked once the window is up, off the UI thread, never holding it
        BeginInvoke(async () => await CheckForUpdatesAsync(manual: false));
    }

    /// <summary>The least a panel of a splitter keeps when the layout is restored.</summary>
    private const int LeastPanel = 160;

    /// <summary>The window's last state that was not minimized: what it comes back to, kept when it is closed minimized.</summary>
    private FormWindowState _lastShownState = FormWindowState.Normal;

    private void TrackShownState()
    {
        if (WindowState != FormWindowState.Minimized)
        {
            _lastShownState = WindowState;
        }
    }

    /// <summary>Moves a splitter back inside its container when the container got too small for the fixed panel; left
    /// alone while minimized or while the container is too small for both panels' least.</summary>
    private void FitSplitter(SplitContainer split, int least)
    {
        var length = split.Orientation == Orientation.Vertical ? split.Width : split.Height;
        if (WindowState == FormWindowState.Minimized || length <= 2 * least + split.SplitterWidth)
        {
            return;
        }

        var fitted = WindowLayout.Distance(split.SplitterDistance, split.SplitterDistance, length, split.SplitterWidth, least);
        if (fitted != split.SplitterDistance)
        {
            split.SplitterDistance = fitted;
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        TrackShownState();
    }

    /// <summary>The window's size and place and its splitters, into the settings (saved with them): the normal size of a
    /// maximized window; nothing of the splitters from a minimized one, whose panels have no size.</summary>
    private void KeepLayout()
    {
        TrackShownState();
        var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        if (bounds.Width > 0 && bounds.Height > 0)
        {
            (_settings.WindowX, _settings.WindowY, _settings.WindowWidth, _settings.WindowHeight) = (bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }

        _settings.WindowMaximized = _lastShownState == FormWindowState.Maximized; // a minimized window comes back as it was before
        if (WindowState != FormWindowState.Minimized)
        {
            _settings.CardWidth = _outer.Width - _outer.SplitterDistance - _outer.SplitterWidth;
            _settings.PersonsGridHeight = _grids.SplitterDistance;
        }
    }

    private void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (_busy)
        {
            e.Cancel = true;
            _lookups?.Cancel();
            Inform(UiText.BusyClosing, UiText.Title);
            return;
        }

        if (!_handedOver && !SettleCard())
        {
            e.Cancel = true; // the edits stay on the card, the window open
            return;
        }

        if (!_handedOver)
        {
            KeepLayout();
            SaveSettings();
        }

        // a window closed by hand while its first check still ran was running all the same: the copy that installed
        // it must not take the silence for a failed start
        StartupFinished(true);

        _services?.Dispose();
        _services = null;
    }

    // ---------------------------------------------------------------- the store, the company, the period

    private void OpenStoreDialog(bool create)
    {
        if (ChooseStoreFile(create) is { } path)
        {
            OpenChosenStore(path);
        }
    }

    /// <summary>The store file the accountant names in the open or the create file dialog; null when it is cancelled.</summary>
    private string? ChooseStoreFile(bool create)
    {
        if (ChoosingStoreFile is { } choose)
        {
            return choose(create);
        }

        if (create)
        {
            using var dialog = new SaveFileDialog { Filter = UiText.StoreFilter, FileName = "SatellesTSD.db", OverwritePrompt = false };
            return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
        }

        using var open = new OpenFileDialog { Filter = UiText.StoreFilter, CheckFileExists = true };
        return open.ShowDialog(this) == DialogResult.OK ? open.FileName : null;
    }

    /// <summary>The start without its store: what went wrong said in words, and the ways on to choose from, in place of a
    /// file dialog that opens with no word of why. No store named yet (the first start): open one, create one, or go on
    /// without. A store named that is not there (moved, renamed, deleted, or on a network drive not yet connected): try
    /// again — opened when it is there now, else said again —, find it, create one, or go on without. A file dialog
    /// cancelled comes back here; going on without leaves the window with no store and the remembered path as it was, so
    /// the next start looks for the same file (the Andmebaas menu still opens one). A file found or chosen that cannot be
    /// opened (no store, a damaged one, a locked one) comes back here too once its error is said — except a store a newer
    /// version made, which says itself what to do.</summary>
    private void AskForMissingStore(string? missing)
    {
        var again = false;
        var unopened = false; // tried again, and the file was there but would not open
        while (true)
        {
            var text = missing is null ? UiText.NoStoreChosen : unopened ? UiText.StoreNotOpened(missing) : UiText.StoreNotFound(missing, again);
            IReadOnlyList<string> choices = missing is null
                ? [UiText.StoreOpenChoice, UiText.StoreCreate, UiText.StoreContinueWithout]
                : [UiText.StoreTryAgain, UiText.StoreFind, UiText.StoreCreate, UiText.StoreContinueWithout];
            var chosen = Choose(text, UiText.StoreMissingTitle, choices);
            var choice = chosen >= 0 && chosen < choices.Count ? choices[chosen] : UiText.StoreContinueWithout;
            if (choice == UiText.StoreTryAgain)
            {
                if (File.Exists(missing))
                {
                    if (OpenStore(missing!)) // as the start would have: a one-off stays a one-off
                    {
                        return;
                    }

                    unopened = true;
                    continue;
                }

                again = true;
                unopened = false;
                continue;
            }

            if (choice == UiText.StoreOpenChoice || choice == UiText.StoreFind || choice == UiText.StoreCreate)
            {
                if (ChooseStoreFile(create: choice == UiText.StoreCreate) is { } path && OpenStore(path, chosen: true))
                {
                    return;
                }

                continue; // cancelled, or the file would not open: back to the question, never to a window that says nothing
            }

            return; // on without a store
        }
    }

    /// <summary>Opens a store as the dialog's choice does: remembered from here on. The dialog itself is modal; a test
    /// comes in here.</summary>
    internal void OpenChosenStore(string path) => OpenStore(path, chosen: true);

    /// <param name="chosen">The accountant chose the store in the window: it is remembered from here on, a one-off start's
    /// store no longer standing in the way.</param>
    /// <returns>Whether nothing more is to be asked: the store opened, the card's edits were kept in its way, or the store is a
    /// newer version's (said in its own words); false when the file would not open.</returns>
    private bool OpenStore(string path, bool chosen = false)
    {
        CommitPendingNote(); // a note being typed goes to the store it was typed for, before that store closes
        if (!SettleCard()) // against the store it was typed for, before that store closes
        {
            return true;
        }

        // another store is opened before the one in hand is let go of: a file that cannot be opened leaves the window
        // as it was — the store, the company, the month, the grids (decision 149). The same file again (and no store in
        // hand) goes the old way round: one file is not opened twice.
        var inHand = _services;
        var another = inHand is not null && !FileIdentity.Same(path, inHand.StorePath);
        if (!another)
        {
            _lookups?.Cancel();
            inHand?.Dispose();
            _services = null;
            _view = null;
            _period = null;
        }

        AppServices opened;
        try
        {
            opened = ServicesFactory?.Invoke(path) ?? new AppServices(path);
        }
        catch (Exception e) when (OfferStoreRestore(path, e))
        {
            _restoredNow = true;
            try
            {
                return OpenStore(path, chosen); // the copy put back opens as this build's
            }
            finally
            {
                _restoredNow = false;
            }
        }
        catch (Exception e)
        {
            var newer = SqliteStore.IsNewerThanThisBuild(e);
            if (newer)
            {
                // a newer version of the program upgraded the store, said in the accountant's words: this copy is to be
                // updated — or, after the update that failed here, the copy is there to go back to (declined just now);
                // a restore that could not be done has said why itself
                Log($"{UiText.Problem}: {e.Message}");
                if (_restoreOffer != RestoreOffer.Failed)
                {
                    Inform(_restoreOffer == RestoreOffer.Declined ? UiText.StoreNewerDeclined : UiText.StoreNewerUpdate, UiText.Title);
                }

                _restoreOffer = RestoreOffer.NotOffered;
            }
            else
            {
                if (!chosen)
                {
                    // the new version an update started cannot open the store the old one could: it ends, so the old one
                    // puts itself back rather than handing over to a copy without its store (decision 178) — the failure
                    // written to viga.log
                    Program.EndFailedStart(e);
                }

                Fail(e);
            }

            if (!another)
            {
                _storeLabel.Text = UiText.NoStore;
                FillCompanies();
            }
            else
            {
                ReloadView(); // the store in hand shown afresh: a card settled on the way (saved or dropped) and the grids agree with it
            }

            return newer; // a newer version's store has said what to do; any other is asked about again where there is a question
        }

        if (another)
        {
            _lookups?.Cancel();
            inHand!.Dispose();
            _view = null;
            _period = null;
        }

        Updater.ForgetStoreCopy(ExePath, path, SqliteStore.SchemaVersion); // opened by a build older than a failed update's upgrade: that episode is over
        _services = opened;
        _services.Workspace.TotalsPerType = _settings.DeclareTotalsPerType;
        _services.Workspace.TwoContracts = _services.Declarer.TwoContracts = _settings.TwoContractsRule;

        _storeLabel.Text = path;
        if (chosen)
        {
            _oneOff = false; // chosen in the window: remembered again, with the company and the month shown in it
        }

        _settings.StorePath = path;
        SaveSettings();
        _personPanel.LookupsAvailable = _services.Pipeline.HasLookups;
        FillCompanies();
        return true;
    }

    private void FillCompanies()
    {
        _filling = true;
        _companyBox.Items.Clear();
        if (_services is not null)
        {
            foreach (var company in _services.Store.Companies())
            {
                _companyBox.Items.Add(new Choice(company.RegistryCode, $"{company.Name} ({company.RegistryCode})"));
            }
        }

        // the company last shown, else the first; none when the accountant closed the company (an empty setting)
        var wanted = Choice.IndexOf(_companyBox.Items.Cast<Choice>(), _settings.LastCompany);
        _companyBox.SelectedIndex = _companyBox.Items.Count == 0 || _settings.LastCompany is "" ? -1 : Math.Max(0, wanted);
        _filling = false;
        if (_companyBox.Items.Count == 0 && _services is not null)
        {
            Log(UiText.NoCompany);
        }
        else if (_companyBox.SelectedIndex < 0 && _services is not null)
        {
            Log(UiText.CompanyClosedHint); // closed earlier (also in another store): said, so that the empty window is no riddle
        }

        FillPeriods();
        ReloadView();
    }

    private void FillPeriods()
    {
        _filling = true;
        var today = DateTime.Today;
        var previous = today.AddMonths(-1);
        var periods = SelectedCompany is { } company && _services is not null ? _services.Store.Periods(company.Id) : [];
        var year = _settings.LastYear ?? previous.Year;
        var month = _settings.LastMonth ?? previous.Month;
        // the years go back to the company's oldest period, two years back, or the month last chosen — whichever is
        // earliest — so the month chosen before a switch of company is still there after it
        var firstYear = Math.Min(Math.Min(periods.Count == 0 ? today.Year - 2 : periods.Min(p => p.Year), today.Year - 2), year);
        _yearBox.Items.Clear();
        for (var y = firstYear; y <= today.Year + 1; y++)
        {
            _yearBox.Items.Add(y.ToString(CultureInfo.InvariantCulture));
        }

        _monthBox.Items.Clear();
        for (var m = 1; m <= 12; m++)
        {
            _monthBox.Items.Add(m.ToString("00", CultureInfo.InvariantCulture));
        }

        _yearBox.SelectedIndex = Math.Clamp(year - firstYear, 0, _yearBox.Items.Count - 1);
        _monthBox.SelectedIndex = Math.Clamp(month - 1, 0, 11);
        _filling = false;
    }

    private (int Year, int Month)? SelectedPeriod =>
        _yearBox.SelectedItem is string y && _monthBox.SelectedItem is string m
            ? (int.Parse(y, CultureInfo.InvariantCulture), int.Parse(m, CultureInfo.InvariantCulture))
            : null;

    /// <summary>The period row of the month shown, created only now: looking at a month creates nothing.</summary>
    private Period? EnsurePeriod()
    {
        if (_period is not null)
        {
            return _period;
        }

        if (_services is null || SelectedCompany is not { } company || SelectedPeriod is not { } key)
        {
            return null;
        }

        try
        {
            _period = _services.Store.GetOrCreatePeriod(company.Id, key.Year, key.Month);
        }
        catch (Exception e)
        {
            Fail(e); // said in the window, not the crash handler's; the callers stop on null
            return null;
        }

        return _period;
    }

    /// <summary>The declaration's cut, as the settings keep it.</summary>
    private Core.Declare.DeclarationMode DeclarationMode => _settings.DeclareTotalsPerType ? Core.Declare.DeclarationMode.TotalsPerType : Core.Declare.DeclarationMode.PerPayment;

    /// <summary>The Seaded menu's toggle: kept in the settings at once, shown as the check mark, said in the log. The
    /// lines follow at the next "Koosta read".</summary>
    private void SetDeclarationMode(bool totals)
    {
        if (_settings.DeclareTotalsPerType == totals)
        {
            return;
        }

        _settings.DeclareTotalsPerType = totals;
        SaveSettings();
        ShowDeclarationMode();
        if (_services is not null)
        {
            _services.Workspace.TotalsPerType = totals;
            ReloadView(); // the persons' undeclared income follows the cut (a refused payment holds its type)
        }

        Log($"{UiText.DeclareModeChanged} {(totals ? UiText.ModeTotals : UiText.ModeEach)} ({UiText.BuildLines})");
    }

    /// <summary>The Seaded menu's two-contracts rule (decision 209): kept in the settings at once, shown as the check mark,
    /// said in the log; the review follows at once, the lines at the next "Koosta read".</summary>
    private void SetTwoContracts(Core.Review.TwoContractsRule rule)
    {
        if (_settings.TwoContractsRule == rule)
        {
            return;
        }

        _settings.TwoContractsRule = rule;
        SaveSettings();
        ShowTwoContracts();
        if (_services is not null)
        {
            _services.Workspace.TwoContracts = _services.Declarer.TwoContracts = rule;
            ReloadView();
        }

        Log($"{UiText.TwoContractsChanged} {UiText.TwoContractsText(rule)} ({UiText.BuildLines})");
    }

    /// <summary>Whether the payment's type is the two-contracts rule's own pick: two types in force, no question pending,
    /// and the type the review defaulted to (a type set by hand is the accountant's, not the rule's).</summary>
    private static bool PickedByRule(Core.Review.ReviewPayment payment) =>
        payment.ContractTypes.Count > 0 && payment.TypeCode == payment.DefaultTypeCode && payment.Checks.All(c => c.Code != Core.Review.ReviewChecks.TwoContracts);

    private void ShowTwoContracts()
    {
        var rule = _settings.TwoContractsRule;
        _twoSalaryItem.Checked = rule == Core.Review.TwoContractsRule.SalaryToEmploymentContract;
        _twoAskItem.Checked = rule == Core.Review.TwoContractsRule.Ask;
        _twoLatestItem.Checked = rule == Core.Review.TwoContractsRule.LatestStart;
    }

    /// <summary>The log's default height, in pixels: about nine lines.</summary>
    private const int LogDefaultHeight = 150;

    /// <summary>The Vaade menu's choice: the log at its default height or one line high (the latest line still shown,
    /// the list scrolling to it); kept in the settings at once.</summary>
    private void SetLogOneRow(bool oneRow)
    {
        if (_settings.LogOneRow == oneRow)
        {
            return;
        }

        _settings.LogOneRow = oneRow;
        SaveSettings();
        ShowLogHeight();
    }

    /// <summary>The Vaade menu's choice: the persons grid with or without its columns per source (only "PALK NETO
    /// KOKKU" of the income then); kept in the settings at once, the grid's rows left as they are.</summary>
    private void SetPersonsSalaryOnly(bool salaryOnly)
    {
        _settings.PersonsSalaryOnly = salaryOnly;
        SaveSettings();
        _salaryOnlyItem.Checked = salaryOnly;
        if (salaryOnly && _personsGrid.CurrentCell is { } current && _personsGrid.Columns[current.ColumnIndex].Name.StartsWith("src:", StringComparison.Ordinal)
            && _personsGrid.Columns["total"] is { } total)
        {
            _personsGrid.CurrentCell = _personsGrid.Rows[current.RowIndex].Cells[total.Index]; // the person stays selected
        }

        foreach (DataGridViewColumn column in _personsGrid.Columns)
        {
            if (column.Name.StartsWith("src:", StringComparison.Ordinal))
            {
                column.Visible = !salaryOnly;
            }
        }

        // the search matches the text shown: with the source columns gone or back, the rows shown and the total follow
        if (_personsGrid.Rows.Count > 0)
        {
            Filter(_personsGrid, _personsSearch.Text);
            UpdateSalaryTotal();
        }
    }

    private void ShowLogHeight()
    {
        _logOneRowItem.Checked = _settings.LogOneRow;
        // one line: exactly the list's line and its border; no horizontal scrollbar there, which would cover the line
        // (a long line is cut at the window's edge, and the default height shows it whole)
        _log.HorizontalScrollbar = !_settings.LogOneRow;
        _logPanel.Height = _settings.LogOneRow ? _log.ItemHeight + 2 * SystemInformation.Border3DSize.Height : LogDefaultHeight;
        _log.TopIndex = Math.Max(0, _log.Items.Count - 1);
    }

    private void ShowDeclarationMode()
    {
        _declareTotalsItem.Checked = _settings.DeclareTotalsPerType;
    }

    /// <summary>"Sulge ettevõte": no company shown, so that the next import goes to the employer the files' TÖR export
    /// names (found or created) without the question of switching. The choice stands until a company is chosen.</summary>
    private void CloseCompany()
    {
        if (!HasCompany)
        {
            return;
        }

        if (!SettleCard())
        {
            return;
        }

        _settings.LastCompany = "";
        SaveSettings();
        _filling = true;
        _companyBox.SelectedIndex = -1;
        _filling = false;
        Log(UiText.CompanyClosed);
        FillPeriods();
        ReloadView();
    }

    private void NewCompany()
    {
        if (_services is null)
        {
            return;
        }

        // the card's edits are settled before another company is made and shown, as before any other switch (decision
        // 145): a Cancel leaves the window on the company and the person it was on
        if (_personPanel.IsDirty)
        {
            if (ResolveDirtyPanel() == Unsaved.Kept)
            {
                return;
            }

            ReloadView(); // saved or dropped, the card and the grids show what the store holds before the dialog opens
        }

        using var dialog = new CompanyDialog();
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            if (_services.Store.FindCompany(dialog.RegistryCode) is not null)
            {
                Fail(new InvalidOperationException($"Ettevõte registrikoodiga {dialog.RegistryCode} on juba olemas."));
                return;
            }

            var company = _services.Store.AddCompany(dialog.RegistryCode, dialog.CompanyTitle);
            if (dialog.PayerCodeType is not null || !dialog.WagesPaidFollowingMonth)
            {
                company = company with { PayerCodeType = dialog.PayerCodeType, WagesPaidFollowingMonth = dialog.WagesPaidFollowingMonth };
                _services.Store.UpdateCompany(company);
            }

            Log(UiText.CompanySaved(company.Name, company.RegistryCode, Core.Xbrl.PayerCodes.DescriptionOf(company.RegistryCode, company.PayerCodeType)));
            _settings.LastCompany = company.RegistryCode;
            FillCompanies();
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    /// <summary>The company shown, changed on its card: the name and how the file labels its code (decision 139).</summary>
    private void EditCompany()
    {
        if (_services is null || SelectedCompany is not { } company)
        {
            return;
        }

        using var dialog = new CompanyDialog(company);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            var changed = company with { Name = dialog.CompanyTitle, PayerCodeType = dialog.PayerCodeType, WagesPaidFollowingMonth = dialog.WagesPaidFollowingMonth };
            _services.Store.UpdateCompany(changed);
            Log(UiText.CompanySaved(changed.Name, changed.RegistryCode, Core.Xbrl.PayerCodes.DescriptionOf(changed.RegistryCode, changed.PayerCodeType)));
            if (changed.WagesPaidFollowingMonth != company.WagesPaidFollowingMonth)
            {
                // the month Töötukassa's part is reckoned for moved: the lines built are no longer the month's (decision 267)
                Log($"{UiText.WagesPaidFollowingMonth}: {(changed.WagesPaidFollowingMonth ? UiText.Yes : UiText.No)} ({UiText.BuildLines})");
            }
            FillCompanies();
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    // ---------------------------------------------------------------- the view

    private (int Company, int Year, int Month) _picked = (-1, -1, -1); // the company and the month the view was last loaded for

    /// <summary>Another company, year or month picked: the card's unsaved edits are settled first, and kept edits put
    /// the pickers back where they were — nothing is loaded or remembered for a switch called off (decision 145).</summary>
    private void PeriodPicked(bool company)
    {
        if (_filling)
        {
            return;
        }

        if (!SettleCard())
        {
            _filling = true;
            try
            {
                // the year's and the month's lists are still the old company's: they are rebuilt only after the settling
                _companyBox.SelectedIndex = _picked.Company < _companyBox.Items.Count ? _picked.Company : -1;
                _yearBox.SelectedIndex = _picked.Year < _yearBox.Items.Count ? _picked.Year : -1;
                _monthBox.SelectedIndex = _picked.Month < _monthBox.Items.Count ? _picked.Month : -1;
            }
            finally
            {
                _filling = false;
            }

            return;
        }

        if (company)
        {
            FillPeriods();
        }

        ReloadView();
    }

    private void ReloadView(Guid? keepPerson = null, PaymentKey? keepPayment = null)
    {
        CommitPendingNote(); // a Märkus being typed is saved before the rows go
        if (_busy)
        {
            return; // the store belongs to the run until it ends; the run's end reloads
        }

        _picked = (_companyBox.SelectedIndex, _yearBox.SelectedIndex, _monthBox.SelectedIndex);

        keepPerson ??= SelectedPerson?.PersonId;
        var keepUnmatched = keepPerson is null && SelectedPerson?.IsUnmatched == true;
        keepPayment ??= KeyOf(SelectedPayment);
        _view = null;
        _period = null;
        if (_services is not null && SelectedCompany is { } company && SelectedPeriod is { } key)
        {
            try
            {
                _period = _services.Store.Periods(company.Id).FirstOrDefault(p => p.Year == key.Year && p.Month == key.Month);
                if (_period is not null)
                {
                    _view = _services.Workspace.Load(_period.Id);
                }

                _settings.LastCompany = company.RegistryCode;
                _settings.LastYear = key.Year;
                _settings.LastMonth = key.Month;
                SaveSettings();
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }
        else if (_services is not null && SelectedCompany is null && SelectedPeriod is { } chosen
            && (_settings.LastYear != chosen.Year || _settings.LastMonth != chosen.Month))
        {
            // a month picked while no company is shown is the month a company picked next opens at (decision 185)
            _settings.LastYear = chosen.Year;
            _settings.LastMonth = chosen.Month;
            SaveSettings();
        }

        FillPersons(keepPerson, keepUnmatched);
        PresentDeclaration();
        UpdateState();
        SelectPayment(keepPayment);
    }

    private void FillPersons(Guid? keepPerson, bool keepUnmatched)
    {
        _filling = true;
        var sort = SortOf(_personsGrid);
        _undeclaredTips.Clear();
        _problemTips.Clear();
        _personsGrid.Rows.Clear();
        _personsGrid.Columns.Clear();
        if (_view is null)
        {
            RebuildScopes(null);
            UpdateSalaryTotal();
            _filling = false;
            ShowSelectedPerson();
            return;
        }

        RebuildScopes(_view);
        _personsGrid.Columns.Add(Column("code", UiText.PersonalCode));
        _personsGrid.Columns.Add(Column("last", UiText.LastName));
        _personsGrid.Columns.Add(Column("first", UiText.FirstName));
        var exemption = Column("exemption", UiText.Exemption, money: true);
        exemption.DefaultCellStyle.NullValue = UiText.No; // none applied: "ei", sorted below every amount
        _personsGrid.Columns.Add(exemption);
        foreach (var source in _view.Sources)
        {
            var sourceColumn = Column("src:" + source, source == ReviewWorkspace.ByHandSource ? UiText.ByHand : source, money: true);
            sourceColumn.Visible = !_settings.PersonsSalaryOnly; // the Vaade menu's choice
            _personsGrid.Columns.Add(sourceColumn);
        }

        _personsGrid.Columns.Add(Column("total", UiText.SalaryTotal, money: true));
        _personsGrid.Columns.Add(Column("undeclared", UiText.Undeclared, money: true));
        _personsGrid.Columns.Add(Column("residency", UiText.Residency));
        _personsGrid.Columns.Add(Column("pension", UiText.Pension));
        _personsGrid.Columns.Add(Column("checked", UiText.CheckedOn));
        _personsGrid.Columns.Add(Column("start", UiText.EmploymentStart, date: true));
        _personsGrid.Columns.Add(Column("type", UiText.EmploymentType));
        _personsGrid.Columns.Add(Column("state", UiText.EntryState));
        _personsGrid.Columns.Add(Column("end", UiText.EmploymentEnd, date: true));
        _personsGrid.Columns.Add(Column("pause", UiText.PauseStart, date: true));
        _personsGrid.Columns.Add(Column("pauseEnd", UiText.PauseEnd, date: true));
        _personsGrid.Columns.Add(Column("declaration", UiText.DeclarationLabel));
        _personsGrid.Columns.Add(Column("problems", UiText.Problems));

        DataGridViewRow? keepRow = null; // the row itself, since a sort moves the indexes
        foreach (var person in _view.Persons)
        {
            var values = new List<object?>();
            if (person.IsUnmatched)
            {
                values.AddRange(["", UiText.UnmatchedRow, "", null]);
                values.AddRange(_view.Sources.Select(_ => (object?)null));
                values.AddRange([null, UndeclaredSum(person), "", "", "", null, "", "", null, null, null, "", ProblemCodes(person)]);
            }
            else
            {
                var p = person.Person;
                values.AddRange([person.PersonalCode ?? "", person.LastName, person.FirstName, ExemptionValue(person).Amount]);
                values.AddRange(_view.Sources.Select(s => MoneyOrBlank(person.SalaryBySource.TryGetValue(s, out var sum) ? sum : null)));
                values.Add(person.SalaryTotal);
                values.Add(UndeclaredSum(person));
                values.Add(p is null ? "" : UiText.ResidencyText(p));
                values.Add(p is null ? "" : UiText.PensionText(p));
                values.Add(p is null ? "" : CheckedText(p));
                values.Add(person.Register?.Entry.StartDate?.ToDateTime(TimeOnly.MinValue));
                values.Add(Core.Report.ReportBuilder.EmploymentTypeShown(p, person.Register?.Entry) ?? "");
                values.Add(person.Register?.Entry.State ?? "");
                values.Add(EmploymentEndValue(person.Register));
                values.Add(PausedEntry(person.Register)?.PauseStart?.ToDateTime(TimeOnly.MinValue));
                values.Add(PausedEntry(person.Register)?.PauseEnd?.ToDateTime(TimeOnly.MinValue));
                values.Add(p is null ? "" : UiText.DeclarationShort(p.Declaration));
                values.Add(ProblemCodes(person));
            }

            var index = _personsGrid.Rows.Add(values.ToArray());
            var row = _personsGrid.Rows[index];
            row.Tag = person;
            _undeclaredTips.Set(row, UiText.UndeclaredTip(person.Undeclared));
            _problemTips.Set(row, string.Join(Environment.NewLine, person.Problems.Select(UiText.ProblemLine)));
            if (person.IsUnmatched)
            {
                row.DefaultCellStyle.Font = new Font(_personsGrid.Font, FontStyle.Italic);
                if (person.Undeclared.Count > 0)
                {
                    row.DefaultCellStyle.BackColor = Color.MistyRose;
                }

                row.Cells["exemption"].Style.NullValue = null; // an empty text would count as the default and inherit the column's "ei"
                if (keepUnmatched)
                {
                    keepRow = row;
                }
            }
            else if (person.Undeclared.Any(u => !u.ByChoice))
            {
                row.DefaultCellStyle.BackColor = Color.MistyRose; // income the month declares not, and no one chose so
            }

            else if (person.Problems.Count > 0)
            {
                row.DefaultCellStyle.BackColor = Color.LightYellow;
            }

            if (PausedEntry(person.Register) is { } paused && UiText.PauseTip(paused.PauseReason, paused.PauseEnd) is { Length: > 0 } tip)
            {
                row.Cells["pause"].ToolTipText = tip;
            }

            if (person.Person is null && !person.IsUnmatched)
            {
                row.Cells["exemption"].Style.NullValue = null; // nothing to say of a person the store does not hold
            }
            else if (!person.IsUnmatched && ExemptionValue(person) is { ByCustomRule: true } ruled)
            {
                // the company's rule, not the card, decided the figure: marked as the rules table marks its cells
                var cell = row.Cells["exemption"];
                cell.ToolTipText = UiText.ExemptionByCustomRuleTip(given: ruled.Amount is not null);
                cell.Style.Font = _boldGridFont ??= new Font(_personsGrid.Font, FontStyle.Bold); // one font for every redraw
            }

            if (keepPerson is { } id && person.PersonId == id)
            {
                keepRow = row;
            }
        }

        if (_personsGrid.Rows.Count > 0)
        {
            Resort(_personsGrid, sort);
            Filter(_personsGrid, _personsSearch.Text);
            var target = keepRow is { Visible: true } ? keepRow : _personsGrid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => r.Visible);
            if (target is not null)
            {
                _personsGrid.CurrentCell = target.Cells[0];
            }
        }

        UpdateSalaryTotal();
        _filling = false;
        ShowSelectedPerson();
        if (_view.RowsLeftOut > 0)
        {
            Log(UiText.RowsLeftOut(_view.RowsLeftOut));
        }
    }

    /// <summary>The payments tabs: the person picked, every payment, one tab per category of the run's catalog, the
    /// payments without a category, and the rows the run found more than one category in. Rebuilt only when the
    /// categories changed, the tab picked kept.</summary>
    private void RebuildScopes(ReviewView? view)
    {
        var wanted = new List<(string Text, Scope Tag)> { (UiText.ScopeSelectedPerson, new Scope(ScopeSelected, null)), (UiText.ScopeAll, new Scope(ScopeAll, null)) };
        if (view is not null)
        {
            wanted.AddRange(view.Catalog.Categories.Select(c => (c.Name, new Scope(ScopeCategory, c.Name))));
            wanted.Add((Core.Report.ReportText.UnknownCategorySheet, new Scope(ScopeUnknown, null)));
            wanted.Add((UiText.ScopeConflict, new Scope(ScopeConflict, null)));
        }

        var current = _scopeTabs.TabPages.Cast<TabPage>().Select(p => (p.Text, (Scope)p.Tag!)).ToList();
        if (current.SequenceEqual(wanted))
        {
            return;
        }

        var keep = _scopeTabs.SelectedTab?.Tag as Scope;
        _scopeTabs.TabPages.Clear();
        foreach (var (text, tag) in wanted)
        {
            _scopeTabs.TabPages.Add(new TabPage(text) { Tag = tag });
        }

        _scopeTabs.SelectedTab = _scopeTabs.TabPages.Cast<TabPage>().FirstOrDefault(p => Equals(p.Tag, keep)) ?? _scopeTabs.TabPages[0];
    }

    private Scope CurrentScope => _scopeTabs.SelectedTab?.Tag as Scope ?? new Scope(ScopeSelected, null);

    /// <summary>The payments the payments grid shows under the tab picked.</summary>
    private IReadOnlyList<ReviewPayment> ScopedPayments(ReviewPerson? person)
    {
        if (_view is null)
        {
            return [];
        }

        var scope = CurrentScope;
        var all = _view.Persons.SelectMany(p => p.Payments);
        return scope.Kind switch
        {
            ScopeAll => all.ToList(),
            ScopeUnknown => all.Where(p => p.Category is null).ToList(),
            ScopeConflict => all.Where(p => p.ConflictingCategories.Count > 0).ToList(), // settled by hand or not: the tab is where they are checked
            ScopeCategory => all.Where(p => string.Equals(p.Category, scope.Category, StringComparison.OrdinalIgnoreCase)).ToList(),
            _ => person?.Payments ?? [],
        };
    }

    private void FillPayments() => FillPayments(SelectedPerson);

    private DataGridViewRow? _shownRow; // the persons grid's row the events last showed
    private bool _goingBack; // the selection is on its way back to the person whose edits stay on the card: nothing is shown or asked meanwhile

    private void ShowSelectedPerson()
    {
        if (_goingBack)
        {
            return;
        }

        _shownRow = _personsGrid.CurrentRow;
        var person = SelectedPerson;
        FillPayments(person);
        if (_busy && _personPanel.IsDirty)
        {
            // a run holds the store: the typed edits stay on the card, unasked, until the run's reload shows a person again
            return;
        }

        var target = person?.Person;
        var sameAsTyped = _personPanel.IsDirty && _personPanel.PresentedId is { } presented && presented == target?.Id;
        if (!sameAsTyped)
        {
            // what the accountant typed for another person is saved or dropped, never lost in silence — or kept: the
            // selection goes back to that person, the card as typed (after the grid's own event, which this is)
            if (_personPanel.IsDirty)
            {
                switch (ResolveDirtyPanel())
                {
                    case Unsaved.Kept:
                        _goingBack = true;
                        BeginInvoke(ReselectEditedPerson);
                        return;
                    case Unsaved.Saved:
                        BeginInvoke(() => ReloadView());
                        break;
                }
            }

            if (_view is { } view)
            {
                _personPanel.Present(target, Editable && !_busy, view.Period.Year, TaxRates.For(view.Period.Year) ?? _services?.Workspace.Rates ?? TaxRates.Year2026);
            }
            else
            {
                _personPanel.Present(target, Editable && !_busy);
            }
        }

        // the person's rows of the month's register under the card's employment type, whether the card was shown afresh or
        // kept as typed (the rows are the register's, not the card's; decision 270)
        // marked is the row the persons grid reads the month's state and dates from: the one covering the month, else the latest
        var monthHasRegister = _view is { } month && (month.StoredRun?.TorSheetId is not null || month.Persons.Any(p => p.Register is not null));
        _personPanel.ShowRegister(target?.Id, target is null ? [] : person?.Register?.Entries ?? [], target is null ? null : person?.Register?.Entry, monthHasRegister);

        _removeLineButton.Enabled = Editable && !_busy && SelectedPayment is { IsByHand: true };
    }

    /// <summary>What became of the card's unsaved edits: saved, dropped on the accountant's word, or kept on the card —
    /// the accountant cancelled, or the save could not happen — in which case the action that asked is called off.</summary>
    internal enum Unsaved
    {
        Saved,
        Dropped,
        Kept,
    }

    /// <summary>Answers the unsaved-card question for a test (Yes, No or Cancel) in place of the message box; takes
    /// precedence over <see cref="Confirming"/>, which answers it Yes or No.</summary>
    internal Func<DialogResult>? AnsweringUnsaved;

    /// <summary>The card's unsaved edits settled before an action goes on: true when the card is clean (nothing typed,
    /// saved, or dropped), false when the edits stay on the card and the action must stop (decision 145).</summary>
    private bool SettleCard() => !_personPanel.IsDirty || ResolveDirtyPanel() != Unsaved.Kept;

    /// <summary>Asks about the panel's unsaved edits: Yes saves them, No drops them, Cancel keeps them on the card. A
    /// save that cannot happen (a field that is no number, the store's refusal) keeps them too: nothing typed is lost
    /// to an error box.</summary>
    private Unsaved ResolveDirtyPanel()
    {
        var answer = AnsweringUnsaved is { } ask ? ask()
            : Confirming is { } hook ? (hook(UiText.UnsavedPerson, UiText.PersonPanel) ? DialogResult.Yes : DialogResult.No)
            : MessageBox.Show(this, UiText.UnsavedPerson, UiText.PersonPanel, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (answer == DialogResult.No || (answer == DialogResult.Yes && _services is null))
        {
            _personPanel.MarkClean(); // dropped on the accountant's word (or no store to save into)
            return Unsaved.Dropped;
        }

        if (answer != DialogResult.Yes || _personPanel.Collect() is not { } edited || !MrrPrefixAccepted(edited))
        {
            return Unsaved.Kept; // cancelled, a field is no number (the card said which), or the MRR code's prefix not stood by: the edits stay
        }

        try
        {
            var person = _services!.Workspace.SavePerson(edited, _personPanel.ConfirmResidency, _personPanel.ConfirmPension, _personPanel.Presented);
            Log($"{UiText.Save}: {person.LastName} {person.FirstName}");
            _personPanel.MarkClean();
            return Unsaved.Saved;
        }
        catch (Exception e)
        {
            Fail(e);
            return Unsaved.Kept;
        }
    }

    /// <summary>The persons grid back on the person whose edits stay on the card, after a selection change was called off.</summary>
    private void ReselectEditedPerson()
    {
        try
        {
            DataGridViewRow? Find() => _personPanel.PresentedId is { } id
                ? _personsGrid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => r.Tag is ReviewPerson { Person.Id: var personId } && personId == id)
                : null;
            var row = Find();
            if (row is { Visible: false })
            {
                // the search hid the person being edited: the search goes, so the grid, the payments and the card are
                // one person's again (the filter's own row changes ask nothing: the way back is still on)
                _personsSearch.Text = "";
                row = Find();
            }

            if (row is { Visible: true } && !ReferenceEquals(row, _personsGrid.CurrentRow))
            {
                var column = _personsGrid.CurrentCell?.ColumnIndex is { } current && row.Cells[current].Visible ? current : row.Cells.Cast<DataGridViewCell>().First(c => c.Visible).ColumnIndex;
                _personsGrid.CurrentCell = row.Cells[column];
            }
        }
        finally
        {
            _goingBack = false;
            _shownRow = _personsGrid.CurrentRow;
            FillPayments(); // the payments of the person the grid is on, whichever that is (the row may be filtered away)
            _removeLineButton.Enabled = Editable && !_busy && SelectedPayment is { IsByHand: true };
        }
    }

    private void BuildPaymentColumns()
    {
        _paymentsGrid.Columns.Add(Column("document", UiText.Document));
        _paymentsGrid.Columns.Add(Column("date", UiText.Date, date: true));
        _paymentsGrid.Columns.Add(Column("payee", UiText.PayeeOnStatement));
        _paymentsGrid.Columns.Add(Column("description", UiText.Description));
        _paymentsGrid.Columns.Add(Column(ColAmount, UiText.Amount, money: true));
        _paymentsGrid.Columns.Add(Column("dc", UiText.DebitCredit));
        _paymentsGrid.Columns.Add(Column("currency", UiText.Currency));
        _paymentsGrid.Columns.Add(Column("verdict", UiText.Verdict));
        _paymentsGrid.Columns.Add(new DataGridViewComboBoxColumn { Name = ColCategory, HeaderText = UiText.Category, DisplayMember = nameof(Choice.Text), ValueMember = nameof(Choice.Value), FlatStyle = FlatStyle.Flat, Width = 130 });
        _paymentsGrid.Columns.Add(new DataGridViewComboBoxColumn { Name = ColType, HeaderText = UiText.PaymentType, DisplayMember = nameof(Choice.Text), ValueMember = nameof(Choice.Value), FlatStyle = FlatStyle.Flat, Width = 260 });
        _paymentsGrid.Columns.Add(new DataGridViewCheckBoxColumn { Name = ColDeclare, HeaderText = UiText.Declare, Width = 70 });
        _paymentsGrid.Columns.Add(new DataGridViewComboBoxColumn { Name = ColPerson, HeaderText = UiText.Person, DisplayMember = nameof(Choice.Text), ValueMember = nameof(Choice.Value), FlatStyle = FlatStyle.Flat, Width = 200 });
        _paymentsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = ColNote, HeaderText = UiText.Note, Width = 160 });
        _paymentsGrid.Columns.Add(Column("check", UiText.Check));
        foreach (DataGridViewColumn column in _paymentsGrid.Columns)
        {
            // the columns the accountant edits are not sorted (a pick would move the row under the mouse); the rest sort by a
            // header click — the amount too, whose edit is a question answered first and a reload after (decision 150)
            var editable = column.Name is ColCategory or ColType or ColDeclare or ColPerson or ColNote;
            column.ReadOnly = !editable && column.Name != ColAmount;
            if (editable)
            {
                column.SortMode = DataGridViewColumnSortMode.NotSortable;
            }
        }
    }

    private void FillPayments(ReviewPerson? person)
    {
        _filling = true;
        var sort = SortOf(_paymentsGrid);
        _paymentsGrid.Rows.Clear();
        _checkTips.Clear();
        var payments = ScopedPayments(person);
        if (_view is null || (person is null && CurrentScope.Kind == ScopeSelected))
        {
            _filling = false;
            return;
        }

        // every value a row can hold is in its combo's list, so nothing shows as a blank by mistake
        var categories = new List<Choice> { new("", UiText.Default), new(None, UiText.NoCategory) };
        categories.AddRange(_view.Catalog.Categories.Select(c => new Choice(c.Name, c.Name)));
        categories.AddRange(payments.Select(p => p.Category).OfType<string>().Distinct(StringComparer.Ordinal).Where(c => categories.All(x => x.Value != c)).Select(c => new Choice(c, c)));
        var types = new List<Choice> { new("", UiText.Default) };
        types.AddRange(PaymentTypes.All.Select(t => new Choice(t.Code, $"{t.Code} {t.NameEt}")));
        types.AddRange(payments.Select(p => p.TypeCode).OfType<string>().Distinct(StringComparer.Ordinal).Where(c => types.All(x => x.Value != c)).Select(c => new Choice(c, c)));
        var persons = new List<Choice> { new("", UiText.Default), new(None, UiText.Nobody) };
        persons.AddRange(_view.StorePersons.Select(p => new Choice(p.Id.ToString("N"), $"{p.LastName} {p.FirstName} {p.PersonalCode ?? p.MrrCode ?? ""}".Trim())));
        ((DataGridViewComboBoxColumn)_paymentsGrid.Columns[ColCategory]!).DataSource = categories;
        ((DataGridViewComboBoxColumn)_paymentsGrid.Columns[ColType]!).DataSource = types;
        ((DataGridViewComboBoxColumn)_paymentsGrid.Columns[ColPerson]!).DataSource = persons;

        foreach (var payment in payments)
        {
            var verdict = payment.IsByHand ? UiText.ByHand : payment.VerdictText + (payment.Masks.Length > 0 ? $"  ({payment.Masks})" : "");
            var parts = payment.Checks.Select(c => c.Code).Concat(payment.Flags.Where(f => payment.Checks.All(c => c.Code != f))).ToList();
            if (payment.Candidates.Count > 0)
            {
                parts.Add($"({string.Join(", ", payment.Candidates)})");
            }

            if (payment.ContractTypes.Count > 0)
            {
                // the type was picked by the Seaded rule from two contracts in force that day, or is asked (decision 209)
                parts.Add($"{UiText.TwoContractsNote} {string.Join("/", payment.ContractTypes)}");
            }

            // a "TÖR-väline palgad" row of no type to a person outside the register: said on the row even when it is not
            // ticked (its refusal then stands among the blockers only), with an Estonian tip of what to do
            var outsideTorTip = payment.OutsideTor is { } outside && payment.Blockers.Any(b => b.Code == Core.Review.ReviewChecks.OutsideTor)
                ? UiText.OutsideTorTip(outside == Core.Review.OutsideTorReason.NoRegister) : null;
            if (outsideTorTip is not null && !payment.Declare)
            {
                parts.Add(UiText.OutsideTorNote);
            }

            // notices are shown only: they refuse nothing, colour no row and change no figure
            parts.AddRange(payment.Notices);

            var index = _paymentsGrid.Rows.Add(
                payment.IsByHand ? UiText.ByHand : payment.Reference,
                payment.Date is { } d ? d.ToDateTime(TimeOnly.MinValue) : null,
                payment.Payee,
                payment.Description ?? "",
                payment.AmountText is not null || payment.Flags.Contains(MatchProblem.BadAmount, StringComparer.Ordinal) ? null : payment.Amount,
                UiText.DebitCreditText(payment.Direction, payment.DirectionAssumed),
                payment.Currency ?? "",
                verdict,
                payment.Category ?? None,
                payment.TypeCode ?? "",
                payment.Declare,
                payment.PersonId?.ToString("N") ?? None,
                payment.Note ?? "",
                string.Join("; ", parts));
            var row = _paymentsGrid.Rows[index];
            row.Tag = payment;
            // each refusal by its code in Estonian (the Core's English for one not worded); shown by the grid's own tips,
            // which show a long text whole (the grid's tooltip would cut it)
            _checkTips.Set(row, string.Join(Environment.NewLine, payment.Checks.Select(UiText.RefusalLine)
                .Concat(outsideTorTip is not null && !payment.Declare ? [outsideTorTip] : [])
                .Concat(PickedByRule(payment) ? [UiText.TwoContractsPickedTip(payment.ContractTypes, payment.TypeCode)] : [])
                .Concat(payment.Notices.Select(code => UiText.NoticeTip(payment, code)))));
            if (payment.DirectionAssumed)
            {
                row.Cells["dc"].ToolTipText = UiText.DirectionAssumedTip;
            }

            if (payment.AmountText is not null || payment.Flags.Contains(MatchProblem.BadAmount, StringComparer.Ordinal))
            {
                // an amount that could not be read: its text, else "?", shown in its place and sorted as none
                row.Cells["amount"].Style.NullValue = payment.AmountText ?? UiText.BadAmountMark;
            }

            if (payment.Part > 0)
            {
                row.Cells[ColAmount].ToolTipText = payment.IsPart ? UiText.PartTip(payment.RowAmount ?? 0m) : AmountEditable(payment) ? UiText.OwnShareTip(payment.RowAmount ?? 0m) : UiText.CopyShareTip(payment.RowAmount ?? 0m);
            }

            if (!payment.Declare)
            {
                row.DefaultCellStyle.ForeColor = Color.Gray;
            }
            else if (payment.Checks.Count > 0)
            {
                row.DefaultCellStyle.BackColor = Color.MistyRose;
            }
            else if (payment.Notices.Count > 0)
            {
                row.Cells["check"].Style.BackColor = Color.LightYellow; // a notice, no refusal: only its cell is marked
            }

            if (payment.HasOverride)
            {
                row.Cells[0].Style.Font = new Font(_paymentsGrid.Font, FontStyle.Bold);
            }

            if (payment.Date is null && payment.DateText is { Length: > 0 } dateText)
            {
                row.Cells["date"].Style.NullValue = dateText; // the text the statement had, which no date was read from, shown and searchable, sorted as none
                row.Cells["date"].ToolTipText = dateText;
            }
        }

        _paymentsGrid.ReadOnly = !Editable || _busy;
        Resort(_paymentsGrid, sort);
        Filter(_paymentsGrid, _paymentsSearch.Text);
        _filling = false;
    }

    private void SelectPayment(PaymentKey? key)
    {
        if (key is not { } wanted)
        {
            return;
        }

        foreach (DataGridViewRow row in _paymentsGrid.Rows)
        {
            if (row.Visible && row.Tag is ReviewPayment p && Matches(wanted, p))
            {
                _paymentsGrid.CurrentCell = row.Cells[0];
                return;
            }
        }
    }

    /// <summary>A row's own share by its row (its overlay's line may be new since), a part and a hand line by their own line.</summary>
    private static bool Matches(PaymentKey wanted, ReviewPayment p) =>
        wanted.RowId is { } r && !wanted.IsPart ? p.RowId == r && !p.IsPart : p.LineId is not null && p.LineId == wanted.LineId;

    private void OnPaymentEdited(int rowIndex, int columnIndex)
    {
        if (_filling || rowIndex < 0 || columnIndex < 0 || _services is null || _view is null)
        {
            return;
        }

        var row = _paymentsGrid.Rows[rowIndex];
        if (row.Tag is not ReviewPayment payment)
        {
            return;
        }

        var column = _paymentsGrid.Columns[columnIndex].Name;
        var value = row.Cells[columnIndex].Value;
        var text = value as string;
        try
        {
            switch (column)
            {
                case ColCategory:
                    _services.Workspace.SetCategory(payment, string.IsNullOrEmpty(text) ? payment.DefaultCategory : text == None ? null : text);
                    break;
                case ColType:
                    _services.Workspace.SetTypeCode(payment, string.IsNullOrEmpty(text) ? payment.DefaultTypeCode : text);
                    break;
                case ColDeclare:
                    _services.Workspace.SetDeclare(payment, value is true);
                    break;
                case ColPerson:
                    _services.Workspace.SetPerson(payment, string.IsNullOrEmpty(text) ? payment.DefaultPersonId : text == None ? null : Guid.ParseExact(text, "N"));
                    break;
                case ColNote:
                    _services.Workspace.SetNote(payment, text);
                    break;
                default:
                    return;
            }
        }
        catch (Exception e)
        {
            Fail(e);
        }

        // the grid is rebuilt once its own event is over, never from inside it — onto the person and the payment selected
        // when it runs: a note committed by a click elsewhere (another person, another payment) commits before the click
        // moves the selection, and the reload must not undo the click (decision 187)
        var keepPerson = SelectedPerson?.PersonId;
        var key = PaymentKey.Of(payment);
        BeginInvoke(() => ReloadView(SelectedPerson is { } now ? now.PersonId : keepPerson, KeyOf(SelectedPayment) ?? key));
    }

    /// <summary>Whether the payment's amount is typed on: a hand line's; a row's when its amount was read and it is no copy
    /// of another (a part left on a copy still is, to be taken out with 0).</summary>
    private static bool AmountEditable(ReviewPayment payment) =>
        payment.IsByHand
        || (payment.AmountText is null && !payment.Flags.Contains(MatchProblem.BadAmount, StringComparer.Ordinal)
            && (payment.IsPart || !payment.Flags.Contains(MatchProblem.DuplicateRow, StringComparer.Ordinal)));

    /// <summary>The amount typed on a payment (decision 150), as the grid parses the edit it commits: the grid never takes
    /// the text itself — the cell keeps its value, the store decides and the reload shows what it holds. Once the edit is
    /// over, what the amount would do is asked, and done on yes — a row split, a part resized or removed, a hand line's
    /// amount changed — the view reloaded on the payment edited.</summary>
    private void OnAmountTyped(DataGridViewCellParsingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0 || _paymentsGrid.Columns[e.ColumnIndex].Name != ColAmount)
        {
            return;
        }

        var typed = e.Value?.ToString() ?? "";
        e.Value = _paymentsGrid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value;
        e.ParsingApplied = true;
        if (_filling || _services is null || _view is null || _paymentsGrid.Rows[e.RowIndex].Tag is not ReviewPayment payment)
        {
            return;
        }

        var text = new string(typed.Where(c => !char.IsWhiteSpace(c)).ToArray()); // the group separator of the shown amount is a space
        if (text.Length == 0)
        {
            return; // nothing typed: nothing changes
        }

        const NumberStyles plain = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        if (!decimal.TryParse(text, plain, CultureInfo.CurrentCulture, out var amount) && !decimal.TryParse(text, plain, CultureInfo.InvariantCulture, out amount))
        {
            BeginInvoke(() => Fail(new ReviewException(ReviewWorkspace.AmountInvalid, UiText.AmountNotNumber)));
            return;
        }

        var services = _services;
        var keepPerson = SelectedPerson?.PersonId;
        var key = PaymentKey.Of(payment);
        BeginInvoke(() =>
        {
            try
            {
                if (services.Workspace.PlanAmount(payment, amount) is not { } change)
                {
                    return;
                }

                if (Confirm(UiText.AmountChangeQuestion(payment.IsByHand ? UiText.ByHand : payment.Reference, change), UiText.AmountChangeTitle))
                {
                    services.Workspace.SetAmount(payment, amount);
                    Log(UiText.AmountChanged(payment.IsByHand ? UiText.ByHand : payment.Reference, change));
                }
            }
            catch (ReviewException ex) when (UiText.AmountRefused(ex, payment.IsByHand, unsplit: payment.Part == 0) is { } words)
            {
                Fail(new ReviewException(ex.Code, words, ex.Figure, ex.Subject, ex.Variant), words, ex.Message); // the refusal in the window's own words, never re-worded by the card's
            }
            catch (Exception ex)
            {
                Fail(ex);
            }

            ReloadView(keepPerson, key); // on no or a refusal as well: the cell shows what the store holds, not the text typed
        });
    }

    private void UpdateState()
    {
        var hasCompany = HasCompany;
        var editable = _view?.Editable ?? hasCompany;
        _stateLabel.Text = _view is null
            ? hasCompany ? UiText.NoPeriodYet : ""
            : $"{UiText.PeriodState(_view.Period.State)} — {(_view.Editable ? UiText.Editable : UiText.Locked)}{StateDates(_view.Period)}{(_view.Editable && _view.RunIsStale ? " — " + UiText.RunStale : "")}";
        // without a company the files' TÖR export may name one (found or created); with one shown, its month must be open
        _importButton.Enabled = !_busy && _services is not null && (hasCompany ? editable : SelectedPeriod is not null);
        _filesButton.Enabled = !_busy && _view is not null;
        _matchButton.Enabled = !_busy && Editable;
        _lookupButton.Enabled = !_busy && Editable && _services?.Pipeline.HasLookups == true; // a locked month's lookups would rewrite the facts other months are built with
        _summaryButton.Enabled = !_busy && hasCompany; // the company's latest, whatever month is shown
        _addLineButton.Enabled = !_busy && hasCompany && editable;
        _exemptionOffButton.Enabled = !_busy && Editable; // a month in hand, and a Draft
        _exemptionOnButton.Enabled = _exemptionOffButton.Enabled;
        _workAbilityAmountButton.Enabled = !_busy && Editable; // which person, and whether both ticks stand, is asked at the click
        _newPersonButton.Enabled = !_busy && hasCompany;
        _newCompanyButton.Enabled = _services is not null && !_busy;
        _closeCompanyButton.Enabled = !_busy && hasCompany;
        _editCompanyButton.Enabled = !_busy && hasCompany;
        _openStoreButton.Enabled = !_busy;
        _newStoreButton.Enabled = !_busy;
        _companyBox.Enabled = !_busy;
        _yearBox.Enabled = !_busy;
        _monthBox.Enabled = !_busy;
        _paymentsGrid.ReadOnly = _busy || !Editable;
        _removeLineButton.Enabled = !_busy && Editable && SelectedPayment is { IsByHand: true };
        _personPanel.Enabled = !_busy;
        _declaration.Enabled = !_busy;
        _calculatorButton.Enabled = !_busy;
        _rulesButton.Enabled = !_busy; // reads no store
        _simulationButton.Enabled = !_busy; // a store of its own
        _nonResidentsButton.Enabled = !_busy && _services is not null;
        _reportButton.Enabled = !_busy && _view is not null;
        _updateButton.Visible = UpdatesEnabled;
        _updateSeparator.Visible = UpdatesEnabled;
        _updateButton.Enabled = !_busy && UpdatesEnabled && !_checkingUpdates;
        _declareTotalsItem.Enabled = !_busy; // the review follows the cut: never switched under a run
        _twoContractsMenu.Enabled = !_busy; // nor the two-contracts rule
        _layoutsItem.Enabled = !_busy && _services is not null; // the layouts live in the store
        _phrasesItem.Enabled = _layoutsItem.Enabled; // and so do the phrases
        _customRulesItem.Enabled = !_busy && hasCompany; // the company shown's, kept in the store
        UseWaitCursor = _busy;
    }

    // ---------------------------------------------------------------- the runs

    private async Task ImportAsync()
    {
        if (_services is null || _busy || !(_view?.Editable ?? true))
        {
            return;
        }

        using var dialog = new OpenFileDialog { Multiselect = true, Filter = UiText.FileFilter, InitialDirectory = ImportFolder() };
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.FileNames.Length == 0)
        {
            return;
        }

        _settings.LastFolder = Path.GetDirectoryName(dialog.FileNames[0]);
        SaveSettings();
        await ImportFilesAsync(dialog.FileNames);
    }

    /// <summary>Imports the files into the month shown. The company is the one the files' TÖR export names: taken up
    /// (or created from the export's name and registry code) when none is shown, asked about when another is shown;
    /// without a TÖR export the files go to the company shown, and nowhere when there is none.</summary>
    internal async Task ImportFilesAsync(IReadOnlyList<string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (_services is null || _busy || files.Count == 0 || SelectedPeriod is not { } month)
        {
            return;
        }

        // the files are read once, off the UI thread and under the busy state (no second import, no combo change
        // meanwhile); a file that cannot be read gets its own line below and never stops the others
        var services = _services;
        var shownCode = SelectedCompany?.RegistryCode;
        List<(string Name, byte[]? Bytes, string? Error)> read = [];
        Employer? employer = null;
        Exception? refused = null;
        await RunBusyAsync(async () =>
        {
            await Task.Run(() =>
            {
                foreach (var file in files)
                {
                    try
                    {
                        read.Add((Path.GetFileName(file), File.ReadAllBytes(file), null));
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        read.Add((Path.GetFileName(file), null, e.Message));
                    }
                }

                try
                {
                    employer = services.Pipeline.EmployerOf(read.Where(r => r.Bytes is not null).Select(r => (r.Name, r.Bytes!)), shownCode);
                }
                catch (Exception e)
                {
                    refused = e;
                }
            });
        });
        if (refused is not null)
        {
            Fail(refused);
            return;
        }

        if (employer is null && !HasCompany)
        {
            Inform(UiText.ImportNeedsEmployer, UiText.ImportFiles);
            return;
        }

        if (employer is not null && shownCode != employer.RegistryCode)
        {
            try
            {
                var exists = services.Store.FindCompany(employer.RegistryCode) is not null;
                if (HasCompany && !Confirm($"{UiText.ImportOtherEmployer}\n{employer.Name} ({employer.RegistryCode})\n\n{(exists ? UiText.ImportSwitchToExisting : UiText.ImportSwitchToNew)}", UiText.ImportFiles))
                {
                    return;
                }

                if (!SettleCard())
                {
                    return;
                }

                var (company, created) = services.Pipeline.EnsureCompany(employer);
                Log($"{(created ? UiText.CompanyCreated : UiText.CompanyTaken)}: {company.Name} ({company.RegistryCode})");
                // the combos are filled afresh from the settings: the company found and the month chosen stay what they are
                _settings.LastCompany = company.RegistryCode;
                _settings.LastYear = month.Year;
                _settings.LastMonth = month.Month;
                FillCompanies();
            }
            catch (Exception e)
            {
                Fail(e);
                return;
            }
        }

        if (!(_view?.Editable ?? true))
        {
            // the month the files would go to is past its draft for this company: said, not silently skipped
            Log($"{UiText.ImportFiles}: {UiText.ImportLockedMonth}");
            Inform(UiText.ImportLockedMonth, UiText.ImportFiles);
            return;
        }

        var period = EnsurePeriod();
        if (period is null)
        {
            return;
        }

        if (!SettleCard()) // before the import holds the store
        {
            return;
        }

        var periodId = period.Id;
        // the files the month lists before the import: a file the store holds for another month is new to this one, and
        // the month's search has not seen it (decision 256)
        HashSet<Guid> listedBefore;
        try
        {
            listedBefore = services.Store.PeriodImports(periodId).Select(f => f.Id).ToHashSet();
        }
        catch (Exception e)
        {
            Fail(e);
            return;
        }

        List<ImportOutcome> outcomes = [];
        await RunBusyAsync(async () =>
        {
            // every file gets its line, whatever happened to the one before it
            outcomes = await Task.Run(() => read.Select(f =>
            {
                try
                {
                    return f.Bytes is null
                        ? new ImportOutcome { FileName = f.Name, Error = UiText.FileUnreadable(f.Error ?? "") }
                        : services.Pipeline.ImportFile(periodId, f.Name, f.Bytes);
                }
                catch (Exception e)
                {
                    return new ImportOutcome { FileName = f.Name, Error = e.Message, Refusal = e };
                }
            }).ToList());
            foreach (var outcome in outcomes)
            {
                // a refusal the window words is said in Estonian, the Core's English after it (decision 229, option A)
                Log(outcome.Succeeded
                    ? UiText.ImportedLine(outcome.FileName, outcome.AlreadyImported, outcome.Kind)
                    : UiText.ImportRefusedLine(outcome.FileName, outcome.Refusal is { } refusal ? UiText.Worded(refusal) : null, outcome.Error));
                foreach (var note in outcome.Notes)
                {
                    Log("   " + UiText.SheetNoteLine(note)); // in Estonian by its code, the English for one not worded
                }
            }
        });
        ReloadView();
        await OfferSearchAsync(outcomes, periodId, listedBefore);
    }

    /// <summary>After an import, the search offered at once — with the registers' check after it when the window has the
    /// registers, or alone, or not now. Offered when something new came in, or when the files were all there before but
    /// the month has no search yet; never for a month past its draft (or one the view no longer shows). The offer says
    /// what the search and the check do, so neither asks again.</summary>
    /// <param name="listedBefore">The files the month listed before the import: one not among them is new to the month.</param>
    private async Task OfferSearchAsync(IReadOnlyList<ImportOutcome> outcomes, Guid periodId, IReadOnlySet<Guid> listedBefore)
    {
        if (_services is null || _view is not { Editable: true } view || view.Period.Id != periodId)
        {
            return;
        }

        var succeeded = outcomes.Where(o => o.Succeeded).ToList();
        // new to the month: not among its files before — whether the store held the file for another month or not
        bool New(ImportOutcome o) => o.File is { } file ? !listedBefore.Contains(file.Id) : !o.AlreadyImported;
        if (succeeded.Count == 0 || (!succeeded.Any(New) && view.Run is not null))
        {
            return; // nothing in, or nothing new into a month already searched: the search would find what it found
        }

        var lookups = _services.Pipeline.HasLookups;
        IReadOnlyList<string> choices = lookups
            ? [UiText.ImportOfferSearchAndCheck, UiText.ImportOfferSearchOnly, UiText.ImportOfferNotNow]
            : [UiText.ImportOfferSearchOnly, UiText.ImportOfferNotNow];
        // the first sentence says what the import did: something new, some refused, or nothing new into a month not yet searched
        var text = UiText.ImportOffer(lookups, view.Run is not null, anythingNew: succeeded.Any(New), someRefused: succeeded.Count < outcomes.Count);
        var chosen = Choose(text, UiText.ImportOfferTitle, choices);
        var choice = chosen >= 0 && chosen < choices.Count ? choices[chosen] : UiText.ImportOfferNotNow;
        if (choice == UiText.ImportOfferSearchAndCheck)
        {
            // one summary for both, once the check is over; a search that did not end is followed by no check
            if (await RunMatchAsync(asked: true, summarize: false))
            {
                await RunLookupsAsync(asked: true, searched: true);
            }
        }
        else if (choice == UiText.ImportOfferSearchOnly)
        {
            await RunMatchAsync(asked: true);
        }
    }

    /// <summary>The month's search.</summary>
    /// <param name="asked">The accountant already chose it in a question that said what it does (the offer after an import):
    /// the question whether the earlier result is replaced is not put again.</param>
    /// <param name="summarize">The summary of the problems is shown when the search ends; not when the registers' check
    /// follows it (the one summary comes after the check).</param>
    /// <returns>Whether the search ran to its end: refused, cancelled or failed is false.</returns>
    private async Task<bool> RunMatchAsync(bool asked = false, bool summarize = true)
    {
        if (_services is null || _view is null || !Editable)
        {
            return false;
        }

        if (!asked && _view.Run is not null && !Confirm(UiText.RunReplacesRun, UiText.RunMatch))
        {
            return false;
        }

        if (!SettleCard()) // before the run holds the store
        {
            return false;
        }

        var services = _services;
        var periodId = _view.Period.Id;
        var ended = false;
        await RunBusyAsync(async () =>
        {
            var result = await Task.Run(() => services.Pipeline.RunMatch(periodId));
            Log($"{UiText.RunMatch}: {result.Persons.Count} isikut, {result.Sources.Count} allikat, {result.Hits.Count} rida, {result.Problems.Count} probleemi");
            foreach (var problem in result.Problems)
            {
                Log("   " + UiText.ProblemLine(problem)); // the code verbatim, the Estonian after it (decision 46)
            }

            ended = true;
        });
        ReloadView();
        if (ended && summarize)
        {
            ShowRunSummary(searched: true, checkedRegisters: false, report: null, completed: true);
        }

        return ended;
    }

    /// <summary>The summary of the problems a run leaves, shown once the run is over: made from the month as the grids now
    /// show it, kept in the store as the company's latest (so it is opened again later, „Viimane kokkuvõte…“), then shown.</summary>
    /// <param name="searched">The search ran (alone, or before the registers' check in the offer's combined run).</param>
    /// <param name="checkedRegisters">The month's registers' check ran (not the card's check of one person).</param>
    /// <param name="report">The check's report; for a check stopped or failed, the run's own problems it told before the first
    /// query with the persons it got to — null when it told none.</param>
    /// <param name="completed">The check ran to its end; false when it was stopped by the accountant or failed — the summary
    /// still shows what there is, and says the check was not completed. True for a search alone.</param>
    /// <param name="outcomes">The persons the check got to before it was stopped or failed (the report's own when it ended).</param>
    private void ShowRunSummary(bool searched, bool checkedRegisters, LookupRunReport? report, bool completed, IReadOnlyList<PersonLookupOutcome>? outcomes = null)
    {
        RunSummaryShown?.Invoke(searched, checkedRegisters, report, completed);
        if (_services is null || _view is null)
        {
            return; // nothing to count: the store went with a failure
        }

        RunSummary summary;
        try
        {
            summary = RunSummaryBuilder.Build(_view, DateTime.UtcNow, searched, checkedRegisters, completed, report, outcomes);
        }
        catch (Exception e)
        {
            Fail(e);
            return;
        }

        // keeping it is on top of showing it: a store that cannot be written just now (a locked file, the network drive
        // gone for a moment) still shows what the run found, and the summary says it was not kept
        var kept = true;
        try
        {
            _services.Store.SaveRunSummary(new StoredRunSummary(summary.CompanyId, summary.PeriodId, summary.MadeAt, summary.ToJson()));
        }
        catch (Exception e)
        {
            Log($"{UiText.SummaryNotKept} {UiText.Problem}: {e.Message}");
            kept = false;
        }

        ShowSummary(summary, kept);
    }

    /// <summary>Told each time a run's summary is made — what it covers (a window test watches it).</summary>
    internal Action<bool, bool, LookupRunReport?, bool>? RunSummaryShown;

    /// <summary>Handed the summary window before it is shown, in place of showing it (a window test reads and drives it; a
    /// place it picks is gone to as a double-click's).</summary>
    internal Action<SummaryDialog>? SummaryOpening;

    /// <summary>The company's latest summary as it was shown, whatever month is shown now (its header names its own).</summary>
    private void ShowLastSummary()
    {
        if (_services is null || _busy || SelectedCompany is not { } company)
        {
            return;
        }

        RunSummary? summary;
        try
        {
            if (_services.Store.RunSummary(company.Id) is not { } stored)
            {
                Inform(UiText.NoSummaryYet, UiText.SummaryTitle);
                return;
            }

            summary = RunSummary.FromJson(stored.SummaryJson);
        }
        catch (Exception e)
        {
            Fail(e);
            return;
        }

        if (summary is null)
        {
            Inform(UiText.SummaryUnreadable, UiText.SummaryTitle);
            return;
        }

        ShowSummary(summary);
    }

    /// <param name="kept">The summary was kept in the store; false when keeping it failed — the dialog says so.</param>
    private void ShowSummary(RunSummary summary, bool kept = true)
    {
        SummaryOccurrence? picked;
        using (var dialog = new SummaryDialog(summary, kept))
        {
            DialogLayout.Keep(dialog, _settings, "summary");
            if (SummaryOpening is { } take)
            {
                take(dialog);
            }
            else
            {
                dialog.ShowDialog(this);
            }

            picked = dialog.Picked;
        }

        if (picked is not null)
        {
            GoTo(summary, picked);
        }
    }

    /// <summary>The main window on a place of a summary: the summary's month shown (switched to when another is), the person
    /// selected, and the payment when the place is a payment's. The company must be the one shown.</summary>
    private void GoTo(RunSummary summary, SummaryOccurrence place)
    {
        if (_services is null || _busy || place.PersonId is not { } personId)
        {
            return;
        }

        if (SelectedCompany?.Id != summary.CompanyId)
        {
            Inform(UiText.SummaryOtherCompany, UiText.SummaryTitle);
            return;
        }

        PaymentKey? payment = place.IsPayment ? new PaymentKey(place.RowId, place.LineId, place.IsPart) : null;
        if (SelectedPeriod != (summary.Year, summary.Month))
        {
            var year = _yearBox.Items.IndexOf(summary.Year.ToString(CultureInfo.InvariantCulture));
            if (year < 0)
            {
                Inform(UiText.SummaryMonthMissing(summary.Year, summary.Month), UiText.SummaryTitle);
                return;
            }

            if (!SettleCard()) // the card's own edits first, as any switch of month asks
            {
                return;
            }

            _filling = true;
            try
            {
                _yearBox.SelectedIndex = year;
                _monthBox.SelectedIndex = summary.Month - 1;
            }
            finally
            {
                _filling = false;
            }

            ReloadView(personId, payment);
        }

        _tabs.SelectedIndex = 0; // the review's tab, which holds the grids the place is chosen in: from the declaration's too
        var row = _personsGrid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => r.Tag is ReviewPerson { IsUnmatched: false } p && p.PersonId == personId);
        if (row is null)
        {
            Inform(UiText.SummaryPersonGone, UiText.SummaryTitle);
            return;
        }

        if (!row.Visible)
        {
            _personsSearch.Text = ""; // the search hid the person: it goes, so the person is seen
        }

        if (!ReferenceEquals(_personsGrid.CurrentRow, row))
        {
            _personsGrid.CurrentCell = row.Cells.Cast<DataGridViewCell>().First(c => c.Visible);
        }

        if (SelectedPerson?.PersonId != personId || payment is not { } key)
        {
            return; // the selection was called off (the card's edits kept), or the place is the person's alone
        }

        if (!PaymentShown(key))
        {
            // the tab picked does not list it: the person's own payments do
            _paymentsSearch.Text = "";
            _scopeTabs.SelectedIndex = 0;
        }

        SelectPayment(key);
    }

    /// <summary>Whether the payments grid lists the payment under the tab and the search picked.</summary>
    private bool PaymentShown(PaymentKey key) => _paymentsGrid.Rows.Cast<DataGridViewRow>().Any(r => r.Visible && r.Tag is ReviewPayment p && Matches(key, p));

    /// <summary>The month's registers' check.</summary>
    /// <param name="asked">The accountant already chose it in a question that said the queries go to the public pages (the
    /// offer after an import): that question is not put again.</param>
    /// <param name="searched">The search ran just before it in the same choice: the summary after the check covers both.</param>
    private async Task RunLookupsAsync(bool asked = false, bool searched = false)
    {
        if (_services is null || _view is null)
        {
            return;
        }

        if (!asked && !Confirm(UiText.LookupsLive, UiText.RunLookups))
        {
            return;
        }

        if (!SettleCard()) // the registers are asked about the persons as saved, and the card shown afresh with their answers
        {
            if (searched)
            {
                ShowRunSummary(searched: true, checkedRegisters: false, report: null, completed: true); // the search's own stays shown
            }

            return;
        }

        var services = _services;
        var periodId = _view.Period.Id;
        var logged = 0; // the persons' lines written so far, in the run's own order
        var reached = new List<PersonLookupOutcome>(); // the persons the check got to: a check stopped midway is summarised by them
        LookupProgress? first = null; // the run's own problems, told before the first query: a check stopped midway says them too
        var progress = new Progress<LookupProgress>(p =>
        {
            if (_lookups is null)
            {
                return; // the run is over; a report posted late changes nothing
            }

            if (p.Done == 0)
            {
                first = p;
            }

            ShowProgress(UiText.LookupProgress(p.Done, p.Total), p.Done, p.Total);
            if (p.Outcome is { } outcome)
            {
                LogOutcome(outcome);
                reached.Add(outcome);
                logged++;
            }
        });
        LookupRunReport? finished = null;
        await RunCancellableAsync(token => services.Pipeline.RunLookupsAsync(periodId, progress, token), report =>
        {
            // a run that asked nobody (every answer reused) ends before its reports are handed over: the lines they would
            // have written are written here, so every person's line, with their day, is in the log (decision 160)
            foreach (var outcome in report.Persons.Skip(logged))
            {
                LogOutcome(outcome);
            }

            foreach (var problem in UiText.LookupProblemLines(report))
            {
                Log("   " + problem);
            }

            Log($"{UiText.RunLookups}: {UiText.Done}, {report.Queries} päringut"); // each person's line names their own day (decision 160)
            finished = report;
        });
        var summarised = finished;
        if (finished is null && first is { Problems.Count: > 0 } told)
        {
            // stopped or failed: the run's own problems, known before anyone was asked, are said all the same — in the log as
            // a check that ends says them, and in the summary with the persons it got to
            summarised = new LookupRunReport(default, reached, told.Problems) { ProblemNotes = told.ProblemNotes };
            foreach (var problem in UiText.LookupProblemLines(summarised))
            {
                Log("   " + problem);
            }
        }

        ReloadView();
        // stopped or failed, the summary still comes: what there is, and that the check was not completed
        ShowRunSummary(searched, checkedRegisters: true, report: summarised, completed: finished is not null, outcomes: reached);
    }

    private async Task LookUpOneAsync(Person person)
    {
        if (_services is null || _period is null)
        {
            return;
        }

        if (!SettleCard()) // the register is asked about the person as saved, never about half-typed facts
        {
            return;
        }

        var services = _services;
        var period = _period;
        Person fresh;
        try
        {
            fresh = services.Store.Persons(person.CompanyId).FirstOrDefault(p => p.Id == person.Id) ?? person;
        }
        catch (Exception e)
        {
            Fail(e);
            return;
        }

        ShowProgress(UiText.LookupOne($"{fresh.LastName} {fresh.FirstName}"), null, null);
        // the card's own check asks the registers now, whatever is recorded for the day (decision 159)
        PersonLookupOutcome? last = null;
        await RunCancellableAsync(token => services.Pipeline.LookUpAsync(fresh, period, token, afresh: true), outcome =>
        {
            LogOutcome(outcome);
            last = outcome;
        });

        // a fact set by hand that the answer speaks against: asked once per fact whether the register's word is taken. The
        // residency is asked alone and first: the pension's answer follows from it (a non-resident is not asked of
        // Pensionikeskus, a resident is), so the pension's question is put only against the answer that then applies —
        // after the residency was taken, or beside the hand's own when it was kept
        var put = new HashSet<LookupKind>();
        while (last is { Disagreements.Count: > 0 } answered)
        {
            var open = answered.Disagreements.Where(d => !put.Contains(d.Kind)).ToList();
            if (open.Any(d => d.Kind == LookupKind.Residency))
            {
                open = open.Where(d => d.Kind == LookupKind.Residency).ToList();
            }

            if (open.Count == 0)
            {
                break;
            }

            put.UnionWith(open.Select(d => d.Kind));
            if (!AskYesNo(UiText.HandBackQuestion(answered.Name, open), UiText.LookUp))
            {
                continue; // kept by hand; the same answers may still hold the other fact's question
            }

            last = null;
            var kinds = open.Select(d => d.Kind).ToList();
            ShowProgress(UiText.LookupOne($"{fresh.LastName} {fresh.FirstName}"), null, null);
            await RunCancellableAsync(token => services.Pipeline.HandBackAsync(fresh, period, kinds, token), outcome =>
            {
                LogOutcome(outcome);
                last = outcome;
            });
        }

        ReloadView(person.Id);
    }

    private async Task RunCancellableAsync<T>(Func<CancellationToken, Task<T>> work, Action<T> report)
    {
        _lookups = new CancellationTokenSource();
        var token = _lookups.Token;
        _cancelButton.Enabled = true;
        _stopButton.Visible = true;
        _progressSeparator.Visible = true;
        try
        {
            await RunBusyAsync(async () => report(await work(token)));
        }
        finally
        {
            _cancelButton.Enabled = false;
            _lookups.Dispose();
            _lookups = null;
            HideProgress(); // on every way out: done, cancelled between two persons or inside a query, failed
        }
    }

    /// <summary>The toolbar's progress: the text, and the bar when the run knows how many it asks.</summary>
    private void ShowProgress(string text, int? done, int? total)
    {
        _progressSeparator.Visible = true;
        _progressLabel.Text = text;
        _progressLabel.Visible = true;
        if (total is { } of && done is { } count)
        {
            _progressBar.Maximum = Math.Max(1, of);
            _progressBar.Value = Math.Clamp(count, 0, _progressBar.Maximum);
            _progressBar.Visible = true;
        }
        else
        {
            _progressBar.Visible = false;
        }
    }

    private void HideProgress()
    {
        _progressSeparator.Visible = false;
        _progressLabel.Visible = false;
        _progressLabel.Text = "";
        _progressBar.Visible = false;
        _progressBar.Value = 0;
        _stopButton.Visible = false;
    }

    private void LogOutcome(PersonLookupOutcome outcome)
    {
        Log(UiText.LookupLine(outcome));
        foreach (var problem in UiText.LookupProblemLines(outcome))
        {
            Log("   " + problem);
        }
    }

    private async Task RunBusyAsync(Func<Task> work)
    {
        SetBusy(true);
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
            Log(UiText.Cancelled);
        }
        catch (Exception e)
        {
            Fail(e);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>A note's edit still open in the payments grid is committed (CellValueChanged → OnPaymentEdited), so a reload
    /// or the busy switch to read-only does not drop what was typed. Nothing while the grid is being filled.</summary>
    private void CommitPendingNote()
    {
        if (!_filling && _paymentsGrid.IsCurrentCellInEditMode)
        {
            if (_paymentsGrid.CurrentCell?.OwningColumn.Name == ColAmount)
            {
                _paymentsGrid.CancelEdit(); // an amount half typed is no split: it is asked only when the accountant ends the edit
                _paymentsGrid.EndEdit();
                return;
            }

            _paymentsGrid.EndEdit();
        }
    }

    private void SetBusy(bool busy)
    {
        if (busy && !_busy)
        {
            CommitPendingNote();
        }

        var wasBusy = _busy;
        _busy = busy;
        UpdateState();
        if (wasBusy && !busy)
        {
            ResetGridCursors();
        }
    }

    /// <summary>A grid keeps the wait cursor as its own: over a header's divider it saves its Cursor and writes back what
    /// it saw, the form's wait cursor while the work ran, and keeps it after the work is over. Every grid is set back to
    /// its default on the way out of the work.</summary>
    private void ResetGridCursors()
    {
        foreach (var grid in Descendants(this).OfType<DataGridView>())
        {
            grid.ResetCursor();
        }
    }

    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (var inner in Descendants(child))
            {
                yield return inner;
            }
        }
    }

    // ---------------------------------------------------------------- the edits

    private void AddLine()
    {
        if (_services is null || !HasCompany || !(_view?.Editable ?? true))
        {
            return;
        }

        if (_view is null)
        {
            if (EnsurePeriod() is null)
            {
                return;
            }

            ReloadView();
            if (_view is null)
            {
                return;
            }
        }

        using var dialog = new HandLineDialog(_view, SelectedPerson?.PersonId);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            _services.Workspace.AddHandLine(_view.Period.Id, dialog.PersonId, dialog.Date, dialog.Amount, dialog.Payee, dialog.Description, dialog.Category, dialog.TypeCode, dialog.Declare, dialog.Note);
        }
        catch (Exception e)
        {
            Fail(e);
        }

        ReloadView(dialog.PersonId);
    }

    /// <summary>Isik › the month's amount of Töötukassa's part typed by hand for the person shown (decision 267): the
    /// reckoned part is shown, an amount up to two kuumäär stands in its place for this declared month alone, an empty box
    /// takes it away. The lines are built again by the accountant.</summary>
    private void TypeWorkAbilityAmount()
    {
        if (_services is null || _view is not { Editable: true } || _busy)
        {
            return;
        }

        if (!SettleCard()) // the card's own edits first: the part is reckoned from the card as saved
        {
            return;
        }

        if (_view is not { Editable: true } view)
        {
            return;
        }

        if (SelectedPerson is not { PersonId: { } personId } shown
            || view.StorePersons.FirstOrDefault(p => p.Id == personId) is not { ReducedWorkAbility: true, StatePaysSocialTax: true } person)
        {
            Inform(UiText.WorkAbilityAmountNoPerson, UiText.WorkAbilityAmountTitle);
            return;
        }

        try
        {
            var rates = Core.Tax.TaxRates.For(view.Period.Year) ?? Core.Tax.TaxRates.Year2026;
            var company = _services.Store.Companies().First(c => c.Id == view.Period.CompanyId);
            var rows = (shown.Register?.Entries ?? []).Concat(shown.Register?.ActiveEntry is { } active ? [active] : []).Distinct().ToList();
            var reckoned = Core.Declare.PeriodDeclarer.WorkAbilityMonthOf(view.Period, person, rows, company.WagesPaidFollowingMonth, rates);
            var typed = _services.Store.WorkAbilityAmounts(view.Period.Id).TryGetValue(personId, out var earlier) ? earlier : (decimal?)null;
            var most = Core.Tax.WorkAbilityMonth.MostRates * rates.SocialTaxMinimumBase;
            decimal? amount;
            if (TypingWorkAbilityAmount is { } answer)
            {
                var (ok, given) = answer(reckoned, typed);
                if (!ok)
                {
                    return;
                }

                amount = given;
            }
            else
            {
                using var dialog = new WorkAbilityAmountDialog($"{person.LastName} {person.FirstName}", reckoned, typed, most);
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                amount = dialog.Amount;
            }

            if (amount == typed)
            {
                return;
            }

            _services.Store.SetWorkAbilityAmount(view.Period.Id, personId, amount);
            Log(UiText.WorkAbilityAmountSaved($"{person.LastName} {person.FirstName}", amount));
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    private void RemoveLine()
    {
        if (_services is null || _view is null || SelectedPayment is not { IsByHand: true, LineId: { } lineId })
        {
            return;
        }

        if (!Confirm(UiText.RemoveLineConfirm, UiText.RemoveLine))
        {
            return;
        }

        try
        {
            _services.Workspace.RemoveHandLine(_view.Period.Id, lineId);
        }
        catch (Exception e)
        {
            Fail(e);
        }

        ReloadView(SelectedPerson?.PersonId);
    }

    private void NewPerson()
    {
        if (_services is null || SelectedCompany is not { } company)
        {
            return;
        }

        using var dialog = new PersonDialog();
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            var person = _services.Workspace.AddPerson(company.Id, dialog.FirstName, dialog.LastName, dialog.PersonalCode, dialog.TorTypeId, dialog.Residency);
            Log($"{UiText.NewPerson} {person.LastName} {person.FirstName}");
        }
        catch (Exception e)
        {
            Fail(e);
        }

        ReloadView();
    }

    /// <summary>An MTA non-resident code typed with what looks like a country code before it is asked about, since MTA
    /// takes the code without one and a code may yet begin with letters of its own (decision 155). True when there is
    /// nothing to ask, or the accountant says the code stands as typed.</summary>
    private bool MrrPrefixAccepted(Person edited)
    {
        var typed = edited.MrrCode?.Trim();
        return string.Equals(typed, _personPanel.Presented?.MrrCode?.Trim(), StringComparison.OrdinalIgnoreCase)
            || Core.Xbrl.MrrCodes.Problem(typed) is not null // refused by the save itself
            || Core.Xbrl.MrrCodes.CountryPrefix(typed) is not { } prefix
            || Confirm(UiText.MrrPrefixQuestion(typed!, prefix), UiText.PersonPanel);
    }

    private void SavePerson(Person edited, bool confirmResidency, bool confirmPension)
    {
        if (_services is null)
        {
            return;
        }

        if (!MrrPrefixAccepted(edited))
        {
            return; // the typed values stay on the card
        }

        try
        {
            var saved = _services.Workspace.SavePerson(edited, confirmResidency, confirmPension, _personPanel.Presented);
            Log($"{UiText.Save}: {saved.LastName} {saved.FirstName}");
            _personPanel.MarkClean();
        }
        catch (Exception e)
        {
            Fail(e);
            return; // the typed values stay for a second try
        }

        ReloadView(edited.Id);
    }

    /// <summary>The category phrases (decision 202): listed, saved to a file, read from one, the built-in ones put back.</summary>
    private void ShowPhrases()
    {
        if (_services is null || _busy)
        {
            return;
        }

        using var dialog = new PhrasesDialog(_services, Log);
        DialogLayout.Keep(dialog, _settings, "phrases");
        if (PhrasesOpening is { } take)
        {
            take(dialog);
            return;
        }

        dialog.ShowDialog(this);
    }

    private void ShowLayouts()
    {
        if (_services is null || _busy)
        {
            return;
        }

        // one Seaded row, as the phrases (decision 211): listed, imported from a file, saved to one, one taken back
        using var dialog = new LayoutsDialog(_services, Log, ImportFolder());
        DialogLayout.Keep(dialog, _settings, "layouts");
        if (LayoutsOpening is { } take)
        {
            take(dialog);
            return;
        }

        dialog.ShowDialog(this);
    }

    private void ShowFiles()
    {
        if (_services is null || _view is null)
        {
            return;
        }

        using var dialog = new FilesDialog(_services, _view, Log);
        DialogLayout.Keep(dialog, _settings, "files");
        dialog.ShowDialog(this);
        ReloadView();
    }

    // ---------------------------------------------------------------- helpers

    private static DataGridView Grid() => new()
    {
        Dock = DockStyle.Fill,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        MultiSelect = false,
        RowHeadersVisible = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells,
        EditMode = DataGridViewEditMode.EditOnEnter,
    };

    /// <summary>A read-only text column, sortable by a click on its header. A money column holds decimals shown with
    /// two decimals, a date column dates shown as dd.MM.yyyy, so that the sort is by value, not by text.</summary>
    private static DataGridViewTextBoxColumn Column(string name, string header, bool right = false, bool money = false, bool date = false) => new()
    {
        Name = name,
        HeaderText = header,
        ReadOnly = true,
        SortMode = DataGridViewColumnSortMode.Automatic,
        ValueType = money ? typeof(decimal) : date ? typeof(DateTime) : typeof(string),
        DefaultCellStyle =
        {
            Alignment = right || money ? DataGridViewContentAlignment.MiddleRight : DataGridViewContentAlignment.MiddleLeft,
            Format = money ? "N2" : date ? "dd.MM.yyyy" : "",
        },
    };

    /// <summary>A splitter the accountant can see and grab: a darker bar between the two panels, wide enough to hit,
    /// the panels keeping the window's own colour (a SplitContainer paints its splitter in its own background colour,
    /// which the panels otherwise inherit, so the bar disappears).</summary>
    private static void VisibleSplitter(SplitContainer split)
    {
        split.BackColor = SystemColors.ControlDark;
        split.Panel1.BackColor = SystemColors.Control;
        split.Panel2.BackColor = SystemColors.Control;
        split.SplitterWidth = 6;
    }

    /// <summary>The search box over a grid: what is typed hides every row with no cell containing it.</summary>
    private static Panel SearchBar(TextBox box)
    {
        var bar = new Panel { Dock = DockStyle.Top, Height = 28, Padding = new Padding(3) };
        var label = new Label { Text = UiText.Search, AutoSize = true, Location = new Point(4, 7) };
        box.Location = new Point(44, 3);
        bar.Controls.Add(label);
        bar.Controls.Add(box);
        return bar;
    }

    private static void Filter(DataGridView grid, string text) => FilterRows(grid, text.Trim(), Matches);

    /// <summary>Shows the rows that match the needle and hides the rest. The current row stays when it matches; else the
    /// first row shown becomes current (a hidden row can hold no current cell, and a grid with rows should have one).</summary>
    internal static void FilterRows(DataGridView grid, string needle, Func<DataGridViewRow, string, bool> matches)
    {
        var rows = grid.Rows.Cast<DataGridViewRow>().ToList();
        var shown = rows.Where(r => needle.Length == 0 || matches(r, needle)).ToList();
        foreach (var row in shown)
        {
            row.Visible = true; // first, so that the row made current is a visible one
        }

        var current = grid.CurrentCell?.OwningRow;
        if (current is null || !shown.Contains(current))
        {
            grid.CurrentCell = shown.FirstOrDefault()?.Cells[0];
        }

        foreach (var row in rows.Except(shown))
        {
            row.Visible = false;
        }
    }

    private static bool Matches(DataGridViewRow row, string needle) =>
        row.Cells.Cast<DataGridViewCell>().Any(c => c.OwningColumn.Visible && c.FormattedValue?.ToString()?.Contains(needle, StringComparison.OrdinalIgnoreCase) == true); // the text shown, a hidden column's not

    /// <summary>The sort a grid stands in, to put it back after the rows are made afresh.</summary>
    private static (string? Column, ListSortDirection Direction) SortOf(DataGridView grid) =>
        (grid.SortedColumn?.Name, grid.SortOrder == SortOrder.Descending ? ListSortDirection.Descending : ListSortDirection.Ascending);

    private static void Resort(DataGridView grid, (string? Column, ListSortDirection Direction) sort)
    {
        if (sort.Column is { } name && grid.Columns.Contains(name) && grid.Columns[name] is { SortMode: DataGridViewColumnSortMode.Automatic } column)
        {
            grid.Sort(column, sort.Direction);
        }
    }

    private static object? MoneyOrBlank(decimal? amount) => amount is { } a ? a : null;

    /// <summary>The dates the state has come through (the store never clears a stamp, so a Draft shows none and an
    /// Exported period its export only).</summary>
    private static string StateDates(Period period)
    {
        var parts = new List<string>();
        if (period.ExportedAt is { } e && period.State >= PeriodState.Exported) { parts.Add($"{UiText.PeriodState(PeriodState.Exported)} {e.ToLocalTime():dd.MM.yyyy HH:mm}"); }
        if (period.UploadedAt is { } u && period.State >= PeriodState.Uploaded) { parts.Add($"{UiText.PeriodState(PeriodState.Uploaded)} {u.ToLocalTime():dd.MM.yyyy HH:mm}"); }
        if (period.ConfirmedAt is { } c && period.State == PeriodState.Confirmed) { parts.Add($"{UiText.PeriodState(PeriodState.Confirmed)} {c.ToLocalTime():dd.MM.yyyy HH:mm}"); }
        return parts.Count == 0 ? "" : " (" + string.Join(", ", parts) + ")";
    }

    /// <summary>The line under the persons grid: the "PALK NETO KOKKU" column's total over every person (what the
    /// Vahearuanne adds up to), and the total of the rows the search leaves shown when that differs from it.</summary>
    private void UpdateSalaryTotal()
    {
        if (_view is null)
        {
            _salaryTotal.Text = "";
            return;
        }

        var total = _view.Persons.Where(p => !p.IsUnmatched).Sum(p => p.SalaryTotal);
        var rows = _personsGrid.Rows.Cast<DataGridViewRow>().ToList();
        var shown = rows.Any(r => !r.Visible)
            ? rows.Where(r => r.Visible).Select(r => r.Tag as ReviewPerson).Where(p => p is { IsUnmatched: false }).Sum(p => p!.SalaryTotal) as decimal?
            : (decimal?)null;
        _salaryTotal.Text = UiText.SalaryTotalLine(total, shown == total ? null : shown); // the bracket only when the rows shown add up to something else
    }

    /// <summary>"Maksuvaba": the monthly exemption applied at this payer in the month's year — the person's own figure,
    /// else the allowance in force — or none (shown as "ei") when none is applied; where the company's custom rules touch
    /// the month's payment types, as the rule applies it (<see cref="ReviewPerson.ExemptionShownFor"/>), so the column
    /// never contradicts the lines the build makes.</summary>
    private ShownExemption ExemptionValue(ReviewPerson person) =>
        person.ExemptionShownFor(_view!.Period.Year, _services?.Workspace.Rates ?? TaxRates.Year2026, _view.CustomRules);

    /// <summary>"Töötamise lõpu aeg": the day the register entry standing for the person ended — shown only for an
    /// ended employment (kande olek 4, or an end on or before the month's last day), so a fixed-term contract still
    /// running shows nothing; blank when the person has no register entry. The entry is the one covering the month,
    /// else the latest begun by the month's end — not a later one, so a gap month between an ended contract and the
    /// next one shows the ended contract's day.</summary>
    private DateTime? EmploymentEndValue(MatchPerson? register)
    {
        if (register is null)
        {
            return null;
        }

        var last = new DateOnly(_view!.Period.Year, _view.Period.Month, 1).AddMonths(1).AddDays(-1);
        var entry = register.ActiveEntry ?? register.Entries.Where(e => e.StartDate is null || e.StartDate <= last).OrderByDescending(e => e.StartDate ?? DateOnly.MinValue).FirstOrDefault();
        if (entry is not { EndDate: { } end })
        {
            return null;
        }

        return entry.StateId == TorStates.Ended || end <= last ? end.ToDateTime(TimeOnly.MinValue) : null;
    }

    /// <summary>The sum in euros of the person's income the month does not declare, or none: a row in another currency
    /// or without an amount read is listed in the tooltip, never added (decision 87), nor a copy of another source's row
    /// (decision 86); a shared row nobody was named for is added, its amount was read.</summary>
    private static decimal? UndeclaredSum(ReviewPerson person) => person.UndeclaredSum; // one rule for the grid and the report

    /// <summary>The problems' codes, then why income goes undeclared, so the search finds both.</summary>
    private static string ProblemCodes(ReviewPerson person) =>
        string.Join(", ", person.Problems.Select(x => x.Code).Concat(person.Undeclared.SelectMany(u => u.Codes.Count > 0 ? u.Codes : [u.Reason])).Distinct());

    /// <summary>The register entry standing for the person (the one "Kande olek" shows) when it is paused (kande olek 3):
    /// "Peatamise algus" shows since when, the tooltip why and until when, as the register gives them.</summary>
    private static TorEntry? PausedEntry(MatchPerson? register) => register?.Entry is { StateId: TorStates.Paused } entry ? entry : null;

    /// <summary>"Kontrollitud": the report's Kontroll-kp, by the one rule (decision 161).</summary>
    private static string CheckedText(Person person) => UiText.Day(Core.Report.ReportBuilder.CheckedOn(person));

    /// <summary>Where the import dialog opens: the user's Downloads folder, where the exports and statements land;
    /// the folder last picked when there is no Downloads; the documents folder as the last resort.</summary>
    private string ImportFolder()
    {
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (Directory.Exists(downloads))
        {
            return downloads;
        }

        return _settings.LastFolder is { } last && Directory.Exists(last) ? last : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    private void Log(string line)
    {
        _log.Items.Add($"{DateTime.Now:HH:mm:ss}  {line}");
        _log.TopIndex = Math.Max(0, _log.Items.Count - 1);
    }

    /// <param name="worded">The refusal already in the window's own words (the amount's, by its case), taken as it is: never
    /// worded again by its code alone.</param>
    /// <param name="english">The Core's English of a refusal re-made with <paramref name="worded"/>, for the log.</param>
    private void Fail(Exception e, string? worded = null, string? english = null)
    {
        // a refusal the window words itself is said in Estonian (decision 183); the log keeps the Core's text beside it
        worded ??= UiText.Worded(e);
        english ??= e.Message;
        // the Core's text is not said twice where the Estonian already carries it (Windows' own reason, say)
        Log($"{UiText.Problem}: {worded ?? english}{(worded is null || worded.Contains(english, StringComparison.Ordinal) ? "" : $" ({english})")}");
        if (Failing is { } take)
        {
            take(e);
            return;
        }

        MessageBox.Show(this, worded ?? e.Message, UiText.Problem, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private readonly (string? StorePath, string? Company, int? Year, int? Month) _remembered; // as the settings had them at the start
    private bool _oneOff; // the open store is the command line's one-off: its place, company and month are not remembered

    /// <summary>Whether the store shown is a one-off of the command line, which the settings do not remember.</summary>
    internal bool StoreIsOneOff => _oneOff;

    /// <summary>The store an update starts the new version on: the command line's one-off while it is the one in hand (or
    /// the one that could not be opened); none once a store was chosen in the window — the settings name that one, and the
    /// command line's store is not opened behind the accountant's back (decision 167).</summary>
    internal static string? StoreHandedOn(bool oneOff, string? inHand, string? commandLine) => oneOff ? inHand ?? commandLine : null;

    /// <summary>Handed the update window before it is shown (a window test reads what it would start the new version with).</summary>
    internal Action<UpdateDialog>? UpdateOpening;

    private void SaveSettings()
    {
        try
        {
            if (_oneOff)
            {
                // the window's own preferences are saved as ever; the store, the company and the month stay as remembered
                _settings.SavedWith(_remembered.StorePath, _remembered.Company, _remembered.Year, _remembered.Month).Save(_settingsPath);
                return;
            }

            _settings.Save(_settingsPath);
        }
        catch (IOException)
        {
            // the memory is a convenience; losing it costs a click
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
