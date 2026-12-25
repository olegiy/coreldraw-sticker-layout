using Corel.Interop.VGCore;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using Picture = System.Drawing.Bitmap;

namespace StickerLayout;

internal readonly record struct Box(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Top => Y + H;
    public double CX => X + W/2;
    public double CY => Y + H/2;
    public bool Intersects(Box b) => X < b.Right && Right > b.X && Y < b.Top && Top > b.Y;
    public double Distance(Box b) => Math.Sqrt(Math.Pow(Math.Max(0, Math.Max(X-b.Right,b.X-Right)), 2)+
        Math.Pow(Math.Max(0,Math.Max(Y-b.Top,b.Y-Top)), 2));
    public double Overhang(Box b) => Math.Max(Math.Max(X-b.X,b.Right-Right), Math.Max(Y-b.Y,b.Top-Top));
    public static Box Union(IEnumerable<Box> input)
    {
        var boxes=input.ToArray();
        double x=boxes.Min(b=>b.X), y=boxes.Min(b=>b.Y);
        return new(x,y,boxes.Max(b=>b.Right)-x,boxes.Max(b=>b.Top)-y);
    }
    public Box Relative(Box b) => this with { X = X-b.X, Y = Y-b.Y };
    public Box Rotated(double height) => new(height-Y-H,X,H,W);
}

internal sealed record Part(string SourceLayer, string TargetLayer, int[] Ids, Box Offset, bool HasCut, bool Printable);
internal sealed class Artwork
{
    public required int Number;
    public required string Name;
    public required Part[] Parts;
    public required Box Bounds;
    public double Width => Bounds.W;
    public double Height => Bounds.H;
    public string? Warning;
    public required string Status;
    public int? Quantity;
    public bool UnclearQuantity;
    public Picture? Picture;
    public string Key = "";
    public List<int> Selection = [];
    public int Instances = 1;
    public string Title => DisplayTitle(false);
    public string DisplayTitle(bool english) => Name==$"Вид {Number}" ? (english ? $"Design {Number}" : Name)
        : english ? $"#{Number} {Name}" : $"№{Number} {Name}";
}
internal sealed record ScanResult(Artwork[] Arts, string Notice, Func<bool> Restore);

internal static partial class Drawing
{
    private const string PrintName="Наклейки", NotesName="Подписи блоков";
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
    private static Shape[] All(Shapes values) => Enumerable.Range(1, values.Count).Select(index => values[index]).ToArray();
    private static Shape[] All(ShapeRange values) => Enumerable.Range(1, values.Count).Select(index => values[index]).ToArray();
    private static bool Near(double a, double b) => Math.Abs(a-b)<=0.006;
    public static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b),StringComparison.OrdinalIgnoreCase);
    private static void Check(bool success,string russian,string english) { if(!success)throw new LayoutMessageException(russian,english); }
    private sealed record Item(Shape Shape, int Id, string Layer, Box Box, Shape[] Cuts, int? Label);
    private sealed class Candidate(Item root,int number,Box outline)
    {
        public Item Anchor = root;
        public List<Item> Members = [root];
        public int Number = number;
        public Box Outline = outline;
        public bool Group => Anchor.Shape.Type == cdrShapeType.cdrGroupShape;
        public List<int> Labels = [];
        public bool Unclear;
        public string Name = string.IsNullOrWhiteSpace(root.Shape.Name) ? $"Вид {number}" : root.Shape.Name.Trim();
        public string Description => Ui.T(
            $"№{Number} · {Name} · {Outline.W:0.##} × {Outline.H:0.##} мм",
            $"#{Number} · {(Name==$"Вид {Number}"?$"Design {Number}":Name)} · {Outline.W:0.##} × {Outline.H:0.##} mm");
    }

    private static bool CutLayer(string name) => Regex.IsMatch(name.Trim(),@"^(cut[ _-]?(contour|data|line)?|рез(ка)?|контур(ы)? рез(а|ки))$",RegexOptions.IgnoreCase);
    internal static HashSet<string> ContourColors { get; set; } = ContourSettings.Parse(ContourSettings.Default);

    private static IEnumerable<Shape> Contours(Shape s)
    {
        if(s.Type==cdrShapeType.cdrGroupShape) return All(s.Shapes).SelectMany(Contours);
        if(s.Outline.Type==cdrOutlineType.cdrNoOutline) return [];
        bool cutting=ContourColors.Contains(s.Outline.Color.Name) ||
            (CutLayer(s.Layer.Name) && s.Fill.Type==cdrFillType.cdrNoFill &&
             s.Type is cdrShapeType.cdrCurveShape or cdrShapeType.cdrRectangleShape or cdrShapeType.cdrEllipseShape);
        return cutting ? [s] : [];
    }

    internal static string[] SelectedContourColors(Corel.Interop.VGCore.Application app)
    {
        IEnumerable<string> Names(Shape shape)
        {
            if(shape.Type==cdrShapeType.cdrGroupShape)
                return All(shape.Shapes).SelectMany(Names);
            if(shape.Outline.Type==cdrOutlineType.cdrNoOutline) return [];
            var color=shape.Outline.Color;
            return color.Type==cdrColorType.cdrColorSpot && !string.IsNullOrWhiteSpace(color.Name) ? [color.Name] : [];
        }
        return All(app.ActiveSelectionRange).SelectMany(Names).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    private static Box Bounds(Shape shape, double scale)
    {
        shape.GetBoundingBox(out _,out _,out double w,out double h,false);
        return new Box(shape.LeftX*scale,shape.BottomY*scale,w*scale,h*scale);
    }
    private static int? ReadQuantity(Shape s)
    {
        if(s.Type!=cdrShapeType.cdrTextShape) return null;
        var match=Regex.Match(s.Text.Story.WideText,@"^\s*([1-9]\d*)\s*(?:шт\.?)?\s*$",RegexOptions.IgnoreCase);
        return int.TryParse(match.Groups[1].Value,out int n)?n:null;
    }

    private static ShapeRange Range(Corel.Interop.VGCore.Application app,IEnumerable<Shape> shapes)
    {
        var range=app.CreateShapeRange();
        foreach(var s in shapes) range.Add(s);
        return range;
    }
    internal static bool SelectSource(Corel.Interop.VGCore.Application app,Document doc,int page,Artwork art)
    {
        Check(ReferenceEquals(app.ActiveDocument,doc) && doc.ActivePage.Index==page,"Активная страница изменилась.","The active page changed.");
        var ids=art.Selection.ToHashSet();
        var source=Range(app,All(doc.ActivePage.Shapes).Where(s=>ids.Contains(s.StaticID)));
        Check(source.Count>0,"Исходный объект не найден на странице.","The source object was not found on the page.");
        source.CreateSelection();
        if(app.ActiveSelectionRange.Count>0)
        {
            try { app.ActiveWindow.ActiveView.ToFitSelection(); }
            catch(COMException)
            {
                throw new LayoutMessageException("Объект выделен, но CorelDRAW не смог его приблизить.",
                    "The object was selected, but CorelDRAW could not zoom to it.");
            }
        }
        return true;
    }

    // Work in millimetres. Check the actual contour, not just its bounding rectangle.
    private readonly record struct Pt(double X,double Y);
    private static Pt[][] Polygons(Shape shape, double scale)
    {
        if(shape.Type==cdrShapeType.cdrGroupShape)
            return All(shape.Shapes).SelectMany(s=>Polygons(s,scale)).ToArray();
        if(shape.Type is cdrShapeType.cdrBitmapShape or cdrShapeType.cdrTextShape)
        {
            var b=Bounds(shape,scale);
            return [[new(b.X,b.Y),new(b.Right,b.Y),new(b.Right,b.Top),new(b.X,b.Top)]];
        }
        var curve=shape.DisplayCurve;
        if(curve==null) return [];
        var paths=new List<List<Pt>>();
        foreach(var point in curve.GetPolyline().GetCurveInfo())
        {
            if(paths.Count==0 || point.ElementType==cdrCurveElementType.cdrElementStart) paths.Add([]);
            paths[^1].Add(new(point.PositionX*scale,point.PositionY*scale));
        }
        return paths.Where(p=>p.Count>1).Select(p=>p.ToArray()).ToArray();
    }
    private static bool IsClosed(Shape shape) =>
        shape.Type is cdrShapeType.cdrEllipseShape or cdrShapeType.cdrRectangleShape ||
        shape.Type==cdrShapeType.cdrCurveShape && shape.Curve.Closed;

    private static bool OnlyCuts(Shape shape) => shape.Type!=cdrShapeType.cdrGroupShape
        ? Contours(shape).Any() : All(shape.Shapes).All(OnlyCuts);

    private static bool InsideCut(Shape outer,Pt[][] outline,Shape hole,double scale)
    {
        if(!IsClosed(hole) || Bounds(outer,scale).Overhang(Bounds(hole,scale))>=0 || outline.Length==0)
            return false;
        var paths=Polygons(hole,scale);
        foreach(var path in paths)
        {
            var start=path[^1];
            foreach(var end in path)
            {
                double dx=end.X-start.X,dy=end.Y-start.Y;
                int steps=Math.Max(1,(int)Math.Ceiling(Math.Sqrt(dx*dx+dy*dy)/0.25));
                for(int n=1;n<=steps;n++)
                    if(Outside(new(start.X+dx*n/steps,start.Y+dy*n/steps),outline)>0.001)return false;
                start=end;
            }
        }
        return paths.Length>0;
    }

    private static double Outside(Pt p,Pt[][] paths)
    {
        bool inside=false;
        double best=double.PositiveInfinity;
        foreach(var path in paths)
        {
            var a=path[^1];
            foreach(var b in path)
            {
                double dx=b.X-a.X,dy=b.Y-a.Y,x=p.X-a.X,y=p.Y-a.Y;
                if((a.Y>p.Y)!=(b.Y>p.Y) && x<dx*y/dy) inside=!inside;
                double denom=dx*dx+dy*dy;
                double t=denom==0?0:Math.Clamp((x*dx+y*dy)/denom,0,1);
                best=Math.Min(best,(x-dx*t)*(x-dx*t)+(y-dy*t)*(y-dy*t));
                a=b;
            }
        }
        return inside ? 0 : Math.Sqrt(best);
    }
    private static bool Fits(Pt[][] cut,Pt[][] art,Box bounds)
    {
        if(cut.Length==0 || art.Length==0) return false;
        bool overlaps=Outside(new(bounds.CX,bounds.CY),cut)<0.001;
        foreach(var path in art)
        {
            var a=path[^1];
            foreach(var b in path)
            {
                double dx=b.X-a.X,dy=b.Y-a.Y;
                int count=Math.Max(1,(int)Math.Ceiling(Math.Sqrt(dx*dx+dy*dy)/2));
                for(int i=1;i<=count;i++)
                {
                    var distance=Outside(new(a.X+dx*i/count,a.Y+dy*i/count),cut);
                    if(distance>10.001) return false;
                    overlaps |= distance<0.001;
                }
                a=b;
            }
        }
        return overlaps;
    }

    private static (Picture? Picture,string Hash) Thumbnail(Document doc,ShapeRange range,Box bounds)
    {
        string path=Path.Combine(Path.GetTempPath(),$"StickerArt-{Guid.NewGuid():N}.png");
        try
        {
            TraceScan("Миниатюра · выделение");
            range.CreateSelection();
            double k=384/Math.Max(bounds.W,bounds.H);
            int w=Math.Max(1,(int)Math.Round(bounds.W*k)),h=Math.Max(1,(int)Math.Round(bounds.H*k));
            TraceScan("Миниатюра · ExportBitmap");
            var export=doc.ExportBitmap(path,cdrFilter.cdrPNG,cdrExportRange.cdrSelection,cdrImageType.cdrRGBColorImage,
                w,h,96,96,cdrAntiAliasingType.cdrNormalAntiAliasing,false,true);
            TraceScan("Миниатюра · Finish");
            export.Finish();
            TraceScan("Миниатюра · чтение PNG");
            using var image=new Picture(path);
            using var bitmap=new Picture(image);
            using var buffer=new MemoryStream();
            bitmap.Save(buffer,System.Drawing.Imaging.ImageFormat.Png);
            var hash=Convert.ToHexString(SHA256.HashData(buffer.ToArray()));
            return (new Picture(bitmap,new Size(Math.Max(1,w/3),Math.Max(1,h/3))),hash);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or COMException)
        {
            TraceScan($"Миниатюра · ошибка {ex.HResult:X8} · {ex.GetType().Name}");
            if(ex.HResult is unchecked((int)0x80010001) or unchecked((int)0x8001010A)) throw;
            if(Console.IsOutputRedirected) Console.WriteLine($"Не получена миниатюра. {ex.Message}");
            return (null,"");
        }
        finally { if(File.Exists(path))File.Delete(path); }
    }

    private static void AppendDetails(Shape shape,StringBuilder sb)
    {
        TraceScan("Сравнение · тип объекта");
        var type=shape.Type;
        sb.Append('|').Append(type);
        if(type==cdrShapeType.cdrGroupShape)
        {
            TraceScan("Сравнение · объекты группы");
            foreach(var child in All(shape.Shapes))AppendDetails(child,sb);
            return;
        }
        if(type==cdrShapeType.cdrTextShape)
        {
            TraceScan("Сравнение · чтение текста");
            sb.Append(shape.Text.Story.WideText);
        }
        TraceScan($"Сравнение · {type} · заливка");
        var fill=shape.Fill;
        var fillType=fill.Type;
        sb.Append(fillType);
        if(fillType==cdrFillType.cdrUniformFill)
        {
            TraceScan("Сравнение · цвет заливки");
            sb.Append(fill.UniformColor.ToString());
        }
        TraceScan("Сравнение · абрис");
        var outline=shape.Outline;
        if(outline.Type!=cdrOutlineType.cdrNoOutline)
        {
            TraceScan("Сравнение · цвет абриса");
            sb.Append(outline.Color.ToString());
        }
    }

    private static string Fingerprint(Candidate c,Box whole,string hash,double scale)
    {
        if(hash.Length==0) return "";
        var sb=new StringBuilder(hash);
        foreach(var item in c.Members)
        {
            TraceScan($"Сравнение · ID {item.Id} · тип и габариты");
            var b=item.Box.Relative(whole);
            sb.Append(FormattableString.Invariant($"|{item.Layer}:{item.Shape.Type}:{b.X:F3},{b.Y:F3},{b.W:F3},{b.H:F3}"));
        }
        foreach(var item in c.Members)AppendDetails(item.Shape,sb);
        if(c.Anchor.Cuts.Length==0)
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.Append("|print").ToString())));
        foreach(var cut in c.Members.SelectMany(m=>m.Cuts))
        {
            TraceScan("Сравнение · имя цвета резки");
            sb.Append(cut.Outline.Color.Name);
            TraceScan("Сравнение · геометрия резки");
            var outline=Polygons(cut,scale);
            TraceScan("Сравнение · координаты резки");
            if(outline.Length==0)return "";
            foreach(var path in outline)
            {
                sb.Append('|');
                foreach(var p in path)sb.Append(FormattableString.Invariant($"{p.X-whole.X:F3},{p.Y-whole.Y:F3};"));
            }
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    internal static void InspectRecognition(Corel.Interop.VGCore.Application app,Document doc)
    {
        var scale=app.ConvertUnits(1,doc.Unit,cdrUnit.cdrMillimeter);
        var selected=All(app.ActiveSelectionRange).Select(s=>s.StaticID).ToHashSet();
        Console.WriteLine($"{DocumentName(doc)} · страница {doc.ActivePage.Index} · выделено {selected.Count}");
        void Write(Shape shape,int depth)
        {
            var bounds=Bounds(shape,scale);
            string stroke=shape.Outline.Type==cdrOutlineType.cdrNoOutline ? "без обводки" :
                $"{shape.Outline.Color.Name} ({shape.Outline.Color.Type}, {shape.Outline.Width*scale:0.####} мм)";
            Console.WriteLine($"{new string(' ',depth*2)}{shape.StaticID} {shape.Type} «{shape.Name}» слой «{shape.Layer.Name}» {bounds.W:0.##}×{bounds.H:0.##} @ {bounds.X:0.##},{bounds.Y:0.##} {shape.Fill.Type} {stroke} контуров {Contours(shape).Count()}");
            if(depth<3 && shape.Type==cdrShapeType.cdrGroupShape)
                foreach(var child in All(shape.Shapes).Take(20))Write(child,depth+1);
        }
        foreach(var shape in All(doc.ActivePage.Shapes).Where(s=>selected.Count==0 || selected.Contains(s.StaticID)).Take(40))
            Write(shape,0);
    }

    private static void TraceScan(string step)
    {
        ProgressFeed.Trace(step);
        if(ProgressFeed.Stop?.WaitOne(0)==true)throw new OperationCanceledException();
    }

    internal static ScanResult Scan(Corel.Interop.VGCore.Application app,Document doc,IWin32Window owner,bool test)
    {
        TraceScan("Начало · активная страница и выделение");
        var page=doc.ActivePage;
        var selected=All(app.ActiveSelectionRange);
        TraceScan($"Выделено {selected.Length} · проверка слоёв");
        var selectedIds=selected.Select(s=>s.StaticID).ToHashSet();
        Check(selected.Length>0 || !Layers(page,NotesName).Any(l=>l.Shapes.Count>0 && !l.Printable),
            "Это страница готовой раскладки. Перейдите к исходным образцам или выделите нужные наклейки целиком.","This page contains a finished layout. Go to the source samples or select the complete stickers you want to use.");
        var scale=app.ConvertUnits(1,doc.Unit,cdrUnit.cdrMillimeter);
        var all=new List<Item>();
        var otherSamples=new List<Box>();
        TraceScan("Чтение списка объектов");
        var pageShapes=page.Shapes;
        int shapeCount=pageShapes.Count;
        TraceScan($"Объектов {shapeCount}");
        foreach(var group in ProgressFeed.Groups(shapeCount,"scan"))
        for(int i=group.Offset;i<group.Offset+group.Count;i++)
        {
            TraceScan($"Чтение объекта {i+1} из {shapeCount}");
            var shape=pageShapes[i+1];
            var id=shape.StaticID;
            TraceScan($"ID {id} · слой и видимость");
            var layer=shape.Layer;
            if(layer.IsSpecialLayer || !layer.Visible || !shape.Visible)continue;
            bool layoutLayer=layer.Name.StartsWith("Раскладка · ",StringComparison.Ordinal);
            if(layoutLayer && !layer.Name.EndsWith(NotesName,StringComparison.Ordinal))continue;
            TraceScan($"ID {id} · чтение тиража");
            int? label=ReadQuantity(shape);
            if(layoutLayer || layer.Name==NotesName)
            {
                if(label.HasValue)all.Add(new(shape,id,layer.Name,Bounds(shape,scale),[],label));
                continue;
            }
            if(selectedIds.Count>0 && !selectedIds.Contains(id) && label==null)
            {
                if(shape.Type==cdrShapeType.cdrGroupShape || CutLayer(layer.Name) || Contours(shape).Any())
                    otherSamples.Add(Bounds(shape,scale));
                continue;
            }
            TraceScan($"ID {id} · поиск контуров");
            var cuts=Contours(shape).ToArray();
            TraceScan($"ID {id} · контуров {cuts.Length} · габариты");
            if(!layer.Printable && cuts.Length==0 && label==null)continue;
            all.Add(new(shape,id,layer.Name,Bounds(shape,scale),cuts,label));
        }
        var scope=all.Where(i=>selectedIds.Count==0 || selectedIds.Contains(i.Id)).ToList();
        var roots=scope.Where(i=>i.Cuts.Length>0).ToArray();
        foreach(var root in roots.Where(i=>i.Cuts.Length>1))
        {
            TraceScan($"ID {root.Id} · проверка отверстий");
            var ordered=root.Cuts.OrderByDescending(c=>c.SizeWidth*c.SizeHeight).ToArray();
            var outer=ordered[0];
            var outline=Polygons(outer,scale);
            Check(IsClosed(outer) && ordered.Skip(1).All(hole=>InsideCut(outer,outline,hole,scale)),
                "В группе несколько самостоятельных контуров. Разделите группу по наклейкам, сохранив внутренние вырезы.","The group contains multiple separate cut contours. Split it into individual stickers and keep their internal cutouts.");
            ordered.CopyTo(root.Cuts,0);
        }
        TraceScan("Проверка отверстий завершена · сопоставление графики");
        var candidates=new List<Candidate>();
        foreach(var root in roots.OrderByDescending(i=>i.Box.Top).ThenBy(i=>i.Box.X))
            candidates.Add(new Candidate(root,candidates.Count+1,Bounds(root.Cuts[0],scale)));

        var bare=candidates.Where(c=>OnlyCuts(c.Anchor.Shape)).ToArray();
        TraceScan("Поиск объектов печати для отдельных контуров");
        var labels=new List<Item>();
        var polygons=new Dictionary<int,Pt[][]>();
        int skipped=0;
        var issues=new List<(Item Art,Candidate[] Options,string Reason)>();
        foreach(var item in all.Where(i=>i.Cuts.Length==0))
        {
            bool inScope=selectedIds.Count==0 || selectedIds.Contains(item.Id);
            var overlaps=candidates.Where(c=>c.Anchor.Cuts.Length>0 && c.Outline.Intersects(item.Box)).ToArray();
            if(item.Label!=null && (overlaps.Length==0 || item.Layer.EndsWith(NotesName,StringComparison.Ordinal)))
            {
                labels.Add(item);
                continue;
            }
            if(!inScope)continue;
            var near=bare.Where(c=>c.Outline.Intersects(item.Box)).ToArray();
            if(near.Length==0)
            {
                if(item.Shape.Layer.Printable && item.Box.W>0 && item.Box.H>0)
                    candidates.Add(new Candidate(item,candidates.Count+1,item.Box));
                else skipped++;
                continue;
            }
            if(near.Length==1 && near[0].Outline.Overhang(item.Box)<=10.001)
            {
                var one=near[0];
                try
                {
                    if(!polygons.TryGetValue(one.Anchor.Id,out var cut))
                        polygons[one.Anchor.Id]=cut=Polygons(one.Anchor.Cuts[0],scale);
                    if(Fits(cut,Polygons(item.Shape,scale),item.Box))
                    {
                        one.Members.Add(item);
                        continue;
                    }
                }
                catch(Exception ex) when(ex is NotSupportedException or MarshalDirectiveException or InvalidCastException)
                {
                    if(test) Console.WriteLine(ex.Message);
                }
            }
            issues.Add((item,near,near.Length>1?Ui.T("Несколько контуров","Multiple contours"):Ui.T("Проверьте вылет и форму","Check the overhang and shape")));
        }
        Check(candidates.Count>0,"Не найдены видимые образцы. Выделите наклейку или группу на печатаемом слое.","No visible samples were found. Select a sticker or a group on a printable layer.");
        bool Restore()
        {
            if(!ReferenceEquals(app.ActiveDocument,doc)||doc.ActivePage.Index!=page.Index)return false;
            if(selected.Length==0)doc.ClearSelection();
            else Range(app,selected).CreateSelection();
            return true;
        }
        var arts=new List<Artwork>();
        try
        {
            if(issues.Count>0)
            {
                if(test)throw new InvalidOperationException(string.Join(", ",issues.Select(i=>$"{i.Art.Id} {i.Art.Layer} {i.Reason}")));
                var choices=new List<MatchChoice>();
                try
                {
                    foreach(var issue in issues)
                    {
                        var image=Thumbnail(doc,Range(app,[issue.Art.Shape]),issue.Art.Box).Picture;
                        choices.Add(new MatchChoice(image,$"{issue.Art.Layer} · {issue.Art.Box.W:0.##} × {issue.Art.Box.H:0.##} {Ui.T("мм","mm")}",
                            issue.Reason,issue.Options.Select(o=>o.Description).ToArray()));
                    }
                    Restore();
                    using var chooser=new MatchForm(choices);
                    ProgressFeed.Send("pause");
                    if(chooser.ShowDialog(owner)!=DialogResult.OK)throw new OperationCanceledException();
                    ProgressFeed.Send("scan");
                    for(int i=0;i<issues.Count;i++)
                    {
                        var at=chooser.Assignments[i];
                        if(at<0)skipped++;
                        else issues[i].Options[at].Members.Add(issues[i].Art);
                    }
                }
                finally{foreach(var match in choices)match.Image?.Dispose();}
            }
            TraceScan($"Сопоставление завершено · подписей {labels.Count}, образцов {candidates.Count}");
            foreach(var label in labels)
            {
                var ranks=candidates.Select(c=>(c,distance:c.Outline.Distance(label.Box))).OrderBy(x=>x.distance).ToArray();
                if(otherSamples.Any(b=>b.Distance(label.Box)<=ranks[0].distance+1))continue;
                if(ranks[0].distance>Math.Max(30,Math.Max(ranks[0].c.Outline.W,ranks[0].c.Outline.H)))continue;
                var close=ranks.Where(x=>x.distance<=ranks[0].distance+1).ToArray();
                if(close.Length>1){foreach(var x in close)x.c.Unclear=true;}
                else
                {
                    ranks[0].c.Labels.Add(label.Label!.Value);
                    TraceScan($"ID {label.Id} · тираж {label.Label} → ID {ranks[0].c.Anchor.Id}");
                }
            }
            foreach(var batch in ProgressFeed.Groups(candidates.Count,"scan"))
            for(int index=batch.Offset;index<batch.Offset+batch.Count;index++)
            {
                var c=candidates[index];
                ProgressFeed.Send("scan");
                TraceScan($"ID {c.Anchor.Id} · сборка образца, тиражей {c.Labels.Count}");
                var bounds=Box.Union(c.Members.Select(i=>i.Box));
                bool split=c.Members.Select(i=>i.Layer).Distinct().Count()>1;
                string? warning=null;
                if(bounds.W<=0 || bounds.H<=0)warning="Нулевой размер";
                if(c.Members.Any(i=>!i.Shape.Layer.Editable || i.Shape.Locked))warning="Заблокировано";
                var parts=c.Members.GroupBy(i=>i.Layer).Select(g=>new Part(g.Key,split?g.Key:PrintName,
                    g.Select(i=>i.Id).ToArray(),Box.Union(g.Select(i=>i.Box)).Relative(bounds),
                    g.Any(i=>i.Cuts.Length>0),g.First().Shape.Layer.Printable)).ToArray();
                var range=Range(app,c.Members.Select(i=>i.Shape));
                TraceScan($"ID {c.Anchor.Id} · миниатюра");
                var thumb=warning==null?Thumbnail(doc,range,bounds):(Picture:null,Hash:"");
                TraceScan($"ID {c.Anchor.Id} · сравнение образца");
                string key=Fingerprint(c,bounds,thumb.Hash,scale);
                TraceScan($"ID {c.Anchor.Id} · сравнение завершено");
                var qtys=c.Labels.Distinct().ToArray();
                bool unsure=c.Unclear || qtys.Length>1;
                int? qty=!unsure && qtys.Length==1?qtys[0]:null;
                var prior=key=="" ? null:arts.FirstOrDefault(a=>a.Key==key);
                if(prior!=null)
                {
                    prior.Instances++;
                    prior.Selection.AddRange(c.Members.Select(i=>i.Id));
                    prior.UnclearQuantity|=unsure || prior.Quantity!=null && qty!=null && prior.Quantity!=qty;
                    prior.Quantity=prior.UnclearQuantity?null:prior.Quantity??qty;
                    thumb.Picture?.Dispose();
                    continue;
                }
                arts.Add(new Artwork{Number=c.Number,Name=c.Name,Parts=parts,Bounds=bounds,Quantity=qty,
                    UnclearQuantity=unsure,Warning=warning,Key=key, Picture=thumb.Picture,
                    Selection=c.Members.Select(i=>i.Id).ToList(),
                    Status=c.Anchor.Cuts.Length==0?"Без контура":split?"По слоям":c.Group?"Группа":"По контуру"});
            }
        }
        finally
        {
            ProgressFeed.Trace("Восстановление выделения");
            Restore();
        }
        TraceScan("Распознавание завершено · выделение восстановлено");
        string notice=selectedIds.Count==0?"Активная страница":"Выделенные объекты";
        if(skipped>0)notice+=$" · вне раскладки объектов {skipped}";
        return new ScanResult(arts.ToArray(),notice,Restore);
    }
}
