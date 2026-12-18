using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using SurveyX.Engine.Core;
using Xunit;

namespace SurveyX.Toolkit.Tests.Foundation;

public sealed class EngineeringWorkbenchTests
{
    private static SurveyProject Sample() => SurveyProject.Create("Control sample", 0,
        [new("P1",0,0,2),new("P2",3,0,2),new("P3",3,4,2),new("P4",0,4,2)],"Synthetic");
    private static MemoryStream Utf8(string value) => new(Encoding.UTF8.GetBytes(value));

    [Fact]
    public void LocalProjectSnapshotAndImmutableEdit()
    {
        var p=Sample(); var q=p.Edit(1,new("P2",4,0,2));
        Assert.Equal(3,p.Points[1].X);
        Assert.Equal(4,q.Points[1].X);
        Assert.Equal(p.Revision+1,q.Revision);
        using var buffer=new MemoryStream();
        SurveyExchange.WriteProject(buffer,q); buffer.Position=0;
        var restored=SurveyExchange.ReadProject(buffer, TestContext.Current.CancellationToken);
        Assert.Equal(q.Id,restored.Id); Assert.Equal(q.Revision,restored.Revision);
        Assert.Equal(q.Points.ToArray(),restored.Points.ToArray());
        Assert.Throws<ArgumentException>(()=>p.Edit(1,new("P1",4,0)));
        Assert.Throws<ArgumentException>(()=>p.ConvertTo(4326, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void CsvHandlesQuotedIdentifiersAndRejectsInvalidNumbers()
    {
        using var csv=Utf8("ID,Easting,Northing,Elevation\n\"P1\",10,20,30\nP2,13,24,\n");
        var p=SurveyExchange.ImportCsv(csv,"points",0,"Local benchmark", TestContext.Current.CancellationToken);
        Assert.Equal(2,p.Points.Length); Assert.Equal(30d,p.Points[0].Z!.Value); Assert.Null(p.Points[1].Z);
        Assert.Equal(64,p.SourceSha256!.Length);
        using var bad=Utf8("id,x,y\nP1,NaN,1\n");
        Assert.Throws<FormatException>(()=>SurveyExchange.ImportCsv(bad,"bad",0,"Unknown", TestContext.Current.CancellationToken));
        using var formula=Utf8("id,x,y\n=CMD,1,2\n");
        Assert.Throws<FormatException>(()=>SurveyExchange.ImportCsv(formula,"bad",0,"Unknown", TestContext.Current.CancellationToken));
        using var wrong=Utf8("id,longitude,latitude\nP1,10,20\n");
        Assert.Throws<FormatException>(()=>SurveyExchange.ImportCsv(wrong,"bad",0,"Unknown", TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ExcelReadsOnlyChosenWorksheetAndCachedNumbers()
    {
        using var file=new MemoryStream();
        using (var zip=new ZipArchive(file,ZipArchiveMode.Create,true))
        {
            void Add(string path,string xml)
            { using var w=new StreamWriter(zip.CreateEntry(path).Open());w.Write(xml); }
            Add("xl/workbook.xml","""<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Points" r:id="rId1"/></sheets></workbook>""");
            Add("xl/_rels/workbook.xml.rels","""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>""");
            Add("xl/worksheets/sheet1.xml","""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData><row r="1"><c r="A1" t="inlineStr"><is><t>ID</t></is></c><c r="B1" t="inlineStr"><is><t>X</t></is></c><c r="C1" t="inlineStr"><is><t>Y</t></is></c></row><row r="2"><c r="A2" t="inlineStr"><is><t>P1</t></is></c><c r="B2"><f>1+2</f><v>3</v></c><c r="C2"><v>4</v></c></row></sheetData></worksheet>""");
        }
        file.Position=0; var p=SurveyExchange.ImportExcel(file,"sheet",0,"Unknown","Points", TestContext.Current.CancellationToken);
        Assert.Single(p.Points); Assert.Equal(3,p.Points[0].X); Assert.Equal(4,p.Points[0].Y);
    }

    [Theory]
    [InlineData(3,0,32631,500000,0)]
    [InlineData(75,0,32643,500000,0)]
    [InlineData(75,0,32743,500000,10000000)]
    // Known WGS84 UTM control: central meridian at 40 degrees, rounded to millimetres.
    [InlineData(75,40,32643,500000,4427757.219)]
    public void UtmControlAndRoundTrip(double lon,double lat,int epsg,double easting,double northing)
    {
        var p=Wgs84Utm.Forward(lon,lat,epsg);
        Assert.InRange(Math.Abs(p.Easting-easting),0,0.015);
        Assert.InRange(Math.Abs(p.Northing-northing),0,0.015);
        var q=Wgs84Utm.Inverse(p.Easting,p.Northing,epsg);
        Assert.InRange(Math.Abs(q.Longitude-lon),0,1e-7);
        Assert.InRange(Math.Abs(q.Latitude-lat),0,1e-7);
        Assert.Throws<ArgumentException>(()=>Wgs84Utm.Forward(0,0,32643));
    }

    [Fact]
    public void GeometryClosureAndLevelReduction()
    {
        var p=Sample();
        var segment=SurveyCalculations.Segment(p.Points[0],p.Points[2],0);
        Assert.Equal(5,segment.DistanceMetres,9);
        Assert.Equal(36.869897645844,segment.GridBearingDegrees!.Value,9);
        Assert.Equal(12,SurveyCalculations.PolygonArea(p.Points,0,TestContext.Current.CancellationToken),9);
        Assert.Throws<ArgumentException>(()=>SurveyCalculations.PolygonArea([p.Points[0],p.Points[2],p.Points[1],p.Points[3]],0,TestContext.Current.CancellationToken));
        var traverse=SurveyCalculations.Bowditch([new(3,0),new(0,4),new(-2.9,-4)],0,0);
        Assert.Equal(0.1,traverse.EastMisclosure,9);
        Assert.Equal(0,traverse.Adjusted.Sum(v=>v.East),9);
        Assert.Equal(0,traverse.Adjusted.Sum(v=>v.North),9);
        var level=SurveyCalculations.Level(100,[new(1.5,0.5),new(0.6,1.1)],100.5);
        Assert.Equal(100.5,level.ReducedLevels[^1],9); Assert.Equal(0,level.Misclosure!.Value,9);
    }

    [Fact]
    public void RoadAndEarthworkAnalyticalControls()
    {
        var a=new SurveyPoint("A",0,0,2); var b=new SurveyPoint("B",4,0,2); var c=new SurveyPoint("C",0,3,2);
        var station=SurveyCalculations.StationOffset(a,b,c,0);
        Assert.Equal(0,station.Station,9); Assert.Equal(-3,station.RightOffset,9);
        var arc=SurveyCalculations.CircularArc(a,0,0,100,90,Math.PI*50);
        Assert.Equal(100,arc.X,9); Assert.Equal(100,arc.Y,9); Assert.Equal(90,arc.TangentBearing,9);
        var curve=SurveyCalculations.VerticalCurve(100,100,2,-2,50);
        Assert.Equal(100.5,curve.Elevation,9); Assert.Equal(50,curve.TurningStation!.Value,9);
        Assert.Equal(2,SurveyCalculations.TriangleElevation(a,b,c,1,1,0),9);
        var earth=SurveyCalculations.TriangleEarthwork(a,b,c,1,0);
        Assert.Equal(6,earth.Area,9); Assert.Equal(6,earth.Cut,9); Assert.Equal(0,earth.Fill,9);
        var mixed=SurveyCalculations.TriangleEarthwork(a with { Z=1 },b with { Z=-1 },c with { Z=-1 },0,0);
        Assert.Equal(0.5,mixed.Cut,9); Assert.Equal(2.5,mixed.Fill,9);
        Assert.Throws<ArgumentException>(()=>SurveyCalculations.TriangleElevation(a,b,c,10,10,0));
    }

    [Fact]
    public void StandardExportsDoNotInventHeightDatum()
    {
        var p=SurveyProject.Create("Geographic",4326,[new("P1",75,33,123)]);
        using var geo=new MemoryStream(); SurveyExchange.WriteGeoJson(geo,p,TestContext.Current.CancellationToken);
        using var json=JsonDocument.Parse(geo.ToArray());
        var coord=json.RootElement.GetProperty("features")[0].GetProperty("geometry").GetProperty("coordinates");
        Assert.Equal(2,coord.GetArrayLength()); Assert.Equal(75,coord[0].GetDouble()); Assert.Equal(33,coord[1].GetDouble());
        using var kml=new MemoryStream(); SurveyExchange.WriteKml(kml,p,TestContext.Current.CancellationToken); kml.Position=0;
        XNamespace ns="http://www.opengis.net/kml/2.2";
        Assert.Equal("75,33",XDocument.Load(kml).Descendants(ns+"coordinates").Single().Value);
        using var dxf=new MemoryStream(); SurveyExchange.WriteDxf(dxf,Sample(),true,TestContext.Current.CancellationToken);
        var text=Encoding.ASCII.GetString(dxf.ToArray());
        Assert.Contains("SURVEY_POINTS",text); Assert.Contains("SURVEY_LINES",text); Assert.Contains("EOF",text);
    }
}
