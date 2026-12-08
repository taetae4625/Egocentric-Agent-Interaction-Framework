using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

internal sealed class TestResultsWorkbook
{
    private static readonly object WriteLock = new object();
    private static readonly XNamespace Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string WorkbookPart = "xl/workbook.xml";
    private const string WorkbookRels = "xl/_rels/workbook.xml.rels";
    private const string ContentTypes = "[Content_Types].xml";
    private const int SummaryHistoryHeaderRow = 6;
    private static readonly string[] SummaryHeaders =
    {
        "run_id", "timestamp", "range_name", "correct_count", "valid_responses", "errors", "accuracy_pct"
    };

    public string FilePath { get; }
    private readonly string sheetName;
    private readonly string[] headers;

    public TestResultsWorkbook(string filePath, string sheetName, string[] headers)
    {
        FilePath = filePath;
        this.sheetName = sheetName;
        this.headers = headers;
        lock (WriteLock)
        {
            if (File.Exists(FilePath))
            {
                try
                {
                    using (File.Open(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    {
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    throw WorkbookWriteError(ex);
                }
            }
        }
        Save(null);
    }

    public void Append(params string[] values)
    {
        AppendWithDistances(values);
    }

    internal void AppendWithDistances(string[] values, params (string Column, string Value)[] distances)
    {
        if (values.Length != headers.Length)
            throw new ArgumentException($"Sheet {sheetName} expects {headers.Length} columns.");

        Save(values, distances: distances);
    }

    public void AppendSummary(string runId, string range, long correct, long validResponses, long errors)
    {
        AppendSummaries(runId, (range, correct, validResponses, errors));
    }

    public void AppendSummaries(string runId,
        params (string Range, long Correct, long ValidResponses, long Errors)[] summaries)
    {
        string timestamp = DateTime.Now.ToString("o", CultureInfo.InvariantCulture);
        Save(null, summaries.Select(summary => new RunSummary(runId, timestamp,
            summary.Range, summary.Correct, summary.ValidResponses, summary.Errors)).ToArray());
    }

    private void Save(string[] values, RunSummary[] summaries = null,
        (string Column, string Value)[] distances = null)
    {
        lock (WriteLock)
        {
            string temporaryPath = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                bool exists = File.Exists(FilePath);
                if (exists)
                    File.Copy(FilePath, temporaryPath);

                using (var file = new FileStream(temporaryPath, FileMode.OpenOrCreate, FileAccess.ReadWrite))
                using (var archive = new ZipArchive(file, ZipArchiveMode.Update))
                {
                    if (!exists)
                        Initialize(archive);

                    XElement workbook = Read(archive, WorkbookPart);
                    XElement relationships = Read(archive, WorkbookRels);
                    XElement sheets = workbook.Element(Sheet + "sheets");
                    XElement entry = sheets.Elements(Sheet + "sheet")
                        .SingleOrDefault(sheet => (string)sheet.Attribute("name") == sheetName);

                    if (entry == null)
                        entry = CreateSheet(archive, workbook, sheets, relationships);
                    else if (values == null && summaries == null)
                        return;

                    string id = (string)entry.Attribute(Office + "id");
                    string target = (string)relationships.Elements(Rel + "Relationship")
                        .Single(relationship => (string)relationship.Attribute("Id") == id).Attribute("Target");
                    string part = target.StartsWith("/", StringComparison.Ordinal) ? target.TrimStart('/') : "xl/" + target;
                    XElement worksheet = Read(archive, part);
                    XElement sheetData = worksheet.Element(Sheet + "sheetData");

                    if (values != null)
                    {
                        int row = (int)sheetData.Elements(Sheet + "row")
                            .Last(element => element.Elements(Sheet + "c").Any(cell => CellColumn(cell) < headers.Length))
                            .Attribute("r") + 1;
                        WriteCells(sheetData, row, values, headers, 0);
                        if (distances != null && distances.Length > 0)
                        {
                            int distanceStartColumn = headers.Length + SummaryHeaders.Length + 2;
                            string[] distanceHeaders = distances.Select(distance => distance.Column).ToArray();
                            WriteCells(sheetData, 1, distanceHeaders, distanceHeaders, distanceStartColumn, true);
                            WriteCells(sheetData, row, distances.Select(distance => distance.Value).ToArray(),
                                distanceHeaders, distanceStartColumn);
                        }
                    }
                    else if (summaries != null)
                        WriteSummary(archive, sheetData, summaries);

                    if (values != null || summaries != null)
                    {
                        worksheet.Element(Sheet + "dimension")?.Remove();
                        Write(archive, part, worksheet);
                    }
                }

                if (exists)
                    ReplaceWorkbook(temporaryPath);
                else
                    File.Move(temporaryPath, FilePath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                throw WorkbookWriteError(ex);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
        }
    }

    private IOException WorkbookWriteError(Exception cause)
    {
        return new IOException($"Could not save '{FilePath}'. Close the workbook in Excel or any other app and try again. {cause.Message}", cause);
    }

    private void ReplaceWorkbook(string temporaryPath)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                File.Replace(temporaryPath, FilePath, null);
                return;
            }
            catch (Exception ex) when (attempt < 3 && (ex is IOException || ex is UnauthorizedAccessException))
            {
                // Windows can briefly hold the newly written workbook open.
                System.Threading.Thread.Sleep(25 * (attempt + 1));
            }
        }
    }

    private void WriteSummary(ZipArchive archive, XElement sheetData, RunSummary[] summaries)
    {
        int startColumn = headers.Length + 1;
        string[] sharedStrings = archive.GetEntry("xl/sharedStrings.xml") == null
            ? Array.Empty<string>()
            : Read(archive, "xl/sharedStrings.xml").Elements(Sheet + "si")
                .Select(item => string.Concat(item.Descendants(Sheet + "t").Select(text => text.Value))).ToArray();
        var history = new List<RunSummary>();
        var migrated = new List<RunSummary>();
        var historyRows = new List<int>();
        var legacyRuns = new HashSet<string>();
        var correctByRun = new Dictionary<string, long>();
        bool repairLegacyCounts = sheetName == "CountTester" || sheetName == "DistanceTester";
        int recordTypeColumn = Array.IndexOf(headers, "record_type");
        int runIdColumn = Array.IndexOf(headers, "run_id");
        int statusColumn = Array.IndexOf(headers, "status");
        int correctnessColumn = Array.IndexOf(headers, "is_correct");
        int firstNewRow = SummaryHistoryHeaderRow + 1;

        foreach (XElement row in sheetData.Elements(Sheet + "row").ToArray())
        {
            string Cell(int column)
            {
                XElement cell = row.Elements(Sheet + "c").FirstOrDefault(item => CellColumn(item) == column);
                if (cell == null)
                    return "";
                string value = (string)cell.Element(Sheet + "v");
                if ((string)cell.Attribute("t") == "s")
                    return sharedStrings[int.Parse(value, CultureInfo.InvariantCulture)];
                return value ?? string.Concat(cell.Descendants(Sheet + "t").Select(text => text.Value));
            }

            RunSummary ReadSummary(int run, int time, int range, int correct, int valid, int errors)
            {
                return new RunSummary(Cell(run), Cell(time), Cell(range),
                    ParseCount(Cell(correct)), ParseCount(Cell(valid)), ParseCount(Cell(errors)));
            }

            int rowNumber = (int)row.Attribute("r");
            string recordType = Cell(recordTypeColumn);
            if (repairLegacyCounts && recordType == "TRIAL" && Cell(statusColumn) == "OK")
            {
                string runId = Cell(runIdColumn);
                string correctness = Cell(correctnessColumn);
                if (correctness == "0" || correctness == "1")
                    legacyRuns.Add(runId);
                if (correctness == "1" || string.Equals(correctness, "TRUE", StringComparison.OrdinalIgnoreCase))
                {
                    correctByRun.TryGetValue(runId, out long correct);
                    correctByRun[runId] = correct + 1;
                }
            }
            if (rowNumber > SummaryHistoryHeaderRow && Cell(startColumn) != "")
            {
                history.Add(ReadSummary(startColumn, startColumn + 1, startColumn + 2,
                    startColumn + 3, startColumn + 4, startColumn + 5));
                historyRows.Add(rowNumber);
                firstNewRow = rowNumber + 1;
            }
            if (recordType == "SUMMARY")
            {
                migrated.Add(ReadSummary(Array.IndexOf(headers, "run_id"), Array.IndexOf(headers, "timestamp"),
                    Array.IndexOf(headers, "range_name"), Array.IndexOf(headers, "correct_count"),
                    Array.IndexOf(headers, "valid_responses"), Array.IndexOf(headers, "errors")));
                row.Elements(Sheet + "c").Where(cell => CellColumn(cell) < headers.Length).Remove();
                if (!row.HasElements)
                    row.Remove();
            }
        }

        RunSummary RepairCount(RunSummary run)
        {
            if (!legacyRuns.Contains(run.RunId) || !correctByRun.TryGetValue(run.RunId, out long correct) ||
                correct <= run.Correct || correct > run.ValidResponses)
                return run;

            return new RunSummary(run.RunId, run.Timestamp, run.Range, correct, run.ValidResponses, run.Errors);
        }

        for (int index = 0; index < history.Count; index++)
        {
            RunSummary repaired = RepairCount(history[index]);
            if (repaired == history[index])
                continue;

            history[index] = repaired;
            WriteCells(sheetData, historyRows[index], repaired.Values(), SummaryHeaders, startColumn);
        }

        migrated = migrated.Select(RepairCount).ToList();
        migrated.AddRange(summaries);
        foreach (RunSummary run in migrated)
            WriteCells(sheetData, firstNewRow++, run.Values(), SummaryHeaders, startColumn);
        history.AddRange(migrated);

        WriteCells(sheetData, 1, new[] { "CUMULATIVE SUMMARY", "", "range_name", "correct_count",
            "valid_responses", "errors", "accuracy_pct" }, SummaryHeaders, startColumn);
        WriteCells(sheetData, SummaryHistoryHeaderRow, SummaryHeaders, SummaryHeaders, startColumn, true);

        int totalRow = 2;
        foreach (var group in history.GroupBy(run => run.Range).OrderBy(group => group.Key == "ALL")
            .ThenByDescending(group => group.Key, StringComparer.Ordinal))
        {
            var total = new RunSummary("TOTAL", "", group.Key, group.Sum(run => run.Correct),
                group.Sum(run => run.ValidResponses), group.Sum(run => run.Errors));
            WriteCells(sheetData, totalRow++, total.Values(), SummaryHeaders, startColumn);
        }
    }

    private static long ParseCount(string value)
    {
        return long.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);
    }

    private sealed class RunSummary
    {
        public readonly string RunId;
        public readonly string Timestamp;
        public readonly string Range;
        public readonly long Correct;
        public readonly long ValidResponses;
        public readonly long Errors;

        public RunSummary(string runId, string timestamp, string range, long correct, long validResponses, long errors)
        {
            RunId = runId;
            Timestamp = timestamp;
            Range = string.IsNullOrEmpty(range) ? "ALL" : range;
            Correct = correct;
            ValidResponses = validResponses;
            Errors = errors;
        }

        public string[] Values()
        {
            var culture = CultureInfo.InvariantCulture;
            return new[]
            {
                RunId, Timestamp, Range, Correct.ToString(culture), ValidResponses.ToString(culture),
                Errors.ToString(culture), LLMTestManager.FormatAccuracy(Correct, ValidResponses)
            };
        }
    }

    private static void Initialize(ZipArchive archive)
    {
        Write(archive, ContentTypes, new XElement(Types + "Types",
            new XElement(Types + "Default", new XAttribute("Extension", "rels"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(Types + "Default", new XAttribute("Extension", "xml"),
                new XAttribute("ContentType", "application/xml")),
            ContentType(WorkbookPart, "spreadsheetml.sheet.main")));
        Write(archive, "_rels/.rels", new XElement(Rel + "Relationships",
            Relationship("rId1", "officeDocument", WorkbookPart)));
        Write(archive, WorkbookPart, new XElement(Sheet + "workbook", new XElement(Sheet + "sheets")));
        Write(archive, WorkbookRels, new XElement(Rel + "Relationships"));
    }

    private XElement CreateSheet(ZipArchive archive, XElement workbook, XElement sheets, XElement relationships)
    {
        int sheetId = sheets.Elements(Sheet + "sheet")
            .Select(sheet => (int)sheet.Attribute("sheetId")).DefaultIfEmpty().Max() + 1;
        string id = "rId" + Guid.NewGuid().ToString("N");
        string target = "worksheets/results_" + Guid.NewGuid().ToString("N") + ".xml";
        var entry = new XElement(Sheet + "sheet", new XAttribute("name", sheetName),
            new XAttribute("sheetId", sheetId), new XAttribute(Office + "id", id));
        sheets.Add(entry);
        relationships.Add(Relationship(id, "worksheet", target));

        string part = "xl/" + target;
        XElement types = Read(archive, ContentTypes);
        types.Add(ContentType(part, "spreadsheetml.worksheet"));
        Write(archive, ContentTypes, types);
        Write(archive, WorkbookPart, workbook);
        Write(archive, WorkbookRels, relationships);
        var sheetData = new XElement(Sheet + "sheetData");
        WriteCells(sheetData, 1, headers, headers, 0, true);
        Write(archive, part, new XElement(Sheet + "worksheet", sheetData));
        return entry;
    }

    private void WriteCells(XElement sheetData, int rowNumber, string[] values, string[] columns,
        int startColumn, bool header = false)
    {
        if (rowNumber > 1048576)
            throw new IOException($"Sheet {sheetName} reached Excel's row limit.");

        XElement next = sheetData.Elements(Sheet + "row")
            .FirstOrDefault(element => (int)element.Attribute("r") >= rowNumber);
        XElement row = next;
        if (next == null || (int)next.Attribute("r") != rowNumber)
        {
            row = new XElement(Sheet + "row", new XAttribute("r", rowNumber));
            if (next == null)
                sheetData.Add(row);
            else
                next.AddBeforeSelf(row);
        }

        XElement[] remaining = row.Elements(Sheet + "c")
            .Where(cell => CellColumn(cell) < startColumn || CellColumn(cell) >= startColumn + values.Length).ToArray();
        row.RemoveNodes();
        row.Add(remaining.Where(cell => CellColumn(cell) < startColumn));
        for (int column = 0; column < values.Length; column++)
        {
            string value = values[column];
            if (string.IsNullOrEmpty(value))
                continue;

            string reference = ColumnName(startColumn + column) + rowNumber.ToString(CultureInfo.InvariantCulture);
            var cell = new XElement(Sheet + "c", new XAttribute("r", reference));
            if (!header && columns[column] == "is_correct" && bool.TryParse(value, out bool correct))
            {
                cell.Add(new XAttribute("t", "b"), new XElement(Sheet + "v", correct ? 1 : 0));
            }
            else if (!header && IsNumericColumn(columns[column]) &&
                decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number))
            {
                cell.Add(new XElement(Sheet + "v", number.ToString(CultureInfo.InvariantCulture)));
            }
            else
            {
                string safeText = string.Concat(value.Take(32767).Select(character =>
                    XmlConvert.IsXmlChar(character) || char.IsSurrogate(character) ? character : '\uFFFD'));
                if (char.IsHighSurrogate(safeText[safeText.Length - 1]))
                    safeText = safeText.Substring(0, safeText.Length - 1);

                cell.Add(new XAttribute("t", "inlineStr"),
                    new XElement(Sheet + "is", new XElement(Sheet + "t",
                        new XAttribute(XNamespace.Xml + "space", "preserve"), safeText)));
            }
            row.Add(cell);
        }
        row.Add(remaining.Where(cell => CellColumn(cell) >= startColumn + values.Length));
    }

    private static int CellColumn(XElement cell)
    {
        int column = 0;
        foreach (char character in (string)cell.Attribute("r"))
        {
            if (character < 'A' || character > 'Z')
                break;
            column = column * 26 + character - 'A' + 1;
        }
        return column - 1;
    }

    private static string ColumnName(int column)
    {
        string name = "";
        for (int index = column + 1; index > 0; index = (index - 1) / 26)
            name = (char)('A' + (index - 1) % 26) + name;
        return name;
    }

    private static bool IsNumericColumn(string name)
    {
        return name == "case" || name == "trial" || name == "correct_count" ||
            name == "valid_responses" || name == "errors" ||
            name.EndsWith("_index", StringComparison.Ordinal) ||
            name.EndsWith("_deg", StringComparison.Ordinal) ||
            name.EndsWith("_distance", StringComparison.Ordinal) ||
            name.EndsWith("distance_m", StringComparison.Ordinal);
    }

    private static XElement Relationship(string id, string type, string target)
    {
        return new XElement(Rel + "Relationship", new XAttribute("Id", id),
            new XAttribute("Type", Office.NamespaceName + "/" + type), new XAttribute("Target", target));
    }

    private static XElement ContentType(string part, string type)
    {
        return new XElement(Types + "Override", new XAttribute("PartName", "/" + part),
            new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument." + type + "+xml"));
    }

    private static XElement Read(ZipArchive archive, string path)
    {
        using (Stream stream = archive.GetEntry(path).Open())
            return XElement.Load(stream);
    }

    private static void Write(ZipArchive archive, string path, XElement element)
    {
        archive.GetEntry(path)?.Delete();
        using (Stream stream = archive.CreateEntry(path).Open())
            element.Save(stream, SaveOptions.DisableFormatting);
    }
}
