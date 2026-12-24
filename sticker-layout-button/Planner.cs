using System.Diagnostics;
using System.Text.Json;

namespace StickerLayout;

internal static class Planner
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public static PagePlan[] Calculate(Order[] orders, Settings settings, string sourcePath)
    {
        // Keep a single set of gap candidates and pack remainders across batch boundaries.
        var rolls=new List<RollPlan>();
        var alternatives=OtherGaps(settings).ToDictionary(g=>g,_=>new List<RollPlan>());
        foreach(var (offset,count) in ProgressFeed.Groups(orders.Length,"plan"))
        {
            var part=CalculateBatch(orders[offset..(offset+count)],settings);
            RollPlan Shift(RollPlan r)=>r with {Design=r.Design+offset};
            rolls.AddRange(part.Rolls.Select(Shift));
            foreach(var v in part.Alternatives)
                alternatives[v.Gap].AddRange(v.Rolls.Select(Shift));
        }
        var result=new PlannerResult(rolls.ToArray(),alternatives.Select(k=>new Variant(k.Key,k.Value.ToArray())).ToArray());
        return SelectPlans(result,orders,settings).Select(p=>p with {SourcePath=sourcePath}).ToArray();
    }

    private static PlannerResult CalculateBatch(Order[] orders,Settings settings)
    {
        var folder = AppContext.BaseDirectory;
        var python = File.ReadAllText(Path.Combine(folder, "python-path.txt")).Trim();
        if (!Path.IsPathFullyQualified(python) || !File.Exists(python))
        {
            throw new InvalidOperationException("Не найден установленный Python для расчёта раскладки.");
        }
        string input = Path.Combine(Path.GetTempPath(), $"StickerSettings-{Guid.NewGuid():N}.json");
        File.WriteAllText(input, JsonSerializer.Serialize(new
        {
            designs = orders.Select(order => new {
                sticker_width_mm = Math.Round(order.Art.Width, 6),
                sticker_height_mm = Math.Round(order.Art.Height, 6),
                rotate_90 = order.Rotate,
                quantity = order.Quantity
            }),
            roll_widths_mm = settings.Widths,
            block_min_mm = settings.MinHeight,
            block_max_mm = settings.MaxHeight,
            max_fill = settings.MaxFill,
            other_gaps = OtherGaps(settings),
            gap_mm = settings.Gap, margin_mm = settings.Margin,
            mode = settings.Mode == 2 ? "max_block" : "quantity"
        }));
        try
        {
            var start = new ProcessStartInfo(python)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8,
            };
            start.ArgumentList.Add("-X");
            start.ArgumentList.Add("utf8");
            start.ArgumentList.Add(Path.Combine(folder, "plan_single_sticker.py"));
            start.ArgumentList.Add(input);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Не удалось запустить расчёт.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            var timeout=Stopwatch.StartNew();
            while(!process.WaitForExit(100))
            {
                if(ProgressFeed.Stop?.WaitOne(0)==true)
                {
                    if(!process.HasExited)process.Kill();
                    process.WaitForExit();
                    throw new OperationCanceledException();
                }
                if(timeout.ElapsedMilliseconds>=20_000)break;
            }
            if (!process.HasExited)
            {
                process.Kill();
                throw new TimeoutException("Расчёт занял слишком много времени.");
            }
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(stderr.GetAwaiter().GetResult().Trim());
            }
            var result = JsonSerializer.Deserialize<PlannerResult>(stdout.GetAwaiter().GetResult(), JsonOptions);
            return result ?? throw new InvalidDataException("Скрипт расчёта не вернул раскладки.");
        }
        finally { File.Delete(input); }
    }

    private sealed record Variant(decimal Gap, RollPlan[] Rolls);
    private sealed record PlannerResult(RollPlan[] Rolls, Variant[] Alternatives);

    // Probe both directions in 5% increments, rounding inward to hundredths.
    private static decimal[] OtherGaps(Settings s) => !s.MaxFill || s.Gap<=0 ? [] :
        Enumerable.Range(1,5).Select(i=>decimal.Floor(s.Gap*i*5)/100)
            .Where(d=>d>0).Distinct().SelectMany(d=>new[]{s.Gap-d,s.Gap+d}).ToArray();

    private static PagePlan[] SelectPlans(PlannerResult result,Order[] orders,Settings s)
    {
        var baseline=Arrange(result.Rolls,orders,s);
        if(!s.MaxFill || s.Gap<=0)return baseline;
        var pages=new List<PagePlan>();
        foreach(var width in s.Widths)
        {
            var original=baseline.Where(p=>p.Roll==(double)width).ToArray();
            long Printed(PagePlan[] plan,Order job)=>plan.Sum(p=>p.Sections.Where(x=>x.Job==job)
                .Sum(x=>(long)x.Block.Count*p.Copies));
            // Without a target compare the length required for equivalent output.
            double Cost(PagePlan[] plan)=>plan.Sum(p=>{
                var job=p.Sections[0].Job;
                return job.Quantity.HasValue ? p.Height*p.Copies : p.Height*Printed(original,job)/p.Count;
            });
            var best=original;
            var gap=s.Gap;
            double initial=Cost(original), cost=initial;
            foreach(var variant in result.Alternatives)
            {
                var rows=variant.Rolls.Where(r=>Math.Abs(r.RollMm-(double)width)<0.00011).ToArray();
                var candidate=Arrange(rows,orders,s with {Widths=[width],Gap=variant.Gap});
                if(s.Mode==2 && orders.Any(o=>
                    candidate.First(p=>p.Sections[0].Job==o).Count<original.First(p=>p.Sections[0].Job==o).Count))continue;
                double length=Cost(candidate);
                if(length>=cost-0.0001)continue;
                best=candidate;
                gap=variant.Gap;
                cost=length;
            }
            pages.AddRange(best.Select(p=>p with {AppliedGap=gap,SavedLength=initial-cost}));
        }
        return pages.ToArray();
    }

    internal static PagePlan[] Arrange(RollPlan[] rolls, Order[] orders, Settings s)
    {
        if (rolls.Length != s.Widths.Length * orders.Length)
            throw new InvalidDataException("Расчёт получен не для всех видов и ширин.");
        var pages = new List<PagePlan>();
        double spacing = Math.Max(12, Math.Max((double)s.GroupGap, (double)s.Gap));
        double high = (double)s.MaxHeight;
        foreach (var width in s.Widths)
        {
            double roll = (double)width;
            var rows = rolls.Where(r => Math.Abs(r.RollMm - roll) < 0.00011).OrderBy(r => r.Design).ToArray();
            if (!rows.Select(r=>r.Design).SequenceEqual(Enumerable.Range(0,orders.Length)))
                throw new InvalidDataException("Расчёт ширины неполный.");
            double work = rows[0].WorkingWidthMm;
            var singles = new List<Section>();
            var tails = new List<Section>();
            foreach (var r in rows)
            {
                var order = orders[r.Design];
                if (r.Blocks is not {Length: > 0})
                    throw new InvalidOperationException($"«{order.Art.Name}» не помещается на рулоне {roll:g} мм. Проверьте ширину, высоту и поворот.");
                if (r.Blocks.Length > 2 || r.Blocks.Sum(b => (long)b.Count*b.Repeats) != r.Produced ||
                    r.Produced < (order.Quantity ?? 1))
                    throw new InvalidDataException("Не совпали количество экземпляров и повторы.");
                for (int i=0; i<r.Blocks.Length; i++)
                {
                    var b = r.Blocks[i];
                    var section = new Section(order, b, 0);
                    if (b.Count != b.Grids.Sum(g=>(long)g.Columns*g.Rows) || b.Count <= 0 ||
                        b.Repeats < 1 || b.HeightMm > high+0.001 || section.Used > b.HeightMm+0.001 ||
                        b.Grids.Any(g=> g.XMm < 0 || g.YMm < 0 || g.Columns < 1 || g.Rows < 1 ||
                            g.AngleDeg != 0 && (g.AngleDeg != 90 || !order.Rotate) ||
                            g.XMm + (g.Columns-1)*g.StepXMm + (g.AngleDeg==0 ? order.Art.Width : order.Art.Height) > work+0.001))
                        throw new InvalidDataException($"Проверьте границы и тираж «{order.Art.Name}».");
                    if (s.Mode==0 && i>0 && b.Repeats==1)
                        tails.Add(section);
                    else if (s.Mode==0 && r.Blocks.Length==1 && b.Repeats==1 && r.Produced<r.Capacity)
                        singles.Add(section);
                    else
                        pages.Add(new(roll, work, b.HeightMm, i>0, [section]));
                }
            }
            // The one-pass pages are independent of every repeated block.
            foreach (var bin in PackPages(tails, rows, orders, spacing, high))
                pages.Add(new(roll,work,Math.Max((double)s.MinHeight,bin[^1].End),true,bin.ToArray()));
            foreach (var bin in PackPages(singles, rows, orders, spacing, high))
                pages.Add(new(roll,work,Math.Max((double)s.MinHeight,bin[^1].End),false,bin.ToArray()));

            var printed = pages.Where(p=>p.Roll==roll).ToArray();
            foreach (var row in rows)
            {
                var job = orders[row.Design];
                var pieces = printed.SelectMany(p=>p.Sections.Where(x=>x.Job==job).Select(x=>(Page:p,Part:x))).ToArray();
                if (pieces.Length!=row.Blocks!.Length || pieces[0].Page.Remainder ||
                    (pieces.Length>1 && !pieces[1].Page.Remainder) ||
                    pieces.Sum(x=>(long)x.Part.Block.Count*x.Page.Copies)<(job.Quantity??1))
                    throw new InvalidDataException($"Не совпали блоки и тираж «{job.Art.Title}».");
            }
        }
        foreach(var page in pages)
        {
            if(page.Sections.Select(part=>part.Job).Distinct().Count()!=page.Sections.Length ||
                page.ContentHeight>high+0.001 || page.ContentHeight<(double)s.MinHeight-0.001)
                throw new InvalidDataException("Проверьте высоту и состав общей страницы.");
            double bottom=0;
            foreach(var section in page.Sections)
            {
                var b=section.Block;
                if((page.Remainder || page.Sections.Length>1) && b.Repeats!=1 ||
                    !section.ValidColumns((double)s.Gap) || Math.Abs(section.Bottom-bottom)>0.001 || section.End>page.ContentHeight+0.001 ||
                    b.Grids.Sum(g=>(long)g.Rows*g.Columns)!=b.Count ||
                    b.Grids.Any(g=>g.XMm<0 || g.YMm<0 || g.Rows<1 || g.Columns<1 ||
                        g.AngleDeg!=0 && (g.AngleDeg!=90 || !section.Job.Rotate) ||
                        g.XMm+(g.Columns-1)*g.StepXMm+(g.AngleDeg==0 ? section.Job.Art.Width : section.Job.Art.Height)>page.Work+0.001))
                    throw new InvalidDataException("Проверьте координаты, зазоры и повторы на странице.");
                bottom=section.End+spacing;
            }
        }
        return pages.ToArray();
    }

    private static List<List<Section>> PackPages(List<Section> source,RollPlan[] rows,Order[] orders,double spacing,double high)
    {
        List<List<Section>> Pack(IEnumerable<Section> items)
        {
            var packed = new List<List<Section>>();
            foreach (var item in items.OrderByDescending(g=>g.Used))
            {
                var best = packed.Where(bin=>bin[^1].End+spacing+item.Used<=high+0.00001)
                    .OrderByDescending(bin=>bin[^1].End).FirstOrDefault();
                if (best==null) packed.Add([item]);
                else best.Add(item with {Bottom=best[^1].End+spacing});
            }
            return packed;
        }
        var normal=Pack(source);
        if(normal.Count<2 || !rows.Any(r=>r.Compact!=null))return normal;
        var byOrder=rows.ToDictionary(r=>orders[r.Design],r=>r.Compact);
        var shorter=Pack(source.Select(item=>byOrder[item.Job] is { } alt ?
            item with {Block=alt} : item));
        if(shorter.Count>=normal.Count)return normal;
        var original=source.ToDictionary(item=>item.Job);
        foreach(var bin in shorter)
        {
            double used=bin[^1].End;
            foreach(var item in bin.OrderByDescending(s=>s.Block.Count-original[s.Job].Block.Count).ToArray())
            {
                var preferred=original[item.Job];
                if(used+preferred.Used-item.Used>high+0.00001)continue;
                used+=preferred.Used-item.Used;
                bin[bin.IndexOf(item)]=preferred;
            }
            // Recompute actual grid offsets after choosing rotations. Page padding is applied once.
            for(int i=1;i<bin.Count;i++)bin[i]=bin[i] with {Bottom=bin[i-1].End+spacing};
        }
        return shorter;
    }

    public static IEnumerable<string> Report(PagePlan[] pages, Order[] orders)
    {
        foreach (var group in pages.GroupBy(p=>p.Roll))
        {
            var first=group.First();
            var spacing=first.AppliedGap is decimal gap ? $" · зазор {gap:0.##} мм" : "";
            if(first.SavedLength>=0.01)spacing+=$" · расчётная экономия {first.SavedLength:0.##} мм";
            yield return $"{group.Key:g} мм · блоков {group.Count()}{spacing}";
            foreach (var o in orders)
            {
                var sections = group.SelectMany(p=>p.Sections.Where(a=>a.Job==o).Select(a=>(Page:p,Block:a.Block))).ToArray();
                var blocks = sections.Select(x=>x.Block).ToArray();
                var total = blocks.Sum(b=>(long)b.Count*b.Repeats);
                string extra = o.Quantity is int count && count < total ? $" (+{total-count})" : "";
                string heights=string.Join(" + ",sections.Select(x=>
                    $"{x.Block.Count} × {x.Block.Repeats} ({(x.Page.Remainder?"остаток, ":"")}{x.Page.BlockHeight:0.##} мм)"));
                yield return $"{o.Art.Title}   {heights}   всего {total} шт.{extra}";
            }
        }
    }
}

internal sealed record RollPlan(double RollMm, double WorkingWidthMm, long Produced, BlockPlan[]? Blocks, int Design, int Capacity, BlockPlan? Compact);
internal sealed record BlockPlan(double HeightMm, int Count, int Repeats, GridPlan[] Grids);
internal sealed record GridPlan(double XMm, double YMm, int Columns, int Rows, double StepXMm, double StepYMm, int AngleDeg);
internal sealed record Order(Artwork Art, int? Quantity, bool Rotate);
internal sealed record Section(Order Job, BlockPlan Block, double Bottom)
{
    public const int MaxSideColumns=4;
    public double Used => Block.Grids.Max(g=>g.YMm+(g.Rows-1)*g.StepYMm+(g.AngleDeg==0?Job.Art.Height:Job.Art.Width));
    public double End => Bottom+Used;
    public double Right(GridPlan g) => g.XMm+(g.Columns-1)*g.StepXMm+(g.AngleDeg==0?Job.Art.Width:Job.Art.Height);
    public bool ValidColumns(double gap)
    {
        var grids=Block.Grids;
        if(grids.Length is <1 or >3 || grids[0].XMm!=0 || grids[0].YMm!=0)return false;
        if(grids.Length==1)return true;
        var main=grids[0];
        var side=grids[1];
        if(!Job.Rotate || main.AngleDeg==side.AngleDeg || side.XMm<=0 || side.YMm!=0 ||
            side.Columns>MaxSideColumns || Math.Abs(Right(main)+gap-side.XMm)>0.001 ||
            (long)main.Rows*main.Columns<(long)side.Rows*side.Columns)return false;
        if(grids.Length==2)return true;
        var extension=grids[2];
        return extension.AngleDeg==main.AngleDeg && extension.Rows<main.Rows &&
            Math.Abs(extension.XMm-side.XMm)<=0.001 &&
            Math.Abs(extension.YMm-(main.Rows-extension.Rows)*main.StepYMm)<=0.001 &&
            extension.YMm+0.001>=side.Rows*side.StepYMm;
    }
}
internal sealed record PagePlan(double Roll, double Work, double ContentHeight, bool Remainder, Section[] Sections)
{
    public string LayerPrefix {get;init;}="";
    public decimal? AppliedGap {get;init;}
    public double SavedLength {get;init;}
    public double OffsetY {get;init;}
    public double Left => (Roll-Work)/2;
    public int Copies => Sections[0].Block.Repeats;
    public int Count => Sections.Sum(s=>s.Block.Count);
    public double Height => BlockHeight + 10 + (Sections.Length>1 ? 5 * Sections.Length : 0);
    public string SourcePath {get;init;}="";
    public double BlockWidth => Sections.Max(s=>s.Block.Grids.Max(s.Right));
    public double BlockHeight => Sections.Max(s=>s.End);
    public string SizeText => string.Format(System.Globalization.CultureInfo.GetCultureInfo("ru-RU"),
        "{0:0.##} х {1:0.##}",BlockWidth,BlockHeight);
    public const int TitleLimit=32;
    public const double LabelGap=2.5;
    public string[] LabelLines()
    {
        var main=$"«{SourcePath}» | {SizeText} мм. | {Count} шт. х {Copies} блок. = {(long)Count*Copies} шт. |";
        if(LayerPrefix.Length>0)main+=$" Рулон {Roll:g} мм |";
        if(Sections.Length==1)return [main];
        return [main,..Sections.Reverse().Select(s=>$"{s.Job.Art.Title} | {s.Block.Count} шт. |")];
    }

    // Keep block dimensions and counts when shortening the document name.
    public string Name
    {
        get
        {
            string stem=Path.GetFileNameWithoutExtension(SourcePath);
            string block=$"{SizeText}_{Count}шт.x{Copies}";
            if(block.Length>=TitleLimit-1)
                block=block.Replace(" ","",StringComparison.Ordinal);
            if(block.Length>TitleLimit)
                throw new InvalidOperationException("Размеры, тираж и повторы занимают больше 32 знаков в имени страницы.");
            int keep=Math.Min(stem.Length,Math.Max(0,TitleLimit-block.Length-1));
            if(keep>0 && char.IsHighSurrogate(stem[keep-1]))keep--;
            string prefix=stem[..keep].TrimEnd();
            return prefix.Length==0?block:$"{prefix}_{block}";
        }
    }
}
