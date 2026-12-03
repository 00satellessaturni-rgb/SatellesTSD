using System.Text;
using SatellesTSD.Core.Import;
using SatellesTSD.Core.Matching;
using SatellesTSD.Core.Model;
using SatellesTSD.Core.Store;
using SatellesTSD.Core.Tax;
using SatellesTSD.Core.Xbrl;
using SatellesTSD.Infrastructure;

namespace SatellesTSD.Tests;

/// <summary>The import half of the store: files with their sheets and rows, the period's files, the bank-row link of a
/// declared line, the owner's layouts, and the upgrade from schema v1.</summary>
public class ImportStoreTests
{
    private static readonly TaxEngine Engine = new(TaxRates.Year2026);
    private static readonly Importer Importer = new(LayoutCatalog.Default, new ExcelTableReader());

    private static byte[] MixedWorkbook() => Tables.Xlsx(
        ("Töötajate loend", [TorHeaders.All.ToArray<object?>(),
            ["1", 48712219406d, "MAASIKAS", "MARI", new DateTime(2024, 2, 15), 1, "Tööleping", 2, "Kehtiv", null, null, null, null, null, null, null, null, "EE", null, null, null, null, null, null, null, null, 10235688, "Näidis OÜ"],
            ["2", 38810140309d, "TAMM", "JAAN", new DateTime(2020, 1, 1), 600, "VÕS leping", 4, "Lõpetatud", new DateTime(2026, 9, 30), null, null, null, null, null, null, null, "EE", null, null, null, null, null, null, null, null, 10235688, "Näidis OÜ"]], false),
        ("LHV", [LayoutCatalog.Default.Find("lhv-et-short")!.Headers.ToArray<object?>(),
            ["EE497700771001131757", 1, new DateTime(2026, 10, 5), "EE12", "Mari Maasikas", "D", -905.92, null, "2026100500000001", "palk", "EUR", 48712219406d],
            ["EE497700771001131757", 2, new DateTime(2026, 10, 6), null, null, "D", -0.38, null, null, "Teenustasu", "EUR"],
            ["EE497700771001131757", 3, new DateTime(2026, 11, 2), "EE13", "Jaan Tamm", "D", -300d, null, "2026110200000002", "töövõtt", "EUR"]], false));

    private static (SqliteStore Store, Company Company, Period Period) Setup()
    {
        var store = SqliteStore.InMemory();
        var company = store.AddCompany("10235688", "Näidis OÜ");
        var period = store.GetOrCreatePeriod(company.Id, 2026, 10);
        return (store, company, period);
    }

    [Fact]
    public void An_import_round_trips_with_its_sheets_rows_and_bytes()
    {
        var (store, company, _) = Setup();
        using (store)
        {
            var bytes = MixedWorkbook();
            var parsed = Importer.Read("palgad.xlsx", bytes);

            var file = store.AddImport(company.Id, parsed, bytes, "oktoober");

            Assert.Equal((ImportKind.Mixed, "palgad.xlsx", SourceFormat.Xlsx, parsed.Sha256, (long)bytes.Length, "oktoober"), (file.Kind, file.FileName, file.Format, file.Sha256, file.Size, file.Notes));
            Assert.Equal(file, Assert.Single(store.Imports(company.Id)));
            Assert.Equal(file, store.FindImport(company.Id, parsed.Sha256.ToUpperInvariant()));
            Assert.Equal(bytes, store.ImportContent(file.Id));

            var sheets = store.Sheets(file.Id);
            Assert.Equal(2, sheets.Count);
            var tor = sheets[0];
            Assert.Equal((0, "Töötajate loend", SheetKind.Tor, (string?)null, 1, 2, "TÖR"), (tor.SheetIndex, tor.SheetName, tor.Kind, tor.LayoutId, tor.HeaderRowNo, tor.RowCount, tor.DisplayName));
            Assert.Equal(TorHeaders.All, tor.Headers);
            Assert.Null(tor.Layout);
            var lhv = sheets[1];
            Assert.Equal((1, "LHV", SheetKind.Statement, "lhv-et-short", 1, 3, "LHV pank *1757", "EE497700771001131757"), (lhv.SheetIndex, lhv.SheetName, lhv.Kind, lhv.LayoutId, lhv.HeaderRowNo, lhv.RowCount, lhv.DisplayName, lhv.Account));
            Assert.Equal(((DateOnly?)new DateOnly(2026, 10, 5), (DateOnly?)new DateOnly(2026, 11, 2)), (lhv.FirstDate, lhv.LastDate));
            Assert.Equal(LayoutCatalog.Default.Find("lhv-et-short"), lhv.Layout);
            Assert.Equal(lhv, store.Sheet(lhv.Id));

            var rows = store.StatementRows(lhv.Id);
            Assert.Equal(parsed.Sheets[1].Statement!.Rows, rows.Select(r => r.Row));
            Assert.All(rows, r => Assert.Equal(lhv.Id, r.SheetId));
            Assert.Equal(rows[0], store.StatementRow(rows[0].Id));
            Assert.Equal("48712219406", rows[0].Row.CounterpartyCode);
            Assert.Equal(12, rows[0].Row.Cells.Count);

            var entries = store.TorEntries(company.Id);
            Assert.Equal(parsed.Sheets[0].Tor!.Entries, entries.Select(e => e.Entry));
            Assert.All(entries, e => Assert.Equal((tor.Id, company.Id), (e.SheetId, e.CompanyId)));
            Assert.Equal(entries, store.TorEntries(company.Id, file.Id));
            Assert.Empty(store.TorEntries(company.Id, Guid.NewGuid()));
        }
    }

    [Fact]
    public void A_stored_rows_fingerprint_is_worked_out_again_from_its_stored_values_when_read()
    {
        // the fifth audit, item 7: a row stored before the fingerprint's rule changed meets its copy read after it
        var (store, company, _) = Setup();
        using (store)
        {
            var bytes = MixedWorkbook();
            var parsed = Importer.Read("palgad.xlsx", bytes);
            var file = store.AddImport(company.Id, parsed, bytes);
            var sheet = store.Sheets(file.Id).Single(s => s.Kind == SheetKind.Statement);
            var before = store.StatementRows(sheet.Id);
            Assert.All(before.Where(r => r.Row.RowHash.Length > 0), r => Assert.Equal(StatementParser.HashOf(r.Row), r.Row.RowHash));
            var payeeless = before.Where(r => r.Row.RowHash.Length == 0).Select(r => r.Id).ToList();
            Assert.NotEmpty(payeeless);

            store.ExecuteRaw("UPDATE statement_row SET row_hash = 'old' WHERE row_hash <> ''");
            var after = store.StatementRows(sheet.Id);
            Assert.Equal(before.Select(r => r.Row.RowHash), after.Select(r => r.Row.RowHash)); // the stale value is not read back
            Assert.DoesNotContain(after, r => r.Row.RowHash == "old");
            Assert.All(after.Where(r => payeeless.Contains(r.Id)), r => Assert.Equal("", r.Row.RowHash)); // stored without one, read without one
            Assert.Equal(before[0].Row.RowHash, store.StatementRow(before[0].Id)!.Row.RowHash);
        }
    }

    [Fact]
    public void A_stored_paused_entry_reads_its_pause_from_the_kept_cells_and_header_row()
    {
        var (store, company, _, file) = ReviewFixtures.Setup(mariPaused: true);
        using (store)
        {
            var bytes = ReviewFixtures.Workbook(mariPaused: true);
            var parsed = ReviewFixtures.Importer.Read("palgad.xlsx", bytes);
            var entries = store.TorEntries(company.Id, file.Id).Select(e => e.Entry).ToList();

            // no column of their own: an import stored before the pause was read gives it the same way
            Assert.Equal(parsed.Sheets.First(s => s.Tor is not null).Tor!.Entries, entries);
            Assert.Equal(((DateOnly?)new DateOnly(2026, 8, 3), (DateOnly?)new DateOnly(2027, 6, 30), "Lapsehoolduspuhkus"), (entries[0].PauseStart, entries[0].PauseEnd, entries[0].PauseReason));
            Assert.Null(entries[1].PauseStart);
        }
    }

    [Fact]
    public void The_same_bytes_are_not_imported_twice_and_nothing_recognised_is_not_imported_at_all()
    {
        var (store, company, _) = Setup();
        using (store)
        {
            var bytes = MixedWorkbook();
            var parsed = Importer.Read("palgad.xlsx", bytes);
            store.AddImport(company.Id, parsed, bytes);

            var again = Assert.Throws<ImportException>(() => store.AddImport(company.Id, parsed with { FileName = "koopia.xlsx" }, bytes));
            Assert.Contains("already imported", again.Message);
            Assert.Contains("palgad.xlsx", again.Message);
            var earlier = store.FindImport(company.Id, parsed.Sha256)!;
            Assert.Equal((ReaderRefusal.AlreadyImported, earlier.ImportedAt.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture), "palgad.xlsx"),
                (ReaderRefusal.CodeOf(again), ReaderRefusal.SubjectOf(again), ReaderRefusal.DetailOf(again))); // worded in Estonian by its code (decision 229, option A)

            var other = store.AddCompany("12223047", "Teine OÜ");
            Assert.NotNull(store.AddImport(other.Id, parsed, bytes)); // another company may hold the same bytes

            var stray = Tables.Xlsx("S", ["a", "b"], ["1", "2"]);
            var nothing = Assert.Throws<ImportException>(() => store.AddImport(company.Id, Importer.Read("stray.xlsx", stray), stray));
            Assert.Contains("no recognised sheet", nothing.Message);
        }
    }

    [Fact]
    public void A_period_records_the_files_its_run_used()
    {
        var (store, company, period) = Setup();
        using (store)
        {
            var bytes = MixedWorkbook();
            var file = store.AddImport(company.Id, Importer.Read("palgad.xlsx", bytes), bytes);

            store.LinkImport(period.Id, file.Id);
            store.LinkImport(period.Id, file.Id); // idempotent
            Assert.Equal(file, Assert.Single(store.PeriodImports(period.Id)));

            store.UnlinkImport(period.Id, file.Id);
            Assert.Empty(store.PeriodImports(period.Id));

            var other = store.AddCompany("12223047", "Teine OÜ");
            var otherPeriod = store.GetOrCreatePeriod(other.Id, 2026, 10);
            Assert.Throws<InvalidOperationException>(() => store.LinkImport(otherPeriod.Id, file.Id));
            Assert.Throws<KeyNotFoundException>(() => store.LinkImport(period.Id, Guid.NewGuid()));
        }
    }

    [Fact]
    public void Statement_rows_of_a_company_can_be_asked_for_by_date_range()
    {
        var (store, company, _) = Setup();
        using (store)
        {
            var bytes = MixedWorkbook();
            store.AddImport(company.Id, Importer.Read("palgad.xlsx", bytes), bytes);

            var october = store.StatementRows(company.Id, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31));
            Assert.Equal(["Mari Maasikas"], october.Select(r => r.Row.Counterparty)); // the fee row has no counterparty, Jaan is November
            Assert.Equal(["Mari Maasikas", "Jaan Tamm"], store.StatementRows(company.Id, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)).Select(r => r.Row.Counterparty));
        }
    }

    [Fact]
    public void A_declared_line_points_at_its_bank_row_through_every_version_and_the_file_stays_while_it_does()
    {
        var (store, company, period) = Setup();
        using (store)
        {
            var bytes = MixedWorkbook();
            var file = store.AddImport(company.Id, Importer.Read("palgad.xlsx", bytes), bytes);
            var bankRow = store.StatementRows(store.Sheets(file.Id)[1].Id)[0];
            var person = store.AddPerson(Person.New(company.Id, "Mari", "Maasikas", "48712219406") with
            {
                FundedPensionMember = true, PensionRate = 0.02m, PensionCheckedOn = new DateOnly(2026, 11, 1), ResidencyCheckedOn = new DateOnly(2026, 11, 1), BasicExemptionApplied = true,
            });

            var draft = store.AddPayment(Draft(store, period, person, LineAction.R, bankRow.Id));
            Assert.Equal(bankRow.Id, draft.SourceRowId);
            Assert.Equal(bankRow.Id, Assert.Single(store.Payments(period.Id)).SourceRowId);

            var replaced = store.ReplaceDraft(draft.Id, draft with { NetPaid = 905.92m, SourceRowId = null });
            Assert.Equal(bankRow.Id, replaced.SourceRowId); // a replacement without a row keeps the draft's

            var removal = Assert.Throws<InvalidOperationException>(() => store.RemoveImport(file.Id));
            Assert.Contains("1 draft line", removal.Message); // a draft is said as one, not as a declared line
            Assert.Contains("1 draft line", Assert.Throws<InvalidOperationException>(() => store.ReplaceImport(file.Id, Importer.Read("palgad.xlsx", bytes), bytes)).Message); // a re-read neither
            store.AddSubmission(period.Id, "tsd.xml", "uid-1", [replaced.Id], DateTime.UtcNow);
            Assert.Contains("1 declared line", Assert.Throws<InvalidOperationException>(() => store.ReplaceImport(file.Id, Importer.Read("palgad.xlsx", bytes), bytes)).Message);
            store.WithdrawSubmission(store.Submissions(period.Id).Single().Id);

            store.LinkImport(period.Id, file.Id);
            store.DeleteDraft(replaced.Id);
            store.RemoveImport(file.Id); // a Draft period's link goes with the file
            Assert.Empty(store.Imports(company.Id));
            Assert.Empty(store.PeriodImports(period.Id));
            Assert.Empty(store.TorEntries(company.Id));
            Assert.Null(store.StatementRow(bankRow.Id));
            Assert.Throws<KeyNotFoundException>(() => store.RemoveImport(file.Id));

            // a line added by hand has no row
            var byHand = store.AddPayment(Draft(store, period, person, LineAction.R, null));
            Assert.Null(byHand.SourceRowId);
        }
    }

    [Fact]
    public void Every_version_of_a_key_keeps_its_bank_row_and_a_row_of_another_company_or_of_nowhere_is_refused()
    {
        var (store, company, period) = Setup();
        using (store)
        {
            var bytes = MixedWorkbook();
            var file = store.AddImport(company.Id, Importer.Read("palgad.xlsx", bytes), bytes);
            var rows = store.StatementRows(store.Sheets(file.Id)[1].Id);
            var person = store.AddPerson(Person.New(company.Id, "Mari", "Maasikas", "48712219406") with
            {
                FundedPensionMember = true, PensionRate = 0.02m, PensionCheckedOn = new DateOnly(2026, 11, 1), ResidencyCheckedOn = new DateOnly(2026, 11, 1), BasicExemptionApplied = true,
            });

            Assert.Throws<KeyNotFoundException>(() => store.AddPayment(Draft(store, period, person, LineAction.R, Guid.NewGuid())));

            var other = store.AddCompany("12223047", "Teine OÜ");
            var otherFile = store.AddImport(other.Id, Importer.Read("teine.xlsx", bytes), bytes);
            var foreignRow = store.StatementRows(store.Sheets(otherFile.Id)[1].Id)[0];
            Assert.Contains("another company", Assert.Throws<InvalidOperationException>(() => store.AddPayment(Draft(store, period, person, LineAction.R, foreignRow.Id))).Message);

            // a fee line without a payee is a source for a declared line once the accountant has named the person it went to
            Assert.Equal(SkipReason.NoName, rows[1].Row.SkipReason);
            var onFee = store.AddPayment(Draft(store, period, person, LineAction.R, rows[1].Id));
            Assert.Equal(rows[1].Id, onFee.SourceRowId);
            store.DeleteDraft(onFee.Id);

            // R sent and accepted, then an M without a row inherits it; an M with another row is refused, and so is re-pointing the M draft
            var r = store.AddPayment(Draft(store, period, person, LineAction.R, rows[0].Id));
            var submission = store.AddSubmission(period.Id, "tsd.xml", "uid-1", [r.Id], DateTime.UtcNow);
            store.ResolveLine(r.Id, onServer: true);
            var m = store.AddPayment(Draft(store, period, person, LineAction.M, null, r.LineNumber));
            Assert.Equal(rows[0].Id, m.SourceRowId);
            Assert.Contains("another bank row", Assert.Throws<InvalidOperationException>(() => store.ReplaceDraft(m.Id, m with { SourceRowId = rows[2].Id })).Message);
            store.DeleteDraft(m.Id);
            Assert.Contains("another bank row", Assert.Throws<InvalidOperationException>(() => store.AddPayment(Draft(store, period, person, LineAction.M, rows[2].Id, r.LineNumber))).Message);

            // a refused line never moves the key counter past its hand-supplied key (four numbers were drawn above; 050 is not reserved)
            Assert.Throws<KeyNotFoundException>(() => store.AddPayment(Draft(store, period, person, LineAction.R, Guid.NewGuid(), "10235688-202610-01-050")));
            Assert.Equal("10235688-202610-01-005", store.NewLineNumber(period.Id, Section.EE0201001));

            // a bank row feeds one key: a second key on the row of the accepted R is refused, on add and on re-pointing
            Assert.Contains("already feeds line", Assert.Throws<InvalidOperationException>(() => store.AddPayment(Draft(store, period, person, LineAction.R, rows[0].Id))).Message);
            var draft = store.AddPayment(Draft(store, period, person, LineAction.R, rows[2].Id));
            Assert.Contains("already feeds line", Assert.Throws<InvalidOperationException>(() => store.ReplaceDraft(draft.Id, draft with { SourceRowId = rows[0].Id })).Message);
            Assert.Throws<InvalidOperationException>(() => store.ReplaceDraft(draft.Id, draft with { SourceRowId = foreignRow.Id }));
            Assert.Equal("10235688-202610-01-008", store.NewLineNumber(period.Id, Section.EE0201001)); // the fixture drew 006 and 007 above; the refused line itself moved nothing

            // a draft may be re-pointed at a free row of the company, never at a foreign one
            store.DeleteDraft(draft.Id);
            var byHand2 = store.AddPayment(Draft(store, period, person, LineAction.R, null));
            Assert.Equal(rows[2].Id, store.ReplaceDraft(byHand2.Id, byHand2 with { SourceRowId = rows[2].Id }).SourceRowId);
            Assert.Throws<InvalidOperationException>(() => store.ReplaceDraft(byHand2.Id, byHand2 with { SourceRowId = foreignRow.Id }));
            Assert.NotNull(submission);

            // a dead key (its T accepted) holds its bank row no more: the payment's new key, sent as R, takes the row
            var cancel = store.AddPayment(StoredPayment.New(period.Id, person.Id, Section.EE0201001, PaymentLine.Cancellation(r.LineNumber, 0), null, null));
            store.AddSubmission(period.Id, "tsd-t.xml", "uid-t", [cancel.Id], DateTime.UtcNow);
            store.ResolveLine(cancel.Id, onServer: true);
            var again = store.AddPayment(Draft(store, period, person, LineAction.R, rows[0].Id));
            Assert.Equal(rows[0].Id, again.SourceRowId);
            Assert.NotEqual(r.LineNumber, again.LineNumber);
            Assert.Contains("already feeds line", Assert.Throws<InvalidOperationException>(() => store.AddPayment(Draft(store, period, person, LineAction.R, rows[0].Id))).Message);
        }
    }

    [Fact]
    public void A_file_a_period_past_draft_used_cannot_be_removed()
    {
        var (store, company, period) = Setup();
        using (store)
        {
            var bytes = MixedWorkbook();
            var file = store.AddImport(company.Id, Importer.Read("palgad.xlsx", bytes), bytes);
            store.LinkImport(period.Id, file.Id);
            store.SetPeriodState(period.Id, PeriodState.Exported, DateTime.UtcNow);

            Assert.Contains("past Draft", Assert.Throws<InvalidOperationException>(() => store.RemoveImport(file.Id)).Message);
            Assert.Contains("Exported", Assert.Throws<InvalidOperationException>(() => store.UnlinkImport(period.Id, file.Id)).Message); // no way round through the link
            Assert.Single(store.Imports(company.Id));
            Assert.Single(store.PeriodImports(period.Id));

            var later = Tables.Xlsx("LHV", LayoutCatalog.Default.Find("lhv-et-short")!.Headers.ToArray<object?>(), ["EE497700771001131757", 9, new DateTime(2026, 10, 9), "EE12", "Mari Maasikas", "D", -1d, null, null, "palk", "EUR"]);
            var correction = store.AddImport(company.Id, Importer.Read("parandus.xlsx", later), later);
            store.LinkImport(period.Id, correction.Id); // a correction run may still record a new file
            Assert.Equal([file.Id, correction.Id], store.PeriodImports(period.Id).Select(f => f.Id));
        }
    }

    [Fact]
    public void A_re_read_finds_a_row_without_a_payee_by_what_it_says_not_by_its_place_among_such_rows()
    {
        var (store, company, period) = Setup();
        using (store)
        {
            // three rows without a payee (a fee with a description, two bare amounts) and a named one
            var lhv = LayoutCatalog.Default.Find("lhv-et-short")!;
            var bytes = Tables.Xlsx("LHV", lhv.Headers.ToArray<object?>(),
                ["EE497700771001131757", 1, new DateTime(2026, 10, 2), null, null, "D", -0.38d, null, null, "Teenustasu", "EUR"],
                ["EE497700771001131757", 2, new DateTime(2026, 10, 3), null, null, "D", -200d, null, null, null, "EUR"],
                ["EE497700771001131757", 3, new DateTime(2026, 10, 4), null, null, "D", -5d, null, null, null, "EUR"],
                ["EE497700771001131757", 4, new DateTime(2026, 10, 5), "EE12", "Mari Maasikas", "D", -900d, null, null, "palk", "EUR"]);
            var file = store.AddImport(company.Id, Importer.Read("konto.xlsx", bytes), bytes);
            store.LinkImport(period.Id, file.Id);
            var rows = store.StatementRows(store.Sheets(file.Id).Single().Id);
            var twoHundred = rows.Single(r => r.Row.Amount is 200m or -200m);
            Assert.Equal(3, rows.Count(r => r.Row.SkipReason == SkipReason.NoName && r.Row.RowHash.Length == 0)); // stored without a fingerprint, all three

            // the accountant's decision on the 200 row, and a part split off it
            store.SaveReviewLine(SatellesTSD.Core.Review.ReviewLine.ForRow(period.Id, twoHundred.Id) with { Category = "Üür", Note = "üür" });
            store.SaveReviewLine(SatellesTSD.Core.Review.ReviewLine.PartOf(period.Id, twoHundred.Id, 150m));

            // read again with a layout that takes the name from the description: the fee row now has a payee, so the 200 row
            // is the first of the payee-less rows where it was the second
            var swapped = lhv with { Roles = lhv.Roles with { Counterparty = lhv.Roles.Description, Description = lhv.Roles.Counterparty } };
            var changed = new Importer(LayoutCatalog.Default.WithOverrides([swapped]), new ExcelTableReader());
            var replaced = store.ReplaceImport(file.Id, changed.Read("konto.xlsx", bytes), bytes);

            Assert.Equal((2, 0), (replaced.Carried, replaced.Dropped));
            var after = store.StatementRows(store.Sheets(replaced.File.Id).Single().Id);
            var same = after.Single(r => r.Row.RowNo == twoHundred.Row.RowNo);
            Assert.Equal(twoHundred.Row.Amount, same.Row.Amount);
            var lines = store.ReviewLines(period.Id);
            Assert.Equal(2, lines.Count);
            Assert.All(lines, l => Assert.Equal(same.Id, l.RowId)); // on the 200 row still, not on the 5 row that took its place in the count
            Assert.Equal(("Üür", "üür"), (lines.Single(l => !l.IsPart).Category, lines.Single(l => !l.IsPart).Note));
            Assert.Equal(150m, lines.Single(l => l.IsPart).Amount);
        }
    }

    [Fact]
    public void A_re_read_is_refused_by_a_run_a_month_past_draft_and_bytes_that_are_not_the_files()
    {
        var (store, company, period) = Setup();
        using (store)
        {
            var bytes = MixedWorkbook();
            var file = store.AddImport(company.Id, Importer.Read("palgad.xlsx", bytes), bytes);
            store.LinkImport(period.Id, file.Id);
            var other = ReviewFixtures.Workbook(salary: 1000m);
            Assert.Throws<ArgumentException>(() => store.ReplaceImport(file.Id, Importer.Read("teine.xlsx", other), other)); // another file's bytes

            new MatchRunner(store).Run(period.Id);
            Assert.Contains("match run", Assert.Throws<InvalidOperationException>(() => store.ReplaceImport(file.Id, Importer.Read("palgad.xlsx", bytes), bytes)).Message);
            store.ClearMatchRun(period.Id);

            store.SetPeriodState(period.Id, PeriodState.Exported, DateTime.UtcNow);
            Assert.Contains("past Draft", Assert.Throws<InvalidOperationException>(() => store.ReplaceImport(file.Id, Importer.Read("palgad.xlsx", bytes), bytes)).Message);
            store.SetPeriodState(period.Id, PeriodState.Draft, DateTime.UtcNow);

            var replaced = store.ReplaceImport(file.Id, Importer.Read("palgad.xlsx", bytes), bytes);
            Assert.Equal((0, 0), (replaced.Carried, replaced.Dropped));
            Assert.Equal([replaced.File.Id], store.PeriodImports(period.Id).Select(f => f.Id));
            Assert.Equal(3, store.StatementRows(store.Sheets(replaced.File.Id)[1].Id).Count);
        }
    }

    [Fact]
    public void A_periods_files_come_in_the_order_they_were_linked_not_the_order_imported()
    {
        var (store, company, period) = Setup();
        using (store)
        {
            var headers = LayoutCatalog.Default.Find("lhv-et-short")!.Headers.ToArray<object?>();
            var octoberBytes = Tables.Xlsx("LHV", headers, ["EE497700771001131757", 1, new DateTime(2026, 10, 5), "EE12", "Mari Maasikas", "D", -905.92, null, "2026100500000001", "palk", "EUR"]);
            var feesBytes = Tables.Xlsx("LHV", headers, ["EE497700771001131757", 2, new DateTime(2026, 10, 6), null, null, "D", -0.38, null, null, "Teenustasu", "EUR"]);
            var fees = store.AddImport(company.Id, Importer.Read("tasud.xlsx", feesBytes), feesBytes); // imported first
            var october = store.AddImport(company.Id, Importer.Read("oktoober.xlsx", octoberBytes), octoberBytes);
            store.LinkImport(period.Id, october.Id);
            store.LinkImport(period.Id, fees.Id);

            Assert.Equal([october.Id, fees.Id], store.PeriodImports(period.Id).Select(f => f.Id)); // the files as linked (decision 86): the first linked holds the originals
            Assert.Equal([fees.Id, october.Id], store.Imports(company.Id).Select(f => f.Id)); // the company's list stays by import
        }
    }

    [Fact]
    public void A_deleted_layout_must_leave_the_merged_catalog_usable_too()
    {
        var (store, _, _) = Setup();
        using (store)
        {
            var lhv = LayoutCatalog.Default.Find("lhv-et-long")!;
            store.SaveLayout(lhv with { Headers = lhv.Headers.Select(h => h == "Summa" ? "Summa EUR" : h).ToList(), Roles = lhv.Roles with { Amount = "Summa EUR" } }); // the owner's own LHV
            store.SaveLayout(lhv with { Id = "old-lhv" }); // the bank's old header row, free now

            Assert.Contains("same header row", Assert.Throws<ImportException>(() => store.DeleteLayout("lhv-et-long")).Message); // the default would come back and collide
            Assert.Equal(2, store.Layouts().Count);

            store.DeleteLayout("old-lhv");
            store.DeleteLayout("lhv-et-long");
            Assert.Empty(store.Layouts());
        }
    }

    [Fact]
    public void The_date_range_query_keeps_to_the_company_and_its_bounds_and_leaves_undated_rows_to_the_sheet_query()
    {
        var (store, company, _) = Setup();
        using (store)
        {
            var headers = LayoutCatalog.Default.Find("lhv-et-short")!.Headers.ToArray<object?>();
            var bytes = Tables.Xlsx("LHV",
                headers,
                ["EE497700771001131757", 1, new DateTime(2026, 9, 30), "EE12", "September", "D", -1d, null, null, "palk", "EUR"],
                ["EE497700771001131757", 2, new DateTime(2026, 10, 1), "EE12", "First", "D", -2d, null, null, "palk", "EUR"],
                ["EE497700771001131757", 3, new DateTime(2026, 10, 31), "EE12", "Last", "D", -3d, null, null, "palk", "EUR"],
                ["EE497700771001131757", 4, new DateTime(2026, 11, 1), "EE12", "November", "D", -4d, null, null, "palk", "EUR"],
                ["EE497700771001131757", 5, "eile", "EE12", "Undated", "D", -5d, null, null, "palk", "EUR"]);
            var file = store.AddImport(company.Id, Importer.Read("lhv.xlsx", bytes), bytes);

            var other = store.AddCompany("12223047", "Teine OÜ");
            var otherBytes = Tables.Xlsx("LHV", headers, ["EE787700771001177795", 1, new DateTime(2026, 10, 15), "EE12", "Other", "D", -9d, null, null, "palk", "EUR"]);
            store.AddImport(other.Id, Importer.Read("teine.xlsx", otherBytes), otherBytes);

            var october = store.StatementRows(company.Id, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31));
            Assert.Equal(["First", "Last"], october.Select(r => r.Row.Counterparty)); // bounds inclusive, the other company's rows absent

            var sheet = Assert.Single(store.Sheets(file.Id));
            var undated = store.StatementRows(sheet.Id).Single(r => r.Row.Counterparty == "Undated");
            Assert.Null(undated.Row.Date);
            Assert.True(undated.Row.IsPayment);
            Assert.Contains("eile", undated.Row.Problem);
            Assert.Contains(sheet.Problems, p => p.Code == ImportProblem.BadDate && p.RowNo == 6); // the sheet carries it too
            Assert.DoesNotContain(store.StatementRows(company.Id, new DateOnly(2000, 1, 1), new DateOnly(2099, 12, 31)), r => r.Row.Counterparty == "Undated");
        }
    }

    [Fact]
    public void Tor_rows_come_file_by_file_in_import_order()
    {
        var (store, company, _) = Setup();
        using (store)
        {
            var first = Tables.Xlsx("Töötajate loend", TorHeaders.All.ToArray<object?>(),
                ["1", 48712219406d, "MAASIKAS", "MARI", new DateTime(2024, 2, 15), 1, "Tööleping", 2, "Kehtiv", null, null, null, null, null, null, null, null, "EE", null, null, null, null, null, null, null, null, 10235688, "Näidis OÜ"]);
            var second = Tables.Xlsx("Töötajate loend", TorHeaders.All.ToArray<object?>(),
                ["2", 38810140309d, "TAMM", "JAAN", new DateTime(2020, 1, 1), 1, "Tööleping", 2, "Kehtiv", null, null, null, null, null, null, null, null, "EE", null, null, null, null, null, null, null, null, 10235688, "Näidis OÜ"],
                ["1", 48712219406d, "MAASIKAS", "MARI", new DateTime(2024, 2, 15), 1, "Tööleping", 2, "Kehtiv", null, null, null, null, null, null, null, null, "EE", null, null, null, null, null, null, null, null, 10235688, "Näidis OÜ"]);
            var f1 = store.AddImport(company.Id, Importer.Read("tor-1.xlsx", first), first);
            var f2 = store.AddImport(company.Id, Importer.Read("tor-2.xlsx", second), second);

            Assert.Equal([f1.Id, f2.Id], store.Imports(company.Id).Select(f => f.Id));
            Assert.Equal(["MARI", "JAAN", "MARI"], store.TorEntries(company.Id).Select(e => e.Entry.FirstName));
            Assert.Equal(["JAAN", "MARI"], store.TorEntries(company.Id, f2.Id).Select(e => e.Entry.FirstName));
        }
    }

    [Fact]
    public void A_parse_that_does_not_belong_to_the_bytes_is_refused_and_the_encoding_and_problems_are_kept()
    {
        var (store, company, _) = Setup();
        using (store)
        {
            var bytes = MixedWorkbook();
            var parsed = Importer.Read("palgad.xlsx", bytes);
            Assert.Throws<ArgumentException>(() => store.AddImport(company.Id, parsed with { Sha256 = new string('0', 64) }, bytes));
            Assert.Throws<ArgumentException>(() => store.AddImport(company.Id, parsed with { Size = parsed.Size + 1 }, bytes));
            Assert.Throws<ArgumentException>(() => store.AddImport(company.Id, parsed, bytes.Concat(new byte[] { 0 }).ToArray()));
            Assert.Empty(store.Imports(company.Id));

            var upper = store.AddImport(company.Id, parsed with { Sha256 = parsed.Sha256.ToUpperInvariant() }, bytes);
            Assert.Equal(parsed.Sha256, upper.Sha256); // stored lower-case, whatever the caller wrote
            Assert.Null(upper.Encoding);

            var csv = "\"Kliendi konto\";\"Dok nr\";\"Makse kuupäev\";\"Saaja/maksja konto\";\"Saaja/maksja nimi\";\"Saaja/maksja pank\";\"Tühi (ei kasutata)\";\"Deebet/Kreedit (D/C)\";\"Summa\";\"Viitenumber\";\"Arhiveerimistunnus\";\"Selgitus\";\"Teenustasu\";\"VALUUTA TÄHIS\";\"Isikukood / Reg. nr\";\r\n"
                      + "\"EE162200221054367099\";\"26034\";\"eile\";\"EE4977\";\"StopFire OÜ\";\"689\";\"\";\"X\";\"-8500,00\";\"\";\"2026100802767783\";\"Firma SM\";\"0\";\"EUR\";\"\"\r\n";
            var csvBytes = CsvTableReader.Windows1257.GetBytes(csv);
            var swedbank = store.AddImport(company.Id, Importer.Read("statement.csv", csvBytes), csvBytes);
            Assert.Equal(CsvTableReader.BalticEncodingName, swedbank.Encoding);
            Assert.Equal(CsvTableReader.BalticEncodingName, Assert.Single(store.Imports(company.Id), f => f.Id == swedbank.Id).Encoding);
            var sheet = Assert.Single(store.Sheets(swedbank.Id));
            Assert.Equal([ImportProblem.BadDate, ImportProblem.BadMarker], sheet.Problems.Select(p => p.Code));
            Assert.Equal(Importer.Read("statement.csv", csvBytes).Sheets[0].Statement!.Problems, sheet.Problems); // what the parser said, as it said it
            Assert.Equal(sheet, store.Sheet(sheet.Id));

            // the reader's warning lands among the sheet's problems, so the stored rows never look complete when they are not
            var unclosed = Encoding.UTF8.GetBytes("Дата;Плательщик / Получатель;Номер счета;Назначение платежа;Сумма;Валюта\n2026-10-01;\"Mari Maasikas;LT1;palk;100,00;EUR\n2026-10-02;Jaan Tamm;LT2;palk;5,00;EUR\n");
            var paysera = store.AddImport(company.Id, Importer.Read("p.csv", unclosed), unclosed);
            var payseraSheet = Assert.Single(store.Sheets(paysera.Id));
            Assert.Contains(payseraSheet.Problems, p => p.Code == ImportProblem.ReaderWarning && p.Message.Contains("never closed"));
        }
    }

    [Fact]
    public void A_saved_layout_must_leave_the_merged_catalog_usable()
    {
        var (store, _, _) = Setup();
        using (store)
        {
            var copy = LayoutCatalog.Default.Find("lhv-et-long")! with { Id = "lhv-copy" };
            Assert.Contains("same header row", Assert.Throws<ImportException>(() => store.SaveLayout(copy)).Message);
            Assert.Empty(store.Layouts());

            var mine = new StatementLayout("my-bank", "My Bank", LayoutKind.Bank, ["Nimi", "Summa", "Kuupäev", "DC"], new LayoutRoles(null, "Kuupäev", "Nimi", "Summa", null, "DC"), DebitMarker: "D");
            store.SaveLayout(mine);
            Assert.Throws<ImportException>(() => store.SaveLayout(mine with { Id = "my-bank-2" })); // the same header row as a saved one
            store.SaveLayout(mine with { Bank = "Renamed" }); // the same id replaces itself
            Assert.Equal("Renamed", Assert.Single(store.Layouts()).Bank);
        }
    }

    [Fact]
    public void The_shipped_scripts_are_pinned()
    {
        // a shipped migration script is never edited: an existing firm file already ran it; a change goes in the next script
        var hashes = SqliteStore.MigrationScripts.Select(s => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(s.Replace("\r\n", "\n"))))).ToList();

        Assert.Equal(18, hashes.Count);
        Assert.Equal("c765c3c39d8e978730321685f8b5d5d0f69b47668a23679b819baec2b24ed59c", hashes[0]); // v1 as committed in 3c86599
        Assert.Equal("001c1f2471e82c2701c5dc910d6d6d158ac6b73fcef7e7eab78d9bde8097fcf7", hashes[1]); // v2 as committed in 5a89cc8
        Assert.Equal("9b309118542e3ea9e46d0ed0e928a41f255b66a5837c9b3be0a69559c2b5dda3", hashes[2]); // v3 as committed in d33c564
        Assert.Equal("5d8615b641ae61eb68019c89580dc294fe91a841b27fdd1cd85c75d95809adcd", hashes[3]); // v4 as committed in 1d47bf1
        Assert.Equal("59fcc4f15494178f7cfb6367345eeb2b62d210fd20bb8cc3d0569541529a71c1", hashes[4]); // v5 as committed in 53640df
        Assert.Equal("25a0f31daee23757ad8a200bd6db133fd80728bc87d20e215c8c85a70ee3185c", hashes[5]); // v6 as committed with S8
        Assert.Equal("96ada2814ee457411e1eadbeffa1d5b8594c72a4027bb0db476787dadc145a57", hashes[6]); // v7: the person's declaration choice
        Assert.Equal("d5ae5c9f31e14f442b460d0169c856a852afc9a7d71318396e0826a6d9fdccf5", hashes[7]); // v8: the card's employment type for every payment
        Assert.Equal("93414447e73b492fd305241ed3b653dfb6dc2761d72eeabbffac5270257dd67e", hashes[8]); // v9: the control date of the looked-up facts
        Assert.Equal("ef5545ac00858c075716eaf0f8981128b6b779d874a3bf558f9bba1413df7b14", hashes[9]); // v10: how the file labels the company's code
        Assert.Equal("b8ab416084fd8e6475426c77e490cd1038dd686897c91b5bbb5f77b34a230c40", hashes[10]); // v11: a row's payment split into parts
        Assert.Equal("09f7e5d2710df121fcd8f3e42cb02b14e63422f6b18d9e66211b6a45b41850a2", hashes[11]); // v12: a sent line's place in its file
        Assert.Equal("fef366e999b74fe36e304bfed49824f8e5de5a40de44b095c4dad52b035c3518", hashes[12]); // v13: a refused version settled by a later build
        Assert.Equal("c6db78d0968e721f5ee68d313e7386bf448e3cdcd7340a55a5a0ff829472cb9e", hashes[13]); // v14: the latest run summary of each company
        Assert.Equal("8d42954576a9b41850924bdf5a427a8af37d2f11e1e8351cf61e04b8070925ef", hashes[14]); // v15: the person's work ability and the application under it
        Assert.Equal("41ebc1eca8be27d9e16e47d3e11a8e7f7bb2ed46a857e5ab15d705811d5adead", hashes[15]); // v16: the application's day, the company's pay month, the month's amount typed by hand
        Assert.Equal("7bcb623b52714fa1353613a906cf682a96fc8e6a01920c4d044b6159e19c3c25", hashes[16]); // v17: the company's custom rules
        Assert.Equal("d79b3014450efbe44acbc7336613f74699a4331d7c62f2cf7e232b0989356c8e", hashes[17]); // v18: the custom rules kept per group (the saved rules grouped by the step's code)
    }

    [Fact]
    public void The_owners_layouts_are_kept_and_merged_over_the_defaults()
    {
        var (store, _, _) = Setup();
        using (store)
        {
            Assert.Empty(store.Layouts());
            var edited = LayoutCatalog.Default.Find("swedbank-et")! with { Notes = "muudetud" };
            var added = new StatementLayout("my-bank", "My Bank", LayoutKind.Bank, ["Nimi", "Summa", "Kuupäev", "DC"], new LayoutRoles(null, "Kuupäev", "Nimi", "Summa", null, "DC"), DebitMarker: "D");

            store.SaveLayout(edited);
            store.SaveLayout(added);
            store.SaveLayout(added with { Bank = "My Bank 2" }); // upsert

            Assert.Equal(["my-bank", "swedbank-et"], store.Layouts().Select(l => l.Id));
            var catalog = LayoutCatalog.Default.WithOverrides(store.Layouts());
            Assert.Equal("muudetud", catalog.Find("swedbank-et")!.Notes);
            Assert.Equal("My Bank 2", catalog.Find("my-bank")!.Bank);

            store.DeleteLayout("my-bank");
            Assert.Equal(["swedbank-et"], store.Layouts().Select(l => l.Id));

            var broken = added with { Roles = added.Roles with { Amount = "Puudub" } };
            Assert.Throws<ImportException>(() => store.SaveLayout(broken));
        }
    }

    [Fact]
    public void A_layout_stored_by_an_older_build_with_an_unusable_date_pattern_still_loads_and_can_be_deleted()
    {
        // the fifth audit, item 6: the save refuses it now, but one already stored must not stop the start or its own deletion
        var (store, _, _) = Setup();
        using (store)
        {
            var mine = new StatementLayout("my-bank", "My Bank", LayoutKind.Bank, ["Nimi", "Summa", "Kuupäev", "DC"], new LayoutRoles(null, "Kuupäev", "Nimi", "Summa", null, "DC"), DebitMarker: "D")
                with { DateFormats = ["%", "dd.MM.yyyy\\"] };
            Assert.Contains("date format", Assert.Throws<ImportException>(() => store.SaveLayout(mine)).Message);
            Assert.Contains("date format", Assert.Throws<ImportException>(() => store.SaveLayouts([mine])).Message);
            Assert.Empty(store.Layouts());

            store.ExecuteRaw("INSERT INTO statement_layout (id, json, updated_at) VALUES ($id, $json, '2026-11-01T00:00:00Z')",
                ("$id", mine.Id), ("$json", LayoutCatalog.ToJson(mine)));
            Assert.Equal(["my-bank"], store.Layouts().Select(l => l.Id));
            Assert.NotNull(LayoutCatalog.Default.WithOverrides(store.Layouts()).Find("my-bank"));
            store.DeleteLayout("my-bank");
            Assert.Empty(store.Layouts());
        }
    }

    [Fact]
    public void A_v1_store_is_upgraded_to_v2_with_its_payments_intact()
    {
        var path = Path.Combine(Path.GetTempPath(), $"satellestsd-{Guid.NewGuid():N}.db");
        try
        {
            Guid paymentId;
            using (var v1 = SqliteStore.OpenAtVersion(path, 1))
            {
                var company = v1.AddCompany("10235688", "Näidis OÜ");
                var period = v1.GetOrCreatePeriod(company.Id, 2026, 10);
                // v1 has neither the v4 source columns nor source_row_id: write the person and the line the v1 way
                var person = Person.New(company.Id, "Mari", "Maasikas", "48712219406") with
                {
                    Id = Guid.NewGuid(), FundedPensionMember = true, PensionRate = 0.02m, PensionCheckedOn = new DateOnly(2026, 11, 1), ResidencyCheckedOn = new DateOnly(2026, 11, 1), BasicExemptionApplied = true,
                };
                v1.ExecuteRaw(
                    """
                    INSERT INTO person (id, company_id, first_name, last_name, personal_code, residency, residency_checked_on, funded_pension_member, pension_rate, pension_checked_on,
                                        on_pension, exemption_applied, minimum_applies, a1_case)
                    VALUES ($id, $company, 'Mari', 'Maasikas', '48712219406', 'Resident', '2026-11-01', 1, '0.02', '2026-11-01', 0, 1, 1, 'None')
                    """,
                    ("$id", person.Id.ToString("N")), ("$company", company.Id.ToString("N")));
                var line = Draft(v1, period, person, LineAction.R, null);
                v1.ExecuteRaw(
                    """
                    INSERT INTO payment (id, period_id, person_id, section, line_number, version, action, status, line_json, created_at)
                    VALUES ($id, $period, $person, 'EE0201001', $line, 1, 'R', 'Accepted', $json, '2026-11-03T10:00:00.000Z')
                    """,
                    ("$id", (paymentId = Guid.NewGuid()).ToString("N")), ("$period", period.Id.ToString("N")), ("$person", person.Id.ToString("N")), ("$line", line.LineNumber),
                    ("$json", System.Text.Json.JsonSerializer.Serialize(line.Line, new System.Text.Json.JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull })));
                Assert.Equal(1L, v1.ScalarRaw<long>("SELECT MAX(version) FROM schema_version"));
                Assert.Equal(0L, v1.ScalarRaw<long>("SELECT COUNT(*) FROM sqlite_master WHERE name = 'import_file'"));
            }

            using var v2 = SqliteStore.Open(path);
            Assert.Equal((long)SqliteStore.SchemaVersion, v2.ScalarRaw<long>("SELECT MAX(version) FROM schema_version"));
            var company2 = v2.FindCompany("10235688")!;
            var period2 = Assert.Single(v2.Periods(company2.Id));
            var payment = Assert.Single(v2.Payments(period2.Id));
            Assert.Equal((paymentId, PaymentStatus.Accepted, (Guid?)null), (payment.Id, payment.Status, payment.SourceRowId));
            Assert.Empty(v2.Imports(company2.Id));
            Assert.Empty(v2.Layouts());

            var bytes = MixedWorkbook();
            var file = v2.AddImport(company2.Id, Importer.Read("palgad.xlsx", bytes), bytes);
            Assert.Equal(2, v2.Sheets(file.Id).Count);

            // the column the upgrade added works like on a fresh file: a line points at a row, and the file then stays
            var person2 = Assert.Single(v2.Persons(company2.Id));
            var row = v2.StatementRows(v2.Sheets(file.Id)[1].Id)[0];
            var linked = v2.AddPayment(Draft(v2, period2, person2, LineAction.R, row.Id));
            Assert.Equal(row.Id, Assert.Single(v2.Payments(period2.Id), p => p.Id == linked.Id).SourceRowId);
            Assert.Throws<InvalidOperationException>(() => v2.RemoveImport(file.Id));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static StoredPayment Draft(SqliteStore store, Period period, Person person, LineAction action, Guid? sourceRowId, string? lineNumber = null)
    {
        var facts = person.FactsFor(period.Year, 1);
        var result = Engine.Calculate(new TaxInput(PaymentTypes.Get("10"), 1000m, false, 700m), facts);
        var key = lineNumber ?? store.NewLineNumber(period.Id, Section.EE0201001);
        var line = DeclarationLineFactory.Create(key, 0, action, PaymentTypes.Get("10"), facts, person.PayeeId!, new DateOnly(period.Year, period.Month, 5), result);
        return StoredPayment.New(period.Id, person.Id, Section.EE0201001, line, facts, result, netPaid: result.Net, sourceRef: "LHV pank *1757 [2]", sourceRowId: sourceRowId);
    }
}
