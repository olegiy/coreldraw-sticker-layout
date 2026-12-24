using Corel.Interop.VGCore;
using System.Text.RegularExpressions;

namespace StickerLayout;

internal static partial class Drawing
{
    private sealed record Cut(string Color,Box Offset);
    private sealed record Slot(Box Bounds,bool Rotated,Part Part);
    private sealed record Model(Shape Shape,bool Temporary);
    private static Cut[] ReadCuts(IEnumerable<Shape> shapes,Box bounds) =>
        shapes.SelectMany(Contours).Select(c=>new Cut(c.Outline.Color.Name,
            Bounds(c,1).Relative(bounds))).ToArray();

    private static IEnumerable<Layer> Layers(Page page,string name) =>
        Enumerable.Range(1,page.Layers.Count).Select(i=>page.Layers[i]).Where(l=>l.Name==name);

    private static Layer EnsureLayer(Page page,string name,bool printable)
    {
        var layer=Layers(page,name).SingleOrDefault()??page.CreateLayer(name);
        Check(layer.Shapes.Count==0 && layer.Editable && layer.Visible && !layer.IsSpecialLayer,
            $"Проверьте доступность и содержимое слоя «{name}» на новой странице.",$"Check that the layer “{name}” on the new page is empty, visible and editable.");
        if(layer.Printable!=printable) layer.Printable=printable;
        return layer;
    }

    private static Dictionary<Part,Cut[]> SourceCuts(Page page,Artwork[] arts)
    {
        var index=All(page.Shapes).ToDictionary(s=>s.StaticID);
        var cuts=new Dictionary<Part,Cut[]>();
        foreach(var part in arts.SelectMany(a=>a.Parts))
        {
            Check(part.Ids.All(index.ContainsKey),"Не найдены исходные объекты после сохранения.","The source objects could not be found after saving.");
            if(part.HasCut)
            {
                var shapes=part.Ids.Select(i=>index[i]).ToArray();
                cuts[part]=ReadCuts(shapes,Box.Union(shapes.Select(s=>Bounds(s,1))));
                Check(cuts[part].Length>0,"В исходнике исчез контур реза.","A cut contour is missing from the source document.");
            }
        }
        return cuts;
    }

    private static bool Same(Box a,Box b) => Near(a.X,b.X)&&Near(a.Y,b.Y)&&Near(a.W,b.W)&&Near(a.H,b.H);

    internal static string DocumentName(Document doc)
    {
        var file=doc.FullFileName;
        return string.IsNullOrWhiteSpace(file) || !Path.IsPathFullyQualified(file)
            ? (string.IsNullOrWhiteSpace(doc.Name)?"Без имени":doc.Name) : file;
    }

    private static void FitSheet(Page page,PagePlan[] plans)
    {
        var old=Box.Union(All(page.Shapes).Where(s=>!s.Layer.IsSpecialLayer && !s.Layer.Master)
            .Select(s=>Bounds(s,1)));
        double width=Math.Max(old.W,plans.Max(p=>p.Roll));
        double height=old.H+plans.Sum(p=>p.Height+12);
        var helper=page.CreateLayer("Размер страницы "+Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var frame=helper.CreateRectangle2(old.X,old.Top-height,width,height);
            frame.Outline.SetNoOutline();
            page.Autofit(0);
        }
        finally {helper.Delete();}
        var after=Box.Union(All(page.Shapes).Where(s=>!s.Layer.IsSpecialLayer && !s.Layer.Master)
            .Select(s=>Bounds(s,1)));
        Check(page.SizeWidth+0.01>=width && after.Y-page.BottomY+0.01>=height-old.H,
            "Не удалось расширить текущую страницу. Отмените операцию и выберите новые страницы.","Could not expand the active page. Undo the operation and choose new pages.");
        var existing=Enumerable.Range(1,page.Layers.Count).Select(i=>page.Layers[i].Name).ToArray();
        int n=1;
        double top=after.Y;
        for(int i=0;i<plans.Length;i++)
        {
            while(existing.Any(x=>x.StartsWith($"Раскладка · {n} · ")))n++;
            top-=12+plans[i].Height;
            plans[i]=plans[i] with {LayerPrefix=$"Раскладка · {n++} · ",OffsetY=top-page.BottomY};
        }
    }

    public static string Write(Corel.Interop.VGCore.Application app,Document doc,string output,int pageIn,PagePlan[] plans,bool current,Action<string> stage,Action showPages)
    {
        Check(plans.Length>0,"Нет страниц для размещения.","There are no pages to lay out.");
        Check(plans.All(plan=>plan.Name.Length<=PagePlan.TitleLimit && plan.SourcePath==output),"Проверьте исходный путь и длину имён страниц.","Check the source path and page name lengths.");
        var arts=plans.SelectMany(p=>p.Sections).Select(s=>s.Job.Art).Distinct().ToArray();
        stage("проверка исходных объектов");
        var page=doc.Pages[pageIn];
        var index=All(page.Shapes).ToDictionary(s=>s.StaticID);
        var scale=app.ConvertUnits(1,doc.Unit,cdrUnit.cdrMillimeter);
        foreach(var art in arts)
        foreach(var part in art.Parts)
        {
            Check(part.Ids.All(i=>index.TryGetValue(i,out var s) && s.Layer.Name==part.SourceLayer && s.Layer.Editable && !s.Locked),
                $"Объекты «{art.Name}» изменились или заблокированы.",$"The objects for “{art.DisplayTitle(Ui.English)}” changed or are locked.");
            var bounds=Box.Union(part.Ids.Select(i=>Bounds(index[i],scale)));
            Check(Same(bounds.Relative(art.Bounds),part.Offset),$"Габариты «{art.Name}» изменились.",$"The dimensions of “{art.DisplayTitle(Ui.English)}” changed.");
        }
        var unit=doc.Unit;
        int originalPages=doc.Pages.Count;
        var models=new Dictionary<Part,Model>();
        ProgressFeed.Check();
        doc.BeginCommandGroup("Разложить наклейки");
        bool placed=false;
        try
        {
            doc.Unit=cdrUnit.cdrMillimeter;
            if(current){stage("размер текущей страницы");FitSheet(page,plans);}
            var cuts=SourceCuts(page,arts);
            foreach(var part in arts.SelectMany(a=>a.Parts))
            {
                var ids=part.Ids;
                var shape=ids.Length==1 ? index[ids[0]] : Range(app,ids.Select(id=>index[id])).Duplicate(0,0).Group();
                models.Add(part,new Model(shape,ids.Length>1));
            }
            for(int i=0;i<plans.Length;i++)
            {
                ProgressFeed.Check();
                ProgressFeed.Block=i+1;
                var plan=plans[i];
                stage($"размещение — {plan.Name}");
                doc.Unit=cdrUnit.cdrMillimeter;
                var target=current?page:doc.InsertPagesEx(1,false,originalPages+i,plan.Roll,plan.Height);
                stage($"название — {plan.Name}");
                if(!current)target.Name=plan.Name;
                stage($"слои — {plan.Name}");
                var parts=plan.Sections.SelectMany(s=>s.Job.Art.Parts).ToArray();
                var layers=parts.GroupBy(p=>p.TargetLayer).ToDictionary(g=>g.Key,g=>EnsureLayer(target,plan.LayerPrefix+g.Key,g.Any(p=>p.Printable)));
                stage($"копирование — {plan.Name}");
                double left=target.LeftX+plan.Left, bottom=target.BottomY+plan.OffsetY;
                foreach(var section in plan.Sections)
                foreach(var part in section.Job.Art.Parts)
                foreach(var grid in section.Block.Grids)
                {
                    void RowPlaced(int row)
                    {
                        if(ReferenceEquals(part,section.Job.Art.Parts[^1]))
                            ProgressFeed.Done+=grid.Columns;
                        ProgressFeed.Send($"Размещение · ряд {row} из {grid.Rows}");
                        ProgressFeed.Check();
                    }
                    var offset=grid.AngleDeg==0 ? part.Offset : part.Offset.Rotated(section.Job.Art.Height);
                    var layer=layers[part.TargetLayer];
                    var seed=models[part].Shape.Duplicate(0,0);
                    seed.MoveToLayer(layer);
                    Check(seed.Layer.Name==plan.LayerPrefix+part.TargetLayer,"Не удалось перенести экземпляр на нужный слой.","Could not move the copy to the intended layer.");
                    if(grid.AngleDeg!=0)seed.RotateEx(grid.AngleDeg,seed.LeftX+seed.SizeWidth/2,seed.BottomY+seed.SizeHeight/2);
                    seed.Move(left+grid.XMm+offset.X-seed.LeftX,bottom+section.Bottom+grid.YMm+offset.Y-seed.BottomY);
                    if(current && seed.Type==cdrShapeType.cdrGroupShape)
                    {
                        // Avoid duplicating an entire range of complex groups in a single call.
                        for(int row=0;row<grid.Rows;row++)
                        {
                            stage($"{plan.Name} · ряд {row+1} из {grid.Rows}");
                            for(int col=row==0 ? 1 : 0;col<grid.Columns;col++)
                            {
                                ProgressFeed.Check();
                                seed.Duplicate(col*grid.StepXMm,row*grid.StepYMm);
                            }
                            RowPlaced(row+1);
                        }
                    }
                    else
                    {
                        var first=app.CreateShapeRange();
                        first.Add(seed);
                        for(int col=1;col<grid.Columns;col++)first.Add(seed.Duplicate(col*grid.StepXMm,0));
                        RowPlaced(1);
                        for(int row=1;row<grid.Rows;row++)
                        {
                            first.Duplicate(0,row*grid.StepYMm);
                            RowPlaced(row+1);
                        }
                    }
                }
                stage($"подписи — {plan.Name}");
                AddLabels(target,plan);
                stage($"проверка — {plan.Name}");
                Verify(target,plan,cuts);
                ProgressFeed.Check();
            }
            Check(doc.Pages.Count==originalPages+(current?0:plans.Length),"Число новых страниц отличается от расчёта.","The number of new pages differs from the plan.");
            placed=true;
        }
        finally
        {
            try
            {
                try { foreach(var m in models.Values.Where(m=>m.Temporary))m.Shape.Delete(); }
                finally { if(doc.Unit!=unit)doc.Unit=unit; }
                if(placed)showPages();
            }
            finally { doc.EndCommandGroup(); }
        }
        Check(DocumentName(doc)==output,"Исходный документ изменился.","The source document changed.");
        return output;
    }

    internal static void CheckSavedPages(Document doc,int pageIn,PagePlan[] plans,int before)
    {
        bool current=plans[0].LayerPrefix.Length>0;
        Check(doc.Pages.Count==before+(current?0:plans.Length),"Число страниц после повторного открытия не совпало.","The page count changed after reopening the document.");
        doc.Unit=cdrUnit.cdrMillimeter;
        var arts=plans.SelectMany(p=>p.Sections).Select(s=>s.Job.Art).Distinct().ToArray();
        var cuts=SourceCuts(doc.Pages[pageIn],arts);
        for(int i=0;i<plans.Length;i++)
        {
            var page=doc.Pages[current?pageIn:before+i+1];
            Verify(page,plans[i],cuts);
            Console.WriteLine($"Страница {page.Index} · {page.Name} · {page.SizeWidth:g} × {page.SizeHeight:g} мм");
        }
    }

    private static void AddLabels(Page page,PagePlan p)
    {
        var matches=Layers(page,p.LayerPrefix+NotesName).ToArray();
        Check(matches.Length<=1,$"Страница {page.Index}. Найдено несколько слоёв «{NotesName}».",$"Page {page.Index} contains multiple layers named “{NotesName}”.");
        var notes=matches.SingleOrDefault()??page.CreateLayer(p.LayerPrefix+NotesName);
        Check(!notes.Master && !notes.IsSpecialLayer && notes.Page.Index==page.Index &&
            notes.Visible && notes.Shapes.Count==0,
            $"Страница {page.Index}. Для подписей нужен пустой видимый слой этой страницы «{NotesName}».",$"Page {page.Index} needs an empty, visible page layer named “{NotesName}” for block labels.");
        // InsertPagesEx can copy the previous page's layer lock, including on an empty layer.
        try
        {
            if(!notes.Editable)notes.Editable=true;
            if(notes.Printable)notes.Printable=false;
            Check(notes.Editable && !notes.Printable,$"Страница {page.Index}. Не удалось подготовить слой подписей.",$"Could not prepare the block label layer on page {page.Index}.");
            WriteLabels(page,notes,p);
        }
        finally { if(p.LayerPrefix.Length==0)notes.Editable=false; }
    }

    private static void WriteLabels(Page page,Layer notes,PagePlan p)
    {
        double left=page.LeftX+p.Left, bottom=page.BottomY+p.OffsetY+p.BlockHeight+PagePlan.LabelGap;
        var label=notes.CreateArtisticTextWide(left,bottom,p.LabelText(),Font:"Arial",Size:9);
        double scale=Math.Min(1,Math.Min(p.Work/label.SizeWidth,4.5/label.SizeHeight));
        if(scale<1)label.SetSize(label.SizeWidth*scale,label.SizeHeight*scale);
        label.Move(left-label.LeftX,bottom-label.BottomY);
        Check(Near(label.BottomY,bottom) && label.TopY<=page.BottomY+p.OffsetY+p.Height+0.006 &&
            label.RightX<=left+p.Work+0.006,"Подпись выходит за пределы страницы.","The block label extends beyond the page.");
    }

    private static IEnumerable<Slot> Slots(PagePlan plan)
    {
        foreach(var section in plan.Sections)
        foreach(var grid in section.Block.Grids)
        foreach(var part in section.Job.Art.Parts)
        {
            var b=grid.AngleDeg==0?part.Offset:part.Offset.Rotated(section.Job.Art.Height);
            for(int row=0;row<grid.Rows;row++)
            for(int col=0;col<grid.Columns;col++)
                yield return new Slot(b with {X=plan.Left+grid.XMm+col*grid.StepXMm+b.X,
                    Y=section.Bottom+grid.YMm+row*grid.StepYMm+b.Y},grid.AngleDeg==90,part);
        }
    }

    private static void Verify(Page page,PagePlan plan,Dictionary<Part,Cut[]> cuts)
    {
        var notes=Layers(page,plan.LayerPrefix+NotesName).Single();
        var labels=All(notes.Shapes);
        Check(!notes.Printable && notes.Editable==(plan.LayerPrefix.Length>0) && labels.Length==1 &&
            labels[0].Text.Story.WideText.TrimEnd('\r','\n')==plan.LabelText() &&
            Near(labels[0].BottomY,page.BottomY+plan.OffsetY+plan.BlockHeight+PagePlan.LabelGap) &&
            Near(labels[0].LeftX,page.LeftX+plan.Left) && Near(labels[0].RotationAngle,0),
            "Проверьте подписи, их положение и блокировку непечатаемого слоя.","Check the label text and position and the lock on its non-printing layer.");
        Check(plan.LayerPrefix.Length==0
            ? page.Name==plan.Name && Near(page.SizeWidth,plan.Roll) && Near(page.SizeHeight,plan.Height)
            : plan.OffsetY>=-0.01 && plan.OffsetY+plan.Height<=page.SizeHeight+0.01 && plan.Roll<=page.SizeWidth+0.01,
            "Проверьте размер или название страницы.","Check the page size or name.");
        double left=page.LeftX, bottom=page.BottomY+plan.OffsetY;
        var sampled=new HashSet<(Part,bool)>();
        foreach(var group in Slots(plan).GroupBy(s=>s.Part.TargetLayer))
        {
            var layer=Layers(page,plan.LayerPrefix+group.Key).Single();
            var expected=group.ToDictionary(s=>Key(s.Bounds.X,s.Bounds.Y));
            Check(layer.Printable==group.Any(s=>s.Part.Printable) && layer.Shapes.Count==expected.Count,
                $"Число копий или настройка печати на слое «{group.Key}» отличается.",$"The number of copies or print setting on layer “{group.Key}” differs from the plan.");
            foreach(var shape in All(layer.Shapes))
            {
                var actual=new Box(shape.LeftX-left,shape.BottomY-bottom,shape.SizeWidth,shape.SizeHeight);
                var key=Key(actual.X,actual.Y);
                if(!expected.TryGetValue(key,out var slot)||!Same(actual,slot.Bounds))
                {
                    slot=expected.Values.FirstOrDefault(v=>Same(actual,v.Bounds))
                        ?? throw new LayoutMessageException($"Объект на слое «{group.Key}» вне расчётной позиции ({actual.X:F3}, {actual.Y:F3}, {actual.W:F3} × {actual.H:F3}).",$"An object on layer “{group.Key}” is outside its planned position ({actual.X:F3}, {actual.Y:F3}, {actual.W:F3} × {actual.H:F3}).");
                    key=Key(slot.Bounds.X,slot.Bounds.Y);
                }
                expected.Remove(key);
                if(slot.Part.HasCut && sampled.Add((slot.Part,slot.Rotated)))
                {
                    var remaining=ReadCuts([shape],Bounds(shape,1)).ToList();
                    foreach(var expectedCut in cuts[slot.Part])
                    {
                        var offset=slot.Rotated ? expectedCut.Offset.Rotated(slot.Part.Offset.H) : expectedCut.Offset;
                        int match=remaining.FindIndex(c=>c.Color==expectedCut.Color && Same(c.Offset,offset));
                        Check(match>=0,"Изменился цвет, размер или положение контура реза.","The cut contour color, size or position changed.");
                        remaining.RemoveAt(match);
                    }
                    Check(remaining.Count==0,"Обнаружены лишние контуры реза.","Unexpected cut contours were found.");
                }
            }
            Check(expected.Count==0,"Отсутствуют рассчитанные экземпляры.","Some planned copies are missing.");
        }
    }
    private static (long,long) Key(double x,double y)=>((long)Math.Round(x*10000),(long)Math.Round(y*10000));
}
