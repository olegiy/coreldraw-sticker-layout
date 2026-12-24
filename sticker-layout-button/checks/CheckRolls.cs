namespace StickerLayout;

// Проверка расчёта и координат без открытия документов в CorelDRAW.
internal static partial class Drawing
{
    private static void Check(bool success,string message) { if(!success)throw new Exception(message); }

    static Order TestOrder(int id,double w,double h,int? n,bool rotate=false)
    {
        var box=new Box(0,0,w,h);
        var art=new Artwork{Number=id,Name=$"Вид {id}",Bounds=box,Status="Группа",
            Parts=[new Part("Образцы","Наклейки",[id],box,true,true)]};
        return new Order(art,n,rotate);
    }

    static PagePlan[] TestPages(Order[] orders,Settings settings)
    {
        var pages=Planner.Calculate(orders,settings,@"D:\Заказы\Ромашка.cdr");
        foreach(var p in pages)
        {
            var slots=Slots(p).ToArray();
            Check(p.Name.Length<=PagePlan.TitleLimit && slots.Length==p.Count,"Страница или число копий");
            Check(slots.All(s=>s.Bounds.X>=p.Left-0.001 && s.Bounds.Right<=p.Left+p.Work+0.001 &&
                s.Bounds.Y>=-0.001 && s.Bounds.Top<=p.ContentHeight+0.001),"Выход за край блока");
            var groups=p.Sections.Select(part=>Box.Union(slots.Where(slot=>slot.Part==part.Job.Art.Parts[0])
                .Select(s=>s.Bounds))).ToArray();
            for(int i=1;i<groups.Length;i++)
                Check(Math.Abs(groups[i].Y-groups[i-1].Top-(double)Math.Max(12,Math.Max(settings.GroupGap,settings.Gap)))<0.001,
                    "Зазор между группами");
            Check(!p.Remainder || p.Copies==1,"Повторная печать остатка");
            foreach(var section in p.Sections)
            {
                var grids=section.Block.Grids;
                Check(section.ValidColumns((double)(p.AppliedGap??settings.Gap)),"Проверка расположения столбцов");
                if(grids.Length>=2)
                {
                    Check(grids[1].Columns<=4,"Больше четырёх столбцов в боковом дополнении");
                    var left=Box.Union(slots.Where(slot=>slot.Part==section.Job.Art.Parts[0] &&
                        slot.Rotated==(grids[0].AngleDeg==90) && slot.Bounds.X<p.Left+grids[1].XMm-0.001).Select(slot=>slot.Bounds));
                    var right=Box.Union(slots.Where(slot=>slot.Part==section.Job.Art.Parts[0] &&
                        slot.Rotated!=(grids[0].AngleDeg==90)).Select(slot=>slot.Bounds));
                    Check(Near(left.Y,right.Y) && Near(left.Right+(double)(p.AppliedGap??settings.Gap),right.X),"Стык массивов");
                }
            }
            Check(Near(p.BlockHeight,slots.Max(s=>s.Bounds.Top)) &&
                Near(p.BlockWidth,slots.Max(s=>s.Bounds.Right)-p.Left),"Габариты блока для подписи");
        }
        return pages;
    }

    static void Main(string[] args)
    {
        var folder=args.Length>0?Path.GetFullPath(args[0]):Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OpenBot","CorelStickerLayout");
        File.Copy(Path.Combine(folder,"python-path.txt"),Path.Combine(AppContext.BaseDirectory,"python-path.txt"),true);
        if(args.Length>0)File.Copy(Path.Combine(folder,"plan_single_sticker.py"),Path.Combine(AppContext.BaseDirectory,"plan_single_sticker.py"),true);
        var s=new Settings([1050],300,350,0,false,1300,50);
        Check(ProgressFeed.Groups(31,"plan").SequenceEqual(new[]{(0,10),(10,10),(20,10),(30,1)}),"Границы партий");
        var many=Enumerable.Range(1,31).Select(i=>TestOrder(i,80+i,24+i%3,1)).ToArray();
        var grouped=TestPages(many,s with {Widths=[990,1270],Gap=4});
        foreach(var width in grouped.GroupBy(p=>p.Roll))
        {
            var pieces=width.SelectMany(p=>p.Sections).ToArray();
            Check(pieces.Length==31 && many.All(o=>pieces.Count(x=>x.Job==o)==1),"Виды на границе партий");
            Check(width.Select(p=>p.AppliedGap).Distinct().Count()==1,"Зазор между партиями");
            Check(width.Any(p=>p.Sections.Select(x=>(x.Job.Art.Number-1)/10).Distinct().Count()>1),"Общий блок из разных партий");
        }
        var numbered=many.Select((o,i)=>o with {Quantity=(i+1)*10}).ToArray();
        var repeated=TestPages(numbered,s with {Mode=1,Widths=[1050],Gap=1,MaxFill=false});
        foreach(var o in numbered)
        {
            var total=repeated.Where(p=>p.Sections[0].Job==o).Sum(p=>p.Count*p.Copies);
            int perRow=(int)(1001/(o.Art.Width+1));
            Check(total>=o.Quantity && total<o.Quantity+perRow,"Сопоставление тиражей между партиями");
        }
        Console.WriteLine("Проверены 31 вид, распределение между партиями, тиражи и две ширины.");
        var job=TestOrder(1,100,25,1300);
        foreach(int n in new[]{1300,1299})
        {
            var exact=TestPages([job with {Quantity=n}],s).Single();
            Check(!exact.Remainder && exact.Copies==10 && exact.ContentHeight==325 && exact.Count==130,"Подбор высоты");
        }
        var fixedHeight=TestPages([job],s with {MinHeight=350});
        Check(fixedHeight.Length==2 && fixedHeight[0].Count==140 && fixedHeight[1].Count==40,"Фиксированная высота");
        var noFit=TestPages([job with {Quantity=1301}],s);
        Check(noFit.Length==2 && noFit[1].Count==50 && noFit.Sum(p=>p.Count*p.Copies)==1310,"Лишние экземпляры");
        var three=Enumerable.Range(1,3).Select(i=>TestOrder(i,100,25,141)).ToArray();
        var triple=TestPages(three,s with {GroupGap=10}).Single(p=>p.Remainder);
        Check(triple.Sections.Length==3 && triple.Count==30 && triple.Sections.Last().End==99,"Три остатка");
        Check(triple.Height==109,"Высота трёх групп с подписями");
        var shortPage=TestPages([TestOrder(1,77.6933,51.24,12)],s).Single();
        Check(Near(shortPage.Height,61.24) && shortPage.ContentHeight==300,"Короткий блок с подписью");
        Check(TestPages(three,s with {GroupGap=140}).Count(p=>p.Remainder)==2,"Увеличенный зазор");
        Order[] sample=[TestOrder(1,61,35,73,true),TestOrder(2,65,30,47,true),TestOrder(3,40,24,5),TestOrder(4,49,19,4,true)];
        var two=new Settings([400,520],90,110,1,true,1,50,MaxFill:false);
        var mixed=TestPages(sample,two);
        foreach(var p in mixed) Console.WriteLine($"{p.Name} · высота {p.ContentHeight} · "+string.Join(", ",p.Sections.Select(x=>$"{x.Job.Art.Title} [{x.Bottom}…{x.End}]")));
        Check(mixed.Count(x=>x.Roll==400)==4 && mixed.Count(x=>x.Roll==520)==4,"Страницы по ширинам");
        Check(mixed.Single(p=>p.Roll==520 && p.Remainder).Sections.Length==2,"Объединение остатков");
        var joined=mixed.Single(p=>p.Roll==400 && p.Remainder);
        Check(joined.BlockHeight==103 && joined.Sections.Length==2 && joined.Count==14,"Остатки высотой 61 и 30 мм");
        var apart=TestPages(sample,two with {GroupGap=20});
        Check(apart.Count(p=>p.Roll==400 && p.Remainder)==2,"Слишком высокие остатки");
        Check(TestPages(sample,two with {Mode=1}).All(p=>p.Sections.Length==1),"Раздельные виды");
        var max=TestPages([job],s with {Mode=2}).Single();
        Check(max.Count==140 && max.Copies==10,"MaxBlock");
        TestPages(sample,two with {Gap=-0.5m});
        var sticker=TestOrder(1,51.24,26.22,null,true);
        var rolls=TestPages([sticker],s with {Mode=2,Widths=[1050,1270,1360,1520]});
        Check(rolls.Select(x=>x.Count).SequenceEqual(new[]{253,305,331,370}),"Вместимость рулонов");
        Check(rolls[0].Sections[0].Block.Grids is [{AngleDeg:0,Columns:19,Rows:13},{AngleDeg:90,Columns:1,Rows:6}],"Горизонтальный массив");
        var swapped=TestPages([TestOrder(1,51,26,null,true)],s with {Mode=2,Widths=[1059],MaxHeight=306}).Single();
        Check(swapped.Sections[0].Block.Grids is [{AngleDeg:90,Columns:38,Rows:6}],"Вертикальный массив");
        var plain=TestPages([sticker with {Rotate=false}],s with {Mode=2}).Single();
        Check(plain.Count==247 && plain.Sections[0].Block.Grids is [{AngleDeg:0}],"Запрет поворота");
        TestPages([sticker with {Quantity=1100}],s with {Widths=[1050,1270,1360,1520]});
        var example=TestPages([TestOrder(1,40.8,33.8,500)],s with {Widths=[1070],MaxHeight=338}).Single();
        Check(example.Name=="Ромашка_1020 х 338_250шт.x2","Полный заголовок");
        Check(example.LabelText()==@"«D:\Заказы\Ромашка.cdr» | 1020 х 338 мм. | 250 шт. х 2 блок. = 500 шт. |","Текст подписи");
        var englishExample=TestPages([TestOrder(1,40.8,33.8,500)],
            s with {Widths=[1070],MaxHeight=338,English=true}).Single();
        Check(englishExample.LabelText()==@"“D:\Заказы\Ромашка.cdr” | 1020 x 338 mm | 250 pcs x 2 blocks = 500 pcs |"
            && englishExample.Name.EndsWith("_1020 x 338_250pcsx2"),"Английские подписи");
        var englishReport=string.Join("\n",Planner.Report([englishExample],[englishExample.Sections[0].Job]));
        Check(englishReport.Contains("1070 mm · 1 block") && englishReport.Contains("total 500 pcs")
            && !englishReport.Contains("всего"),"Английские итоги расчёта");
        var combined=(triple with {English=true,LayerPrefix="Раскладка · "}).LabelText();
        Check(!combined.Contains('=') && !combined.Contains('\n') && combined.Contains(" | Roll 1050 mm |")
            && triple.Sections.All(a=>combined.Contains($"Design {a.Job.Art.Number} {a.Block.Count} pcs")),
            "Одна строка и тираж по каждому виду");
        var medium=example with {SourcePath=@"D:\Заказы\Ромашка логотип.cdr"};
        Check(medium.Name.Length==32 && medium.Name.EndsWith("_1020 х 338_250шт.x2"),"Сокращение только имени файла");
        var sideFill=TestPages([TestOrder(1,38.0002,29.0001,100,true)],
            s with {Widths=[990],MaxHeight=500,Gap=5.33m,Mode=1}).Single();
        Check(sideFill.AppliedGap==4 && sideFill.Count==111 && Near(sideFill.BlockWidth,935.0043) &&
            sideFill.Sections[0].Block.Grids is [{Columns:20,Rows:5},{Columns:3,Rows:3,AngleDeg:90},{Columns:2,Rows:1,AngleDeg:0}],
            "Заполнение свободного столбца справа при зазоре 4 мм");
        var gapSample=new[]{TestOrder(1,38.0002,29.0001,100,true)};
        var fixedGap=s with {Widths=[990],MaxHeight=500,Gap=4,Mode=1};
        var minimal=TestPages(gapSample,fixedGap with {MaxFill=false}).Single();
        Console.WriteLine($"Минимальная перепечатка {minimal.Count}, максимум {sideFill.Count}");
        Check(minimal.Count==106,"Минимизация перепечатки");
        foreach(bool fill in new[]{true,false})
        {
            var flexible=TestPages(gapSample,fixedGap with {MaxFill=fill,Widths=[990,1270]});
            foreach(var page in flexible)
                Console.WriteLine($"Рулон {page.Roll}, заполнение {fill}, зазор {page.AppliedGap}, шт. {page.Count}, высота {page.BlockHeight}, экономия {page.SavedLength}");
            Check(flexible.All(p=>fill ? p.AppliedGap is >=3m and <=5m && p.SavedLength>=0 : p.AppliedGap==null && p.SavedLength==0),"Диапазон зазора");
            Check(fill ? flexible[0].AppliedGap==3 && flexible[0].Count==113 && Near(flexible[0].SavedLength,4) : flexible[0].Count==minimal.Count,"Экономия или тираж");
            Check(Planner.Report(flexible,gapSample).First().Contains("зазор")==fill,"Отчёт");
        }
        foreach(decimal fixedValue in new[]{0m,-1m})
            Check(TestPages(gapSample,fixedGap with {Gap=fixedValue}).All(p=>p.AppliedGap==null),"Фиксированное перекрытие");
        var tied=TestPages([TestOrder(1,100,100,1)],fixedGap).Single();
        Check(tied.AppliedGap==4 && tied.SavedLength==0,"Зазор без экономии");
        TestPages([TestOrder(1,38,29,null,true)],fixedGap with {Mode=2});
        TestPages([TestOrder(1,38,29,2350,true),TestOrder(2,55,34,740,true)],
            fixedGap with {Mode=0,Widths=[990,1270]});
        var top=sideFill.Sections[0].Block.Grids[2];
        Check(Near(top.XMm,840.004) && Near(top.YMm,132.0004) && Near(sideFill.BlockHeight,161.0005),
            "Две наклейки в продолжении верхнего ряда");
        var fromScreenshot=TestPages([TestOrder(1,110.8911,35.3146,84,true)],s with {Widths=[1360],MaxHeight=370}).Single();
        Check(fromScreenshot.Count==103 && Near(fromScreenshot.BlockHeight,317.8314) &&
            fromScreenshot.Sections[0].Block.Grids is [{AngleDeg:0,Columns:11,Rows:9},{AngleDeg:90,Columns:2,Rows:2}],
            "Максимум при прежней высоте для партии из 84 наклеек");
        var longNameWithEmoji=example with {SourcePath="12345678901😀файл.cdr"};
        Check(longNameWithEmoji.Name=="12345678901_1020 х 338_250шт.x2","Граница имени с парой UTF-16");
        var longer=example with {SourcePath=@"D:\Заказы\Ромашка логотип с очень длинным именем файла.cdr"};
        Check(longer.Name.Length==32 && longer.Name.EndsWith("_1020 х 338_250шт.x2") && longer.LabelText().Contains(longer.SourcePath),"Обрезка имени");
        Console.WriteLine(example.LabelText());
        Console.WriteLine("Проверены оба направления, высоты, тиражи, границы, зазоры, три режима, названия и подписи.");
    }
}
