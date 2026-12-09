using System.Globalization;
using Accommodation.Contracts;
using Accommodation.Contracts.Assets;
using Accommodation.Contracts.Import;
using Accommodation.Contracts.Setup;
using ClosedXML.Excel;

namespace Accommodation.Api.Infrastructure.Import;

/// <summary>One column of a migration sheet: the header the office sees, whether it is required and what goes in it.</summary>
public sealed record ImportColumn(string Header, bool Required, string Notes, string Example);

/// <summary>A sheet of a migration workbook; the key column is what rows are matched on (code, tag, employee number).</summary>
public sealed record ImportSheet(string Name, string Purpose, IReadOnlyList<ImportColumn> Columns);

public sealed record ImportDefinition(ImportDataset Dataset, string Title, string Description, string Permission,
    string GroupLabel, string UnitLabel, IReadOnlyList<ImportSheet> Sheets)
{
    public ImportDatasetDto ToDto() => new(Dataset, Title, Description, Permission, Sheets.Select(s => s.Name).ToList());
}

/// <summary>
/// The Excel migration templates: the single definition of each dataset's sheets and columns, used to render the
/// blank workbook the office fills in and to read it back. Column headers are matched case- and space-insensitively,
/// so a template re-saved by Excel with tidied headers still imports.
/// </summary>
public static class ImportTemplates
{
    private const string Yes = "yes / no";
    private static string Names<T>() where T : struct, System.Enum => string.Join(", ", System.Enum.GetNames<T>());

    public static readonly ImportDefinition Structure = new(ImportDataset.Structure, "Accommodation structure",
        "Sites, buildings, floors, rooms and beds. One row per bed; the hierarchy above it is created when missing and updated when the codes already exist. Occupancy is not set here (see Workers).",
        "Settings.Edit", "Building", "Beds",
        [
            new("Structure", "One row per bed.",
            [
                new("Site code", true, "Short code of the site, e.g. RYD-01. Created when new.", "RYD-01"),
                new("Site name", false, "Required when the site is new.", "Riyadh East Camp"),
                new("Site name (Arabic)", false, "Optional Arabic name.", "مجمع الرياض الشرقي"),
                new("City", false, "", "Riyadh"),
                new("Building code", true, "Unique across the estate, e.g. B1. Created when new.", "B3"),
                new("Building name", false, "Required when the building is new.", "Building 3"),
                new("Building name (Arabic)", false, "Optional Arabic name.", "مبنى 3"),
                new("Floor number", true, "0 = ground floor.", "1"),
                new("Floor name", false, "Defaults to \"Floor n\".", "First floor"),
                new("Floor name (Arabic)", false, "Optional Arabic name.", "الطابق الأول"),
                new("Room number", true, "Unique within the building.", "101"),
                new("Room type", false, "A code or name from Setup › Room types (built-in: Standard, Supervisor, Family, Isolation). Defaults to Standard.", "Standard"),
                new("Capacity", false, "Beds the room is built for; defaults to the number of bed rows.", "4"),
                new("Bed code", true, "Unique within the room, e.g. A, B, 1, 2.", "A"),
                new("Bed status", false, "Available, UnderMaintenance or OutOfService. Defaults to Available; occupied beds come from the Workers import.", "Available")
            ])
        ]);

    public static readonly ImportDefinition Employers = new(ImportDataset.Employers, "Employers and contracts",
        "Contracting companies and their accommodation contracts (period, contracted beds or rooms, allocated buildings). Existing employers and contract numbers are updated.",
        "Contracts.Edit", "Employer", "Contracts",
        [
            new("Employers", "One row per employer.",
            [
                new("Employer code", true, "Unique short code, e.g. ALF.", "ALF"),
                new("Employer name", true, "", "Al Fanar Contracting"),
                new("Employer name (Arabic)", false, "Optional Arabic name.", "الفنار للمقاولات")
            ]),
            new("Contracts", "One row per contract.",
            [
                new("Employer code", true, "Must exist in the Employers sheet or in the system.", "ALF"),
                new("Contract number", true, "Unique.", "CT-2026-014"),
                new("Start date", true, "yyyy-mm-dd or an Excel date.", "2026-01-01"),
                new("End date", true, "yyyy-mm-dd or an Excel date; not before the start.", "2026-12-31"),
                new("Unit", false, "Beds (default), Rooms or Specific rooms.", "Beds"),
                new("Contracted beds", false, "Required for a contract by beds: 0 to 100000.", "120"),
                new("Contracted rooms", false, "For a contract by rooms: 1 to 100000.", ""),
                new("Beds per room", false, "For a contract by rooms: 1 to 50; the contracted beds are rooms × beds per room.", ""),
                new("Rooms", false, "For a contract by specific rooms: building code/room number pairs separated by commas, e.g. B1/101, B1/102. The rooms are the employer's alone while the contract runs.", ""),
                new("Buildings", false, "Building codes separated by commas (informational allocation; the rooms' buildings are added).", "B1, B2"),
                new("Active", false, $"{Yes}; defaults to yes. \"no\" records a terminated contract.", "yes"),
                new("Notes", false, "", "")
            ])
        ]);

    public static readonly ImportDefinition Workers = new(ImportDataset.Workers, "Workers and current assignments",
        "Workers with their master data and, when housed today, the bed they occupy. A row whose employee number already exists is linked to that worker (master data refreshed, bed assigned if they have none) instead of creating a duplicate. Duplicate national IDs are rejected.",
        "Workers.Edit", "Building", "Housed workers",
        [
            new("Workers", "One row per worker.",
            [
                new("Employee number", true, "Unique; the link to the HR record.", "EMP10234"),
                new("Full name", true, "", "Rahim Uddin"),
                new("Full name (Arabic)", false, "The name in Arabic letters, optional.", "رحيم الدين"),
                new("Employer code", true, "Must exist.", "ALF"),
                new("Nationality", false, "A code or name from Setup › Nationalities.", "Bangladeshi"),
                new("National ID", true, "National ID or Iqama number, at least 5 characters, unique.", "2345678901"),
                new("Phone", false, "", "0551234567"),
                new("Expected check-out", false, "yyyy-mm-dd or an Excel date.", ""),
                new("National ID expiry", false, "Expiry of the national ID / Iqama, yyyy-mm-dd or an Excel date.", "2027-06-30"),
                new("Category", false, "A code or name from Setup › Worker categories (built-in: Labour, Skilled, Supervisor, Driver, Staff, Other); used for bed recommendations.", "Labour"),
                new("Shift", false, $"{Names<WorkShift>()}; used for bed recommendations.", "Day"),
                new("Building code", false, "Fill the three bed columns to record the worker's current bed.", "B1"),
                new("Room number", false, "", "105"),
                new("Bed code", false, "The bed must be free (Available, or Reserved for this worker).", "B")
            ])
        ]);

    public static readonly ImportDefinition Assets = new(ImportDataset.Assets, "Assets",
        "The equipment register: AC units, water heaters, fridges, extinguishers… Existing tags are updated.",
        "Assets.Edit", "Building", "Assets",
        [
            new("Assets", "One row per asset.",
            [
                new("Tag", true, "Unique label printed on the equipment.", "B1-AC-0012"),
                new("Name", true, "", "Split AC unit"),
                new("Name (Arabic)", false, "Optional Arabic name.", "وحدة تكييف سبليت"),
                new("Category", true, Names<AssetCategory>(), "HVAC"),
                new("Status", false, $"{Names<AssetStatus>()}. Defaults to InService.", "InService"),
                new("Building code", true, "Must exist.", "B1"),
                new("Room number", false, "Room in that building.", "105"),
                new("Bed code", false, "Bed in that room (for bed-mounted items).", ""),
                new("Serial number", false, "", "GR-8812-X"),
                new("Manufacturer", false, "A code or name from Setup › Asset manufacturers.", "Gree"),
                new("Model", false, "A code or name from Setup › Asset models, belonging to that manufacturer.", "GWC18"),
                new("Purchase date", false, "yyyy-mm-dd or an Excel date.", "2024-03-15"),
                new("Purchase cost", false, "Number, SAR.", "1850"),
                new("Warranty end", false, "yyyy-mm-dd or an Excel date; not before the purchase date.", "2026-03-15"),
                new("Notes", false, "", "")
            ])
        ]);

    public static readonly ImportDefinition Maintenance = new(ImportDataset.Maintenance, "Open maintenance requests",
        "The corrective backlog still open at cutover. Each row becomes a request numbered MR-yyyy-nnnn; a row that repeats an open request for the same room and description is skipped.",
        "Maintenance.Edit", "Building", "Open requests",
        [
            new("Requests", "One row per open request.",
            [
                new("Building code", true, "Must exist.", "B1"),
                new("Room number", false, "", "105"),
                new("Bed code", false, "", ""),
                new("Asset tag", false, "Links the request to a registered asset.", "B1-AC-0012"),
                new("Category", true, "A code or name from Setup › Maintenance request categories (built-in: Electrical, Plumbing, HVAC, Furniture, Civil, Cleaning, Other).", "HVAC"),
                new("Priority", false, $"{Names<MaintenancePriority>()}. Defaults to Normal.", "High"),
                new("Status", false, "New, Assigned, InProgress or OnHold. Defaults to New (Assigned needs a technician).", "Assigned"),
                new("Description", true, "What is wrong, up to 2000 characters.", "AC not cooling"),
                new("Reported at", false, "yyyy-mm-dd hh:mm or an Excel date; defaults to the import time.", "2026-11-28 09:30"),
                new("Reported by", false, "Name of the person who raised it.", "Camp supervisor"),
                new("Technician employee number", false, "Employee number of a system user; sets the assignee.", "EMP1001"),
                new("Due at", false, "Defaults from the priority's SLA.", ""),
                new("Affects bed availability", false, $"{Yes}; defaults to no.", "no"),
                new("Legacy reference", false, "Old ticket number, kept in the request's first event.", "TKT-5521")
            ])
        ]);

    public static readonly IReadOnlyList<ImportDefinition> All = [Structure, Employers, Workers, Assets, Maintenance];

    public static ImportDefinition For(ImportDataset dataset) => All.First(d => d.Dataset == dataset);

    /// <summary>The blank template: data sheets with styled headers, plus a "How to fill" sheet with one line per column.</summary>
    public static byte[] Render(ImportDefinition def)
    {
        using var wb = new XLWorkbook();
        foreach (var sheet in def.Sheets)
        {
            var ws = wb.AddWorksheet(sheet.Name);
            for (var c = 0; c < sheet.Columns.Count; c++)
            {
                var col = sheet.Columns[c];
                var cell = ws.Cell(1, c + 1);
                cell.Value = col.Header;
                cell.Style.Font.SetBold();
                cell.Style.Fill.SetBackgroundColor(XLColor.FromHtml(col.Required ? "#FFE8CC" : "#E9ECEF"));
                ws.Column(c + 1).Width = Math.Max(14, Math.Min(40, Math.Max(col.Header.Length, col.Example.Length) + 4));
                ws.Column(c + 1).Style.NumberFormat.Format = "@";
            }
            ws.SheetView.FreezeRows(1);
        }

        var help = wb.AddWorksheet("How to fill");
        help.Cell(1, 1).Value = def.Title;
        help.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
        help.Cell(2, 1).Value = def.Description;
        help.Cell(3, 1).Value = "Required columns have an orange header. Leave optional cells empty rather than writing \"N/A\". Dates may be typed as yyyy-mm-dd or as Excel dates. Run a check (dry run) first; nothing is written until every row is valid.";
        var row = 5;
        foreach (var sheet in def.Sheets)
        {
            help.Cell(row, 1).Value = $"Sheet \"{sheet.Name}\" — {sheet.Purpose}";
            help.Cell(row, 1).Style.Font.SetBold();
            row++;
            foreach (var (h, i) in new[] { "Column", "Required", "Notes", "Example" }.Select((h, i) => (h, i)))
            {
                help.Cell(row, i + 1).Value = h;
                help.Cell(row, i + 1).Style.Font.SetBold();
                help.Cell(row, i + 1).Style.Fill.SetBackgroundColor(XLColor.FromHtml("#E9ECEF"));
            }
            row++;
            foreach (var col in sheet.Columns)
            {
                help.Cell(row, 1).Value = col.Header;
                help.Cell(row, 2).Value = col.Required ? "yes" : "";
                help.Cell(row, 3).Value = col.Notes;
                help.Cell(row, 4).Value = col.Example;
                row++;
            }
            row++;
        }
        help.Column(1).Width = 30; help.Column(2).Width = 10; help.Column(3).Width = 90; help.Column(4).Width = 24;
        help.Column(3).Style.Alignment.WrapText = true;

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public static string FileName(ImportDefinition def) => $"migration-{def.Dataset.ToString().ToLowerInvariant()}-template.xlsx";

    // ---- Reading ---------------------------------------------------------------------------------

    /// <summary>A parsed data row: values by normalised header, with the sheet and 1-based Excel row for messages.</summary>
    public sealed class Row(string sheet, int number, Dictionary<string, string> values)
    {
        public string Sheet { get; } = sheet;
        public int Number { get; } = number;

        public string? Text(string header) => values.GetValueOrDefault(Normalize(header)) is { Length: > 0 } v ? v : null;
        public string Required(string header, List<string> errors)
        {
            var v = Text(header);
            if (v is null) errors.Add($"{header} is required.");
            return v ?? "";
        }
        public string? Max(string header, int max, List<string> errors)
        {
            var v = Text(header);
            if (v is { Length: var l } && l > max) errors.Add($"{header} must be at most {max} characters.");
            return v;
        }
        public int? Int(string header, List<string> errors)
        {
            var v = Text(header);
            if (v is null) return null;
            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return i;
            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && Math.Abs(d - Math.Round(d)) < 0.0001) return (int)Math.Round(d);
            errors.Add($"{header} must be a whole number.");
            return null;
        }
        public decimal? Decimal(string header, List<string> errors)
        {
            var v = Text(header);
            if (v is null) return null;
            if (decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var m)) return m;
            errors.Add($"{header} must be a number.");
            return null;
        }
        public DateOnly? Date(string header, List<string> errors)
        {
            var v = Text(header);
            if (v is null) return null;
            if (DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
            if (System.DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)) return DateOnly.FromDateTime(dt);
            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > 20000 and < 80000) return DateOnly.FromDateTime(System.DateTime.FromOADate(serial));
            errors.Add($"{header} is not a date (use yyyy-mm-dd).");
            return null;
        }
        public DateTimeOffset? DateTime(string header, List<string> errors)
        {
            var v = Text(header);
            if (v is null) return null;
            if (System.DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt)) return new DateTimeOffset(dt, TimeSpan.Zero);
            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > 20000 and < 80000) return new DateTimeOffset(System.DateTime.FromOADate(serial), TimeSpan.Zero);
            errors.Add($"{header} is not a date/time (use yyyy-mm-dd hh:mm).");
            return null;
        }
        public bool? Bool(string header, List<string> errors)
        {
            var v = Text(header)?.ToLowerInvariant();
            if (v is null) return null;
            if (v is "yes" or "y" or "true" or "1" or "x") return true;
            if (v is "no" or "n" or "false" or "0") return false;
            errors.Add($"{header} must be yes or no.");
            return null;
        }
        /// <summary>A code or name from a Setup reference list; the canonical code is returned.</summary>
        public string? Lookup(LookupSet set, string header, List<string> errors, string? parentCode = null)
        {
            var v = Text(header);
            if (v is null) return null;
            if (set.TryResolve(v, out var code, parentCode)) return code;
            errors.Add($"{header}: {set.UnknownMessage(v, parentCode)}");
            return null;
        }
        public T? Enum<T>(string header, List<string> errors, params T[] allowed) where T : struct, System.Enum
        {
            var v = Text(header);
            if (v is null) return null;
            if (System.Enum.TryParse<T>(v.Replace(" ", "").Replace("-", "").Replace("_", ""), ignoreCase: true, out var e) && System.Enum.IsDefined(e) && (allowed.Length == 0 || allowed.Contains(e))) return e;
            errors.Add($"{header} must be one of: {string.Join(", ", allowed.Length == 0 ? System.Enum.GetNames<T>() : allowed.Select(a => a.ToString()))}.");
            return null;
        }
    }

    /// <summary>
    /// Opens the workbook and reads every data sheet of the definition. A missing sheet is an error only when the
    /// workbook has a single sheet that is not it; a single-sheet workbook is taken as that one sheet regardless
    /// of its name, so files exported from another system import without renaming.
    /// </summary>
    public static Dictionary<string, List<Row>> Read(ImportDefinition def, byte[] bytes, List<string> fileErrors)
    {
        var result = def.Sheets.ToDictionary(s => s.Name, _ => new List<Row>());
        XLWorkbook wb;
        try { wb = new XLWorkbook(new MemoryStream(bytes)); }
        catch (Exception ex) { fileErrors.Add($"The file is not an Excel workbook (.xlsx): {ex.Message}"); return result; }
        using (wb)
        {
            var dataSheets = wb.Worksheets.Where(w => !w.Name.Equals("How to fill", StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var sheet in def.Sheets)
            {
                var ws = dataSheets.FirstOrDefault(w => w.Name.Equals(sheet.Name, StringComparison.OrdinalIgnoreCase))
                         ?? (def.Sheets.Count == 1 && dataSheets.Count == 1 ? dataSheets[0] : null);
                if (ws is null) { fileErrors.Add($"Sheet \"{sheet.Name}\" was not found in the workbook."); continue; }

                var headers = new Dictionary<int, string>();
                var headerRow = ws.Row(1);
                foreach (var cell in headerRow.CellsUsed()) headers[cell.Address.ColumnNumber] = Normalize(cell.GetString());
                var missing = sheet.Columns.Where(c => c.Required && !headers.ContainsValue(Normalize(c.Header))).Select(c => c.Header).ToList();
                if (missing.Count > 0) { fileErrors.Add($"Sheet \"{sheet.Name}\" is missing the column(s): {string.Join(", ", missing)}."); continue; }

                foreach (var r in ws.RowsUsed().Skip(1))
                {
                    var values = new Dictionary<string, string>();
                    foreach (var (col, header) in headers)
                    {
                        var cell = r.Cell(col);
                        var text = cell.DataType switch
                        {
                            XLDataType.DateTime => cell.GetDateTime().ToString(cell.GetDateTime().TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                            XLDataType.Number => cell.GetDouble().ToString("0.####", CultureInfo.InvariantCulture),
                            XLDataType.Boolean => cell.GetBoolean() ? "yes" : "no",
                            _ => cell.GetString()
                        };
                        text = text.Trim();
                        if (text.Length > 0) values[header] = text;
                    }
                    if (values.Count > 0) result[sheet.Name].Add(new Row(sheet.Name, r.RowNumber(), values));
                }
            }
        }
        return result;
    }

    public static string Normalize(string header) => new(header.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
