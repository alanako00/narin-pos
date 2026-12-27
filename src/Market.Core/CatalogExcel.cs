using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

namespace Market.Core;

public static class CatalogExcel
{
    static readonly XNamespace Sheet="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    static readonly XNamespace Doc="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    static readonly XNamespace Rel="http://schemas.openxmlformats.org/package/2006/relationships";
    static readonly XNamespace Content="http://schemas.openxmlformats.org/package/2006/content-types";
    public static readonly string[] Headers=["Barcode","Product","Category","Cost (IQD)","Price (IQD)","Stock","Expiry","Brand","Unit","Minimum","Supplier","Unit label","Track stock"];
    public static byte[] Template()
    {
        using var output=new MemoryStream();
        using(var zip=new ZipArchive(output,ZipArchiveMode.Create,true))
        {
            void Save(string name,XElement element){using var stream=zip.CreateEntry(name).Open();element.Save(stream);}
            Save("[Content_Types].xml",new XElement(Content+"Types",
                new XElement(Content+"Default",new XAttribute("Extension","rels"),new XAttribute("ContentType","application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(Content+"Default",new XAttribute("Extension","xml"),new XAttribute("ContentType","application/xml")),
                new XElement(Content+"Override",new XAttribute("PartName","/xl/workbook.xml"),new XAttribute("ContentType","application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),
                new XElement(Content+"Override",new XAttribute("PartName","/xl/styles.xml"),new XAttribute("ContentType","application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml")),
                new XElement(Content+"Override",new XAttribute("PartName","/xl/worksheets/sheet1.xml"),new XAttribute("ContentType","application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"))));
            XElement Link(string type,string target)=>new(Rel+"Relationship",new XAttribute("Id","rId1"),new XAttribute("Type",Doc.NamespaceName+"/"+type),new XAttribute("Target",target));
            Save("_rels/.rels",new XElement(Rel+"Relationships",Link("officeDocument","xl/workbook.xml")));
            Save("xl/workbook.xml",new XElement(Sheet+"workbook",new XElement(Sheet+"sheets",
                new XElement(Sheet+"sheet",new XAttribute("name","Products"),new XAttribute("sheetId","1"),new XAttribute(Doc+"id","rId1")))));
            Save("xl/_rels/workbook.xml.rels",new XElement(Rel+"Relationships",Link("worksheet","worksheets/sheet1.xml"),
                new XElement(Rel+"Relationship",new XAttribute("Id","rId2"),new XAttribute("Type",Doc.NamespaceName+"/styles"),new XAttribute("Target","styles.xml"))));
            Save("xl/styles.xml",XElement.Parse("""
                <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <fonts count="1"><font><sz val="11"/><name val="Calibri"/></font></fonts>
                  <fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills>
                  <borders count="1"><border/></borders>
                  <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
                  <cellXfs count="2"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="49" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/></cellXfs>
                </styleSheet>
                """));
            Save("xl/worksheets/sheet1.xml",new XElement(Sheet+"worksheet",
                new XElement(Sheet+"cols",new XElement(Sheet+"col",new XAttribute("min",1),new XAttribute("max",1),new XAttribute("width",22),new XAttribute("customWidth",1),new XAttribute("style",1))),
                new XElement(Sheet+"sheetData",new XElement(Sheet+"row",new XAttribute("r",1),
                Headers.Select((x,i)=>new XElement(Sheet+"c",new XAttribute("r",$"{(char)('A'+i)}1"),new XAttribute("t","inlineStr"),
                    new XElement(Sheet+"is",new XElement(Sheet+"t",x))))))));
        }
        return output.ToArray();
    }

    public static List<Dictionary<string,string>> Read(Stream input)
    {
        using var zip=new ZipArchive(input,ZipArchiveMode.Read,true);
        if(zip.Entries.Count>4096||zip.Entries.Any(x=>x.Length>100_000_000)||zip.Entries.Sum(x=>x.Length)>100_000_000)throw new StoreError("Excel file is too large.");
        XElement ReadXml(string name)
        {
            using var data=(zip.GetEntry(name)??throw new StoreError("Invalid Excel workbook.")).Open();
            using var reader=System.Xml.XmlReader.Create(data,new System.Xml.XmlReaderSettings{
                DtdProcessing=System.Xml.DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=100_000_000
            });
            return XElement.Load(reader);
        }
        var workbook=ReadXml("xl/workbook.xml");
        bool date1904=(string?)workbook.Element(Sheet+"workbookPr")?.Attribute("date1904") is "1" or "true";
        var sheet=workbook.Descendants(Sheet+"sheet").FirstOrDefault()??throw new StoreError("Excel workbook has no sheets.");
        var relationship=ReadXml("xl/_rels/workbook.xml.rels").Elements(Rel+"Relationship")
            .SingleOrDefault(r=>(string?)r.Attribute("Id")== (string?)sheet.Attribute(Doc+"id"))??throw new StoreError("Invalid Excel worksheet.");
        string target=(string?)relationship.Attribute("Target")??"";
        if(target.Contains("..")||target.Contains(':')||(string?)relationship.Attribute("TargetMode")=="External")
            throw new StoreError("Invalid Excel worksheet.");
        var worksheet=ReadXml(target.StartsWith('/')?target.TrimStart('/'):"xl/"+target);
        var shared=zip.GetEntry("xl/sharedStrings.xml")!=null?ReadXml("xl/sharedStrings.xml").Elements(Sheet+"si")
            .Select(x=>string.Concat(x.Descendants(Sheet+"t").Select(t=>t.Value))).ToArray():[];
        var rows=worksheet.Descendants(Sheet+"sheetData").Elements(Sheet+"row").ToList();
        if(rows.Count is <1 or >20001)throw new StoreError("Excel import supports up to 20,000 products.");
        Dictionary<int,string> Values(XElement row)
        {
            var values=new Dictionary<int,string>();
            foreach(var c in row.Elements(Sheet+"c"))
            {
                if(c.Element(Sheet+"f")!=null)throw new StoreError("Replace Excel formulas with values before importing.");
                int column=0;foreach(char ch in ((string?)c.Attribute("r")??"").TakeWhile(char.IsAsciiLetterUpper)){column=column*26+ch-'A'+1;if(column>256)break;}
                if(column==0||column>256)continue;
                string value=(string?)c.Element(Sheet+"v")??"";
                var type=(string?)c.Attribute("t");
                if(type=="inlineStr")value=string.Concat(c.Descendants(Sheet+"t").Select(t=>t.Value));
                else if(type=="s")
                {
                    if(!int.TryParse(value,out int index)||index<0||index>=shared.Length)throw new StoreError("Invalid Excel shared string.");
                    value=shared[index];
                }
                else if(type=="e")throw new StoreError("Excel contains an error cell.");
                values[column]=value.Trim();
            }
            return values;
        }
        var headers=Values(rows[0]).Where(x=>x.Value.Length>0).ToDictionary(x=>x.Key,x=>x.Value);
        if(headers.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=headers.Count||
            Headers.Take(6).Any(h=>!headers.Values.Contains(h,StringComparer.OrdinalIgnoreCase)))
            throw new StoreError("Use the Excel import template headers.");
        var result=new List<Dictionary<string,string>>();
        foreach(var row in rows.Skip(1))
        {
            var values=Values(row);
            if(values.Values.All(string.IsNullOrWhiteSpace))continue;
            var item=headers.ToDictionary(x=>x.Value,x=>values.GetValueOrDefault(x.Key,""),StringComparer.OrdinalIgnoreCase);
            if(date1904&&item.TryGetValue("Expiry",out var expiry)&&double.TryParse(expiry,NumberStyles.Float,CultureInfo.InvariantCulture,out double serial))
                item["Expiry"]=(serial+1462).ToString(CultureInfo.InvariantCulture);
            result.Add(item);
        }
        return result;
    }

    public static string? ExpiryDate(string value)
    {
        if(string.IsNullOrWhiteSpace(value))return null;
        if(DateOnly.TryParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))return date.ToString("yyyy-MM-dd");
        if(double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out var serial)&&serial>=61&&serial<=2958465)
            return DateTime.FromOADate(serial).ToString("yyyy-MM-dd");
        throw new StoreError("Use YYYY-MM-DD for expiry.");
    }
}
