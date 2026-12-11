using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using UniversityLoanFund.Application.Members;

namespace UniversityLoanFund.Infrastructure.Members;

public sealed class CourseMemberWorkbook : ICourseMemberWorkbook
{
    public static byte[] Export(string[] headers,IEnumerable<string[]> rows)
    {
        using var buffer=new MemoryStream();var template=new CourseMemberWorkbook().Template();buffer.Write(template);
        using(var zip=new ZipArchive(buffer,ZipArchiveMode.Update,true))
        {
            zip.GetEntry("xl/worksheets/sheet1.xml")!.Delete();
            var body=new XElement(Sheet+"worksheet",new XElement(Sheet+"sheetData",new[]{Row(1,headers)}.Concat(rows.Select((row,index)=>Row(index+2,row)))));
            Write(zip,"xl/worksheets/sheet1.xml",body.ToString(SaveOptions.DisableFormatting));
        }
        return buffer.ToArray();
    }
    public const int MaximumUploadBytes = 2 * 1024 * 1024;
    private static readonly XNamespace Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly string[] Headers = ["PersonnelCode", "FirstName", "LastName", "UserName", "Email", "MembershipYear", "MembershipMonth", "MembershipDay", "InitialShareRials", "OpeningBalanceRials"];
    public byte[] Template()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            Write(zip, "[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>");
            Write(zip, "_rels/.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Write(zip, "xl/workbook.xml", "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Members\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Write(zip, "xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            var sheet = new XElement(Sheet + "worksheet", new XElement(Sheet + "sheetViews", new XElement(Sheet + "sheetView", new XAttribute("workbookViewId", "0"), new XAttribute("rightToLeft", "1"))),
                new XElement(Sheet + "sheetData", Row(1, Headers), Row(2, ["0007", "عضو", "نمونه چهار", "member.four", "", "", "", "", "20000000", "0"])));
            Write(zip, "xl/worksheets/sheet1.xml", sheet.ToString(SaveOptions.DisableFormatting));
        }
        return buffer.ToArray();
    }
    public IReadOnlyList<MemberInput> Read(byte[] content)
    {
        if (content.Length is < 1 or > MaximumUploadBytes) throw new InvalidDataException("Invalid workbook size.");
        using var buffer = new MemoryStream(content, false);
        using var zip = new ZipArchive(buffer, ZipArchiveMode.Read);
        if (zip.Entries.Count > 100 || zip.Entries.Sum(x => x.Length) > 5 * 1024 * 1024 || zip.Entries.Any(x => x.FullName.Contains("vbaProject", StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("Unsupported workbook.");
        var workbook = ReadXml(zip, "xl/workbook.xml");
        var relationId = (string?)workbook.Descendants(Sheet + "sheet").FirstOrDefault()?.Attribute(XName.Get("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships"));
        var relation = ReadXml(zip, "xl/_rels/workbook.xml.rels").Root?.Elements().SingleOrDefault(x => (string?)x.Attribute("Id") == relationId);
        var target = (string?)relation?.Attribute("Target") ?? "";
        if ((string?)relation?.Attribute("TargetMode") == "External") throw new InvalidDataException("External worksheet is unsupported.");
        var sheetPath = target.StartsWith("/xl/", StringComparison.Ordinal) ? target[1..] : "xl/" + target;
        if (!sheetPath.StartsWith("xl/worksheets/", StringComparison.Ordinal) || sheetPath.Contains("..", StringComparison.Ordinal)) throw new InvalidDataException("Invalid worksheet.");
        var shared = zip.GetEntry("xl/sharedStrings.xml") is null ? [] : ReadXml(zip, "xl/sharedStrings.xml").Descendants(Sheet + "si").Select(x => string.Concat(x.Descendants(Sheet + "t").Select(v => v.Value))).ToArray();
        var worksheet = ReadXml(zip, sheetPath);
        if (worksheet.Descendants(Sheet + "f").Any()) throw new InvalidDataException("Use literal values, not formulas.");
        var rows = worksheet.Descendants(Sheet + "row").Select(row => ReadRow(row, shared)).Where(row => row.Any(x => x.Length > 0)).ToArray();
        if (rows.Length is < 2 or > 26 || !rows[0].SequenceEqual(Headers, StringComparer.Ordinal)) throw new InvalidDataException("Use the template headers and 1-25 data rows.");
        return rows.Skip(1).Select(c => new MemberInput { PersonnelCode = c[0], FirstName = c[1], LastName = c[2], UserName = c[3], Email = c[4],
            MembershipYear = c[5], MembershipMonth = c[6], MembershipDay = c[7], InitialShareRials = c[8], OpeningBalanceRials = c[9] }).ToArray();
    }
    private static string[] ReadRow(XElement row, string[] shared)
    {
        var values = Enumerable.Repeat("", 10).ToArray();
        var seen = new HashSet<int>();
        foreach (var cell in row.Elements(Sheet + "c"))
        {
            var reference = (string?)cell.Attribute("r") ?? "";
            var column = new string(reference.TakeWhile(char.IsAsciiLetter).ToArray());
            if (column.Length != 1 || column[0] is < 'A' or > 'J') throw new InvalidDataException("Unexpected column.");
            var index = column[0] - 'A';
            if (!seen.Add(index)) throw new InvalidDataException("Duplicate cell.");
            var raw = cell.Element(Sheet + "v")?.Value ?? "";
            var kind = (string?)cell.Attribute("t");
            values[index] = kind switch
            {
                "inlineStr" => string.Concat(cell.Descendants(Sheet + "t").Select(x => x.Value)),
                "s" => int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var slot) && slot >= 0 && slot < shared.Length ? shared[slot] : throw new InvalidDataException("Invalid shared string."),
                null or "n" or "str" => raw,
                _ => throw new InvalidDataException("Unsupported cell value.")
            };
            if (values[index].Length > 1000) throw new InvalidDataException("Cell is too long.");
        }
        return values;
    }
    private static XDocument ReadXml(ZipArchive zip, string path)
    {
        var entry = zip.GetEntry(path) ?? throw new InvalidDataException("Missing workbook part.");
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 5 * 1024 * 1024 });
        return XDocument.Load(reader);
    }
    private static XElement Row(int number, string[] values) => new(Sheet + "row", new XAttribute("r", number), values.Select((value, index) =>
        new XElement(Sheet + "c", new XAttribute("r", $"{(char)('A' + index)}{number}"), new XAttribute("t", "inlineStr"), new XElement(Sheet + "is", new XElement(Sheet + "t", value)))));
    private static void Write(ZipArchive zip, string path, string content)
    {
        using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
