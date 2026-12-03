# SatellesTSD

A Windows desktop app for an accounting firm's monthly **andmepõhine TSD** (APA TSD): it reads the TÖR
export and the bank statements of a company, finds the salary payments per employee, lets the accountant
review them, computes the taxes, and writes the XBRL GL XML file for e-MTA — the work the firm's Excel macro
workbook did for the old Lisa 1 / Lisa 2 CSVs, for the regime that took over on 1 October 2026.

The design and every decision made while building it are in [docs/SatellesTSD-plan.md](docs/SatellesTSD-plan.md);
the reference material (the XBRL GL format, the payment-type mapping, the submission channels, the workbook's
VBA) is in [docs/reference](docs/reference).

## Requirements

| On the PC | Why |
|---|---|
| Windows 10 / 11, 64-bit | The release is a self-contained win-x64 build: no .NET runtime to install. |
| A folder for the store file | One SQLite file per firm, chosen on the first run; one user at a time. |
| Internet, for the register checks | EMTA's residency form and Pensionikeskus's membership page, one person per query. |
| An e-MTA account with the client's representation right | The XML file is uploaded by hand in e-MTA (X-tee comes later). |

## Install and update

1. Unpack `SatellesTSD-v<version>.zip` (or copy the folder) anywhere the user can write — not a network
   drive, not a build folder. Run `SatellesTSD.exe`.
2. First run: the window says no store is chosen yet and offers **Ava andmebaas…**, **Loo uus andmebaas…** (the
   suggested name is `SatellesTSD.db`; put it in a folder that is backed up) or **Jätka ilma andmebaasita**. When
   the remembered store is not found (moved, renamed, or on a network drive such as S: not connected yet) the window
   says where it looked and offers **Proovi uuesti**, **Otsi fail…**, **Loo uus andmebaas…** and **Jätka ilma
   andmebaasita**; going on without keeps the remembered file for the next start. The choice is remembered
   in `%AppData%\SatellesTSD\settings.json`, with the company and the month last shown, the window's size and
   place, the card's width and the persons grid's height, the Vaade choices (the log one line high, the persons
   grid salary-only) and the Seaded choice (the declaration's cut).
3. Updates come by themselves. At every start the program looks in the release folder on the office NAS
   (`S:\2. DOKUMENDID JA FAILID\IT\SatellesTsdUpdate`); when a newer version is there, the title says so
   ("SatellesTSD v0.10.0 — saadaval v0.11.0") and the Andmebaas menu's item reads "Uuenda v0.11.0…".
   The update window also opens by itself once, while the window is idle; there Enter means "Hiljem". The
   update copies the new version beside the program, checks it (size, checksum, that it is this program at
   that version, with its schemas), swaps the exe and the schemas folder in, starts the new version and closes
   the old one. The store and the settings are untouched; before the first upgrade of the store's own format
   a copy is left beside it (`firma.db.before-v<N>`). Should the new version not answer within a minute, the
   window asks whether to wait or to put the previous version back. "Kontrolli uuendusi" asks the folder again.
   Not offered for a copy run from a build folder or from a network drive (replace those by hand), and other
   open windows keep the old version until closed. A text file `SatellesTSD.update-folder.txt` beside the exe,
   naming another folder on its first line, is for trying a release on one PC.
   Going back by hand: close every SatellesTSD window; beside the exe, the hidden folder `.SatellesTSD-update`
   keeps the newest `previous-<stamp>` folder with the earlier `SatellesTSD.exe` and its `schemas` folder — copy
   both over the program's own and start it. If the store's format was upgraded meanwhile, the older program
   does not open the store and says to update the program: the copy from before the upgrade is offered back only
   right after an update that failed. To go back by hand all the same, with every window closed: rename `firma.db`
   to `firma.db.newer-v<N>` (N: the format the newer program brought), copy `firma.db.before-v<N>` to `firma.db`,
   and start the older program; whatever was entered after the upgrade is then in the `.newer` file only.
4. If the window ever fails, it writes `%AppData%\SatellesTSD\viga.log`; send that file along.

Command-line switches: `--store <file>` opens that store instead of the remembered one, once: the remembered
store, company and month stay as they were until a store is chosen in the window; `--settings <file>`
reads and writes the settings there instead of `%AppData%` (both take a path after them).

## A month, step by step

The commands sit in the menus — **Andmebaas** (the store, the updates, Sulge), **Ettevõte**, **Periood**
(import, search, the register lookups, the latest summary, Katkesta), **Isik** (a new person, a line by hand), **Tööriistad**
(the report, the calculator, the non-residents of every company), **Vaade** (the log one line high, one toggle; the persons grid showing only PALK NETO KOKKU
of the sources) and **Seaded** (the declaration's cut, step 6; **Palk kahe kehtiva lepingu korral**, how a salary is typed on a day two
contracts are in force: by the employment contract, asked on each payment, or by the contract begun latest; your own statement layouts in **Väljavõtte paigutused…**, which
lists every layout in force, reads a `.json` file holding one layout or a list of them with **Impordi failist…** (the
files are read by them at once, a stored file by **Loe uuesti** in Failid), writes
them all to a file with **Salvesta paigutused faili…** — the shape to start from: copy the nearest layout, change
the header, keep its id so the search's filters still apply to it — and deletes one of yours, the built-in
coming back; **Kohandatud reeglid…**, custom rules kept per group of companies: for now the basic exemption per payment
type, **Vaikimisi** (MTA's matrix and the card's „Maksuvaba tulu avaldus“, as without a rule), **Sees** (applied for
every person, the card's tick or not; with no tick the legal monthly amount) or **Väljas** (never applied on the type,
whatever the card says) — Sees and Väljas only on the types MTA's matrix allows the exemption on. The dialog lists the
groups — the built-in **Vaikimisi grupp** first, which can be edited but not renamed or deleted, then your own, added with
**Lisa…**, renamed with **Nimeta ümber…** and deleted with **Kustuta** (a group with companies asks first, naming how
many; they are left in no group) — and, for the group picked, its rules and the store's companies with a tick for those
in it. A company is in one group at a time or in none: ticking it in a group moves it out of the one named beside it,
and a company in no group computes by MTA's rules alone. **Taasta vaikimisi** puts every type of the group back;
**Salvesta** writes every change in one go (or none, if one is refused), **Loobu** drops them. The review checks by
them at once; a month's lines take them at its next **Koosta read**, whose log names the rules in force and their group.
**Reeglite tabel…** marks the cells they set ("väljas, kohandatud") and names them and the group above the grid,
**Simulatsioon…** runs the example with them, and **Kalkulaator…** sets and shuts the application's tick for a type they
decide);
the toolbar keeps the company and the month. Every table sorts on a header
click and has an **Otsi:** box that hides the rows without the text. The payments table has tabs: the
person picked, every payment of the month, one per category, the payments without a category, and
**Kategooriate konflikt** — the rows the search found under more than one category, settled or not.

1. **Periood**: pick the payment month (the previous month is offered). The company need not be picked
   when the files hold the TÖR export: it names the employer, and the program takes the company up or
   creates it. **Ettevõte** and **Uus ettevõte…** are for a month without a TÖR export; **Muuda
   ettevõtet…** changes the name and the code, and **Koodi liik failis** says what the file calls the
   payer's code when it is not an Äriregister code (a personal code, an MRR code). **Sulge
   ettevõte** puts the company shown away, so that the next files go to their own employer without a
   question; the choice holds until a company is picked again.
2. **Impordi failid…**: the TÖR export (`search-export…`) and every bank statement of the month
   (CSV or the bank's Excel; a file imported before is found again, never stored twice). When the export
   names another employer than the company shown, the program asks before switching to it. **Failid…**
   lists what the period uses; there a file is read again with the layouts in force (**Loe uuesti**: the
   decisions on its rows follow them), taken out of the period, or deleted from the store — one file,
   several picked, or all of them (**Vali kõik**), with one question.
3. **Otsi maksed**: the search over the statements — the persons grid (the Vahearuanne) and, per person,
   the payments found (the Otsingu kontroll) with the category, the payment type and whether it is declared.
   A statement row without a payee name (a fee, a card payment, a balance line) is listed too, under
   "— leidmata read —" with no category, so that every transaction is in front of you; it is never
   searched for a person, but you can name one. After an import the window offers the search at once — with the
   register check after it, the search alone, or not now. After every search and every month's register check a
   summary opens: the problems found, counted by kind (the search's, the payments', the registers'); a kind picked
   lists the persons or rows it concerns, and a double-click on a person goes to them in the main window. A check
   stopped midway is summarised by what it got to, and says so. **Periood › Viimane kokkuvõte…** opens the
   company's latest summary again, after a restart too. Its header names the custom rules (Seaded › Kohandatud
   reeglid…) that were in force at the run, if any, and the group they were the company's by — kept with the summary,
   so a later change or a renamed group does not rewrite it.
4. **Kontrolli registrid**: residency from EMTA, II-pillar membership and rate from Pensionikeskus, one
   person at a time; the person panel shows what was found and lets you confirm or set the facts by hand. A second
   run in the month reuses the answers it has; **Kontrolli registrist** on the person's card asks both registers
   again for that person, and when a fact set by hand differs from the answer, asks whether to take the register's.
   A person the check makes a non-resident loses the tick of **Maksuvaba avaldus** (every employee of the
   register starts with it), and so does one set a non-resident on the card; **Isik › Eemalda mitteresidentide
   maksuvaba avaldus** takes it off every non-resident of the month at once — for those who were non-residents
   already. A tick you set on a non-resident yourself stays. **Tööriistad › Mitteresidendid kõigis ettevõtetes…**
   looks through the whole store: every company's non-residents, whether the tick is on, and the lines on which
   the exemption was used for a non-resident (how many e-MTA holds, how many have a correction not sent yet);
   **Salvesta xlsx…** saves the list as it is shown. It changes nothing.
5. Review: change a payment's person, category, type or declaration in the grid, add a payment by hand
   (**Lisa rida…**), fix a person's facts in the panel (the exemption, the social-tax minimum). The grid's
   checks say what would be refused. Under the card's employment type, **Töötamise registri kanded** lists the
   person's rows of the month's register (type, state, start, end, pause), the one the persons grid shows marked
   "●" — where a payment's note names two contracts ("TÖR 1/601"), their dates and states are read there.
   **Vanaduspensionil** takes the minimum's tick off when ticked (unticked,
   it comes back); **Osaline või puuduv töövõime** leaves the tick alone, and a person with that status is never
   given the minimum, whatever the tick says. Under the status, **Töötukassa maksab sotsiaalmaksu (taotlus
   esitatud)** — open only while the status is ticked — has the state pay the social tax on the kuumäär of the
   month the pay is for: the month before the declared one where the company's card says **Töötasu makstakse
   järgmisel kuul** (the default), else the declared month. In the month the employment began, the application
   reached Töötukassa (**Taotlus esitatud**, a day on the person's card; empty = it stood before) or the employment
   ended, the kuumäär goes by the calendar days (886 : 31 × 22 = 628,77). Two months' pay in one month (holiday
   pay, a final pay), or anything else the program cannot see, is typed for the month under **Isik › Töötukassa osa
   sel kuul…**, up to two kuumäär; the build's notes say when to. The part goes to the earliest wage payments first, each at most its own base, only on the wage types (10, 33, 37, 120, 138, 167);
   the lines carry it as TSD_OPTV_SM_VAHENDUS ("SM vähendus (Töötukassa)" beside "SM suurendus" in the lines tab,
   the report and the tools) and the SM is reckoned on the rest. MTA accepts it only where Töötukassa itself has
   declared the person in the same or the previous month, which the program cannot see. The status has no
   end date: untick it when its term ends. **Tööriistad › Reeglite tabel…**, **Simulatsioon…** and **Kalkulaator…**
   have the same two ticks. A row that holds two things (a salary and a compensation in one
   transfer) is split by typing a smaller amount in **Summa**: the difference becomes a part of its own
   ("osa 2"; the row's own share is "osa 1") with its own person, category and type — it starts with no category, so it is not declared
   until given one — and a part's amount set to 0 takes the part out again.
6. **Deklaratsioon › Koosta read**: the declared lines with their taxes, one per payment, plus the zero
   line for a valid employment without pay. Build again after every change; it reconciles in place.
   The **Seaded** menu's one toggle chooses the cut, and remembers it: unticked, one line per payment (the default); ticked, one
   line per person and payment type with the month's payments added up and dated by the latest of
   them. Once a month's lines are on the server in one cut, the other is refused for that month.
7. **Ekspordi XML…**: one file for the month into the folder you pick (it asks first when payments ticked to
   declare are left out of the lines: refused, or held with their type); the checklist that follows says
   how to upload it in e-MTA (the same payment month; a confirmed declaration opened for changes first). A file
   not uploaded after all is taken back with **Tühista eksport**: its lines are drafts again, and the file
   written is renamed with `.tagasi-voetud` after its name, so it is not uploaded by mistake.
8. In e-MTA: upload the file, wait for the processing, read the outcome per line. Here: **Märgi üles
   laaditud**, then **Loe tagasiside…** with the feedback report if e-MTA gives it, or **Kinnita rida
   käsitsi** / **Lükka rida tagasi** per line. **Ajalugu…** shows every version of a key, when a sent
   line hides beneath a later draft.
9. **Märgi kinnitatuks** once the declaration is confirmed in e-MTA. A correction later: **Ava
   parandamiseks**, edit, **Koosta read** (M and T lines on the same keys), **Ekspordi XML…** with the
   PARANDUSPOHJUS. Reopened by mistake, nothing exported yet: the same button reads **Loobu
   parandamisest** and puts the month back to its confirmation when no draft line is left.
10. **Ekspordi aruanne…**: the report-details workbook (Vahearuanne with its sub-tables, TOR kontroll,
    Otsingu kontroll, the category sheets, a copy of every statement with "Vaste leitud", the declared
    lines) for the file.

Until 31 December 2027 the old Lisa 1 / Lisa 2 CSV upload still exists in e-MTA; the first months are run
in both, and the figures compared.

## Build

- .NET 10 SDK; Visual Studio 2026 or `dotnet` alone.
- `dotnet build SatellesTSD.sln` builds the app (`SatellesTSD`, WinForms), the core (`SatellesTSD.Core`:
  the tax engine, the XBRL GL writer, the imports, the matching, the review, the declaring, the report),
  the infrastructure (`SatellesTSD.Infrastructure`: the SQLite store, the Excel reader and writer, the
  register clients) and the two test projects.
- `dotnet test SatellesTSD.sln` runs the core tests (`SatellesTSD.Tests`, no window) and the window tests
  (`SatellesTSD.WindowTests`, which open the real window on a temporary store — they need a desktop session).
- The real test data (statements and reports of real companies) lives outside the repository and is never
  committed; the real-data tests pass vacuously without it.

## Publish a release

```powershell
powershell -ExecutionPolicy Bypass -File tools\Publish-Release.ps1
```

(Windows PowerShell's default policy does not run scripts; the switch allows this one run.) The script refuses
a dirty or unpushed tree, reads the version from `SatellesTSD\SatellesTSD.csproj` (`<Version>`, the one the
window title shows), publishes a self-contained win-x64 single-file build with the `schemas\apa-tsd` folder
beside the exe, puts `release\SatellesTSD-v<version>\` with a `release.txt` (version, commit, SHA-256) and a
zip next to it, and then sends the zip to the release folder on the NAS with a `latest.txt` naming it, written
last. Every copy of the program offers the new version at its next start. Raise `<Version>` before every
release; a version that is not above every version ever on offer there is refused (a withdrawn one counts:
the copies that installed it compare version numbers only, so a fix takes a number above the withdrawn one). `-LocalOnly` stops before the NAS;
`-ReleaseFolder` names another folder (the usual one is the constant in `Updater.cs`); `-Withdraw` puts the
previous release back on offer — it stops the copies that have not updated yet, and does not take the version
back from those that have (they go back by hand, as above); `-OutputFolder` sends the local output elsewhere. `-AllowDirty` is for trying
the script only: the output is then named `-dirty` and says so, and never goes to the NAS.
