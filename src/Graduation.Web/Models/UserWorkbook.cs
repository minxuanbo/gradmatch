using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using Graduation.Application.Users;

namespace Graduation.Web.Models;

// 只处理固定模板中的文本和整数，不执行公式，也不访问工作簿的外部资源。
public static class UserWorkbook
{
    public const string Mime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const int MaxBytes = 1024 * 1024;
    private static readonly string[] Headers = ["身份", "登录名", "姓名", "学号", "专业", "工号"];
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/package/2006/content-types";

    public static byte[] Template(List<UserOption> majors)
    {
        var sheet = Sheet(Headers, Enumerable.Repeat(new string[6], UserImport.MaxRows));
        var book = Book("用户导入", "填写说明");
        var validation = new XElement(S + "dataValidations",
            DropDown('A', "\"教师,学生\"", "请选择教师或学生。"));
        if (majors.Count > 0)
        {
            book.Add(new XElement(S + "definedNames", new XElement(S + "definedName",
                new XAttribute("name", "MajorList"), $"'填写说明'!$A$2:$A${majors.Count + 1}")));
            validation.Add(DropDown('E', "MajorList", "请从列表选择专业。"));
        }
        sheet.Add(validation);
        string[] tips = ["在“用户导入”表从第 2 行填写，保留表头和工作表名称。",
            "学生填写登录名、姓名、学号和专业，工号留空。",
            "教师填写登录名、姓名和工号，学号与专业留空。",
            "编号列按文本填写，保留前导零。请勿使用公式。",
            $"最多 {UserImport.MaxRows} 人。提交后系统自动分配同名角色并生成独立临时密码。"];
        var help = Sheet(["专业列表", "填写说明"], Enumerable.Range(0, Math.Max(tips.Length, majors.Count))
            .Select(i => new[] { majors.ElementAtOrDefault(i)?.Name ?? "", tips.ElementAtOrDefault(i) ?? "" }));
        return Write(book, sheet, help);
    }

    public static byte[] Passwords(IEnumerable<string[]> accounts) =>
        Write(Book("临时密码"), Sheet(["身份", "登录名", "姓名", "临时密码"], accounts));

    private static XElement DropDown(char column, string formula, string error) =>
        new(S + "dataValidation", new XAttribute("type", "list"), new XAttribute("allowBlank", 1),
            new XAttribute("showErrorMessage", 1), new XAttribute("error", error),
            new XAttribute("sqref", $"{column}2:{column}{UserImport.MaxRows + 1}"),
            new XElement(S + "formula1", formula));

    private static XElement Book(params string[] names) =>
        new(S + "workbook", new XAttribute(XNamespace.Xmlns + "r", R),
            new XElement(S + "sheets", names.Select((name, i) => new XElement(S + "sheet",
                new XAttribute("name", name), new XAttribute("sheetId", i + 1), new XAttribute(R + "id", $"rId{i+1}")))));

    private static XElement Sheet(string[] headers, IEnumerable<string[]> rows)
    {
        var columns = new XElement(S + "cols");
        for (int i = 1; i <= headers.Length; i++)
        {
            int width = headers[i - 1] switch
            {
                "身份" => 14, "专业" or "专业列表" => 34, "填写说明" => 88, "临时密码" => 40, _ => 24
            };
            columns.Add(new XElement(S + "col", new XAttribute("min", i), new XAttribute("max", i),
                new XAttribute("width", width), new XAttribute("customWidth", 1), new XAttribute("style", 1)));
        }
        var data = new XElement(S + "sheetData");
        int n = 0;
        foreach (var values in rows.Prepend(headers))
        {
            var row = new XElement(S + "row", new XAttribute("r", ++n),
                new XAttribute("ht", n == 1 ? 28 : 21), new XAttribute("customHeight", 1));
            for (int i = 0; i < values.Length; i++)
            {
                var cell = new XElement(S + "c", new XAttribute("r", $"{(char)('A'+i)}{n}"),
                    new XAttribute("s", n == 1 ? 2 : 1));
                if (!string.IsNullOrEmpty(values[i]))
                    cell.Add(new XAttribute("t", "inlineStr"), new XElement(S + "is", new XElement(S + "t", values[i])));
                row.Add(cell);
            }
            data.Add(row);
        }
        return new XElement(S + "worksheet",
            new XElement(S + "sheetViews", new XElement(S + "sheetView", new XAttribute("workbookViewId", 0),
                new XElement(S + "pane", new XAttribute("ySplit", 1), new XAttribute("topLeftCell", "A2"),
                    new XAttribute("activePane", "bottomLeft"), new XAttribute("state", "frozen")))), columns, data);
    }

    private static byte[] Write(XElement book, params XElement[] sheets)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            void Add(string path, XElement xml)
            {
                using var stream = zip.CreateEntry(path).Open();
                xml.Save(stream, SaveOptions.DisableFormatting);
            }
            XElement Link(int id, string type, string target) => new(P + "Relationship",
                new XAttribute("Id", $"rId{id}"), new XAttribute("Type", $"{R}/{type}"), new XAttribute("Target", target));
            XElement Part(string file, string type) => new(C + "Override", new XAttribute("PartName", "/xl/" + file),
                new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml." + type + "+xml"));
            var types = new XElement(C + "Types",
                new XElement(C + "Default", new XAttribute("Extension", "rels"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                Part("workbook.xml", "sheet.main"), Part("styles.xml", "styles"));
            var links = new XElement(P + "Relationships", Link(sheets.Length + 1, "styles", "styles.xml"));
            for (int i = 1; i <= sheets.Length; i++)
            {
                string path = $"worksheets/sheet{i}.xml";
                Add("xl/" + path, sheets[i - 1]);
                links.Add(Link(i, "worksheet", path));
                types.Add(Part(path, "worksheet"));
            }
            Add("[Content_Types].xml", types);
            Add("_rels/.rels", new XElement(P + "Relationships", Link(1, "officeDocument", "xl/workbook.xml")));
            Add("xl/workbook.xml", book);
            Add("xl/_rels/workbook.xml.rels", links);
            Add("xl/styles.xml", XElement.Parse($"""
                <styleSheet xmlns="{S}">
                  <fonts count="2"><font><sz val="11"/><name val="Microsoft YaHei"/></font><font><b/><color rgb="FFFFFFFF"/><sz val="11"/><name val="Microsoft YaHei"/></font></fonts>
                  <fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FF5944CF"/></patternFill></fill></fills>
                  <borders count="1"><border/></borders>
                  <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
                  <cellXfs count="3"><xf xfId="0"/><xf xfId="0" numFmtId="49" applyNumberFormat="1"/><xf xfId="0" fontId="1" fillId="2" applyFill="1" applyFont="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf></cellXfs>
                  <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
                </styleSheet>
                """));
        }
        return output.ToArray();
    }

    public static List<ImportLine> Read(Stream file)
    {
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        if (zip.Entries.Count > 100 || zip.Entries.Any(e => e.Length > 4_000_000) ||
            zip.Entries.Sum(e => e.Length) > 12_000_000)
            throw new InvalidDataException();

        XElement Load(string path)
        {
            using var stream = (zip.GetEntry(path) ?? throw new InvalidDataException()).Open();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4_000_000
            });
            return XElement.Load(reader);
        }
        var sheets = Load("xl/workbook.xml").Element(S + "sheets")?.Elements(S + "sheet").ToList();
        if (sheets is not [var first, var second] || (string?)first.Attribute("name") != "用户导入" ||
            (string?)second.Attribute("name") != "填写说明")
            throw new FormatException("请保留“用户导入”和“填写说明”两个工作表及原有顺序。");
        var id = (string?)first.Attribute(R + "id") ?? throw new InvalidDataException();
        var target = (string?)Load("xl/_rels/workbook.xml.rels").Elements(P + "Relationship")
            .FirstOrDefault(e => (string?)e.Attribute("Id") == id)?.Attribute("Target");
        if (target is not ("worksheets/sheet1.xml" or "/xl/worksheets/sheet1.xml"))
            throw new InvalidDataException();

        string Text(XElement? element) => element == null ? "" :
            string.Concat(element.Elements().Select(e => e.Name == S + "r" ? e.Element(S + "t")?.Value
                : e.Name == S + "t" ? e.Value : ""));
        string[] shared = zip.GetEntry("xl/sharedStrings.xml") == null ? [] :
            Load("xl/sharedStrings.xml").Elements(S + "si").Select(Text).ToArray();
        var data = Load("xl/worksheets/sheet1.xml").Element(S + "sheetData") ?? throw new InvalidDataException();
        List<ImportLine> rows = [];
        int last = 0;
        foreach (var row in data.Elements(S + "row"))
        {
            if (!int.TryParse((string?)row.Attribute("r"), out int number) || number <= last || (last == 0 && number != 1))
                throw new InvalidDataException();
            last = number;
            string[] fields = ["", "", "", "", "", ""];
            HashSet<string> seen = [];
            foreach (var cell in row.Elements(S + "c"))
            {
                var address = (string?)cell.Attribute("r") ?? "";
                if (address.Length < 2 || !seen.Add(address)) throw new InvalidDataException();
                if (cell.Element(S + "f") != null) throw new FormatException($"{address} 含公式，请粘贴为值。");
                string v = cell.Element(S + "v")?.Value ?? "";
                string value = (string?)cell.Attribute("t") switch
                {
                    "inlineStr" => Text(cell.Element(S + "is")),
                    "s" when int.TryParse(v, out var i) && i >= 0 && i < shared.Length => shared[i],
                    "str" => v,
                    null or "n" when v.Length <= 15 && v.All(char.IsAsciiDigit) => v,
                    _ => throw new FormatException($"{address} 的值无法识别，请将编号设为文本并重新填写。")
                };
                if (string.IsNullOrWhiteSpace(value)) continue;
                if (address[0] is < 'A' or > 'F' || address[1..] != number.ToString())
                    throw new FormatException($"第 {number} 行有多余列，请保留原模板的六列。");
                fields[address[0] - 'A'] = value.Trim();
            }
            if (number == 1)
            {
                if (!fields.SequenceEqual(Headers)) throw new FormatException("表头不匹配，请重新下载模板，保留六列的名称与顺序。");
            }
            else if (fields.Any(f => f.Length > 0))
            {
                if (rows.Count >= UserImport.MaxRows) throw new FormatException($"每次最多导入 {UserImport.MaxRows} 人，请分批上传。");
                rows.Add(new(number, fields[0], fields[1], fields[2], fields[3], fields[4], fields[5]));
            }
        }
        return rows;
    }
}
