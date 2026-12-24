using System.Globalization;
using System.Diagnostics;
using System.Windows.Forms;
using Corel.Interop.VGCore;

namespace StickerLayout;

internal static class Program
{
    internal static string FormatReport(string path,PagePlan[] plans,Order[] orders,TimeSpan inspection,
        TimeSpan calculation,TimeSpan placement,bool english)
    {
        string header=english?$"Document “{path}”. Save your changes in CorelDRAW."
            :$"Документ «{path}». Сохраните изменения в CorelDRAW.";
        string timing=english
            ?FormattableString.Invariant($"Source check {inspection.TotalSeconds:F2} s. Planning {calculation.TotalSeconds:F2} s. Placement and verification {placement.TotalSeconds:F2} s.")
            :$"Проверка исходника {inspection.TotalSeconds:F2} с. Расчёт {calculation.TotalSeconds:F2} с. Размещение и проверка {placement.TotalSeconds:F2} с.";
        return header+"\n\n"+string.Join("\n",Planner.Report(plans,orders))+"\n\n"+timing;
    }

    private static int CorelVersion()
    {
        string path=Path.Combine(AppContext.BaseDirectory,"corel-version.txt");
        if(!File.Exists(path))return 27;
        if(int.TryParse(File.ReadAllText(path),out int version) && version is >=25 and <=27)
            return version;
        throw new LayoutMessageException("Версия CorelDRAW в настройках установки не поддерживается.","The installed CorelDRAW version specified in the settings is not supported.");
    }

    [STAThread]
    private static int Main(string[] args)
    {
        if(args is ["--check-corel", var reportPath])
        {
            try
            {
                if(Process.GetProcessesByName("CorelDRW").Length==0)
                    throw new InvalidOperationException("Сначала откройте CorelDRAW.");
                int version=CorelVersion();
                var app=(Corel.Interop.VGCore.Application)Activator.CreateInstance(
                    Type.GetTypeFromProgID($"CorelDRAW.Application.{version}",true)!)!;
                File.WriteAllText(reportPath,$"CorelDRAW {version}, окно {app.AppWindow.Handle}, документов {app.Documents.Count}");
                return 0;
            }
            catch(Exception ex)
            {
                File.WriteAllText(reportPath,ex.ToString());
                return 1;
            }
        }
        string? signal=Environment.GetEnvironmentVariable("STICKER_PROGRESS_SIGNAL");
        if(signal==null && args is ["--window", _] or ["--watch-test", _])
        {
            if(args[0]=="--watch-test")
            {
                if(Environment.GetEnvironmentVariable("STICKER_TEST_FIXTURE")!="rows")return 1;
                args[0]="--test";
                Console.OutputEncoding=System.Text.Encoding.UTF8;
            }
            return LayoutWatch.Run(args);
        }
        if(signal!=null)
        {
            Environment.SetEnvironmentVariable("STICKER_PROGRESS_SIGNAL",null);
            Console.OutputEncoding=System.Text.Encoding.UTF8;
            ProgressFeed.Stop=EventWaitHandle.OpenExisting(signal);
        }
        int result=Run(args);
        // All dialogs, document operations, and the COM message filter have already finished.
        Environment.Exit(result);
        return result;
    }

    private static int Run(string[] args)
    {
        bool inspect = args is ["--inspect"] or ["--inspect", _];
        bool test = args is ["--test", _];
        if (inspect) Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (test) Console.OutputEncoding = System.Text.Encoding.UTF8;
        ApplicationConfiguration.Initialize();

        Mutex? mutex=null;
        Corel.Interop.VGCore.Document? testDocument = null;
        string? testPath = null;
        CorelCallFilter? filter = null;
        Mutex? windowInstance = null;
        bool ownsWindow = false;
        string stage = "подключение к CorelDRAW";
        string? source = null;
        Artwork[] arts = [];
        string? testCase = test ? Environment.GetEnvironmentVariable("STICKER_TEST_FIXTURE") : null;
        bool scratch=testCase is "blank" or "blankCurrent" or "rows" or "holes";
        string[] undoBaseline = [];
        bool fixture = testCase is "1" or "separate" or "max" or "undoLayers";
        try
        {
            int version=CorelVersion();
            mutex=new Mutex(false,$@"Local\CorelDrawMcp_v{version}");
            if (!test && !inspect && (args.Length != 2 || args[0] != "--window" || !int.TryParse(args[1], out _)))
            {
                throw new LayoutMessageException("Запустите команду из CorelDRAW.","Run the command from CorelDRAW.");
            }
            if (!test && !inspect)
            {
                int handle = int.Parse(args[1],CultureInfo.InvariantCulture);
                windowInstance = new Mutex(false,$@"Local\StickerLayout.Window.{handle}");
                try { ownsWindow=windowInstance.WaitOne(0); }
                catch (AbandonedMutexException) { ownsWindow=true; }
                if (!ownsWindow)
                {
                    ProgressFeed.Send("pause");
                    LocalizedDialog.Show(new Owner(handle),Ui.T("Окно раскладки уже открыто или предыдущий запуск ещё завершается.",
                        "The layout window is already open or the previous run is still closing."),Ui.DialogTitle,Ui.English);
                    return 0;
                }
            }
            Drawing.ContourColors = inspect && args.Length==2 ? ContourSettings.Parse(args[1]) :
                test ? ContourSettings.Parse(ContourSettings.Default) : ContourSettings.Load();
            filter = new CorelCallFilter();
            var app = (Corel.Interop.VGCore.Application)Activator.CreateInstance(
                Type.GetTypeFromProgID($"CorelDRAW.Application.{version}", true)!)!;
            if (inspect)
                return Locked(mutex, () =>
                {
                    var doc = app.ActiveDocument ?? throw new LayoutMessageException("Откройте исходный CDR.","Open the source CDR document.");
                    Drawing.InspectRecognition(app, doc);
                    var scan = Drawing.Scan(app, doc, new Owner(app.AppWindow.Handle), true);
                    foreach (var art in scan.Arts)
                    {
                        Console.WriteLine($"{art.Title} · {art.Status} · объектов {art.Selection.Count} · {art.Width:0.##} × {art.Height:0.##} мм");
                        art.Picture?.Dispose();
                    }
                    return 0;
                });
            if(!test && int.Parse(args[1],CultureInfo.InvariantCulture)!=app.AppWindow.Handle)
                throw new LayoutMessageException("Этот макрос установлен для другой версии или окна CorelDRAW. Запустите кнопку в выбранной при установке версии.","This macro belongs to a different CorelDRAW version or window. Run it in the version selected during installation.");
            var owner = new Owner(app.AppWindow.Handle);
            var original = Locked(mutex, () =>
            {
                if (test)
                {
                    if(!scratch && testCase!="undoLayers" && Enumerable.Range(1,app.Documents.Count).Any(i=>app.Documents[i].Dirty))
                        throw new InvalidOperationException("Проверка остановлена. Есть несохранённые документы.");
                    if(scratch)
                    {
                        testDocument=app.CreateDocument();
                        testDocument.Unit=Corel.Interop.VGCore.cdrUnit.cdrMillimeter;
                        if(testCase=="holes")
                        {
                            var layer=testDocument.ActivePage.CreateLayer("CutContour");
                            var sampleGroup=app.CreateShapeRange();
                            var graphic=layer.CreateRectangle2(10,20,51,39);
                            graphic.Fill.ApplyUniformFill(app.CreateRGBColor(10,110,180));
                            graphic.Outline.SetNoOutline();
                            sampleGroup.Add(graphic);
                            foreach(var line in new[]{layer.CreateEllipse2(25,51,4,4),
                                layer.CreateRectangle2(10,20,51,39),layer.CreateEllipse2(45,51,4,4)})
                            {
                                line.Fill.ApplyNoFill();
                                line.Outline.Width=0.1;
                                sampleGroup.Add(line);
                            }
                            sampleGroup.Group();
                            testDocument.ClearSelection();
                            return testDocument;
                        }
                        var art=testDocument.ActivePage.CreateLayer("Образцы");
                        var rect=art.CreateRectangle2(testDocument.ActivePage.LeftX+10,testDocument.ActivePage.BottomY+40,testCase=="rows"?38:51,testCase=="rows"?29:25);
                        rect.Fill.ApplyUniformFill(app.CreateRGBColor(30,120,190));
                        rect.Outline.SetNoOutline();
                        var circle=art.CreateEllipse2(rect.LeftX+12,rect.BottomY+10,5,5);
                        circle.Outline.SetNoOutline();
                        var group=app.CreateShapeRange();
                        group.Add(rect);group.Add(circle);group.Group();
                        var second=art.CreateRectangle2(testDocument.ActivePage.LeftX+80,testDocument.ActivePage.BottomY+40,32,28);
                        second.Fill.ApplyUniformFill(app.CreateRGBColor(180,110,30));
                        second.Outline.SetNoOutline();
                        testDocument.ClearSelection();
                        return testDocument;
                    }
                    var sample = Path.Combine(Directory.CreateTempSubdirectory("StickerCheck-").FullName, "Проверка.cdr");
                    File.Copy(Path.GetFullPath(args[1]), sample);
                    Console.WriteLine(sample);
                    testPath=sample;
                    var opened=app.OpenDocument(sample);
                    if(!Drawing.SamePath(opened.FullFileName,sample) || !ReferenceEquals(app.ActiveDocument,opened))
                        throw new InvalidOperationException("Не удалось открыть отдельную контрольную копию.");
                    testDocument = opened;
                    if (testCase=="separate")testDocument.ActivePage.Name="Исходники";
                    return testDocument;
                }
                if (owner.Handle != int.Parse(args[1], CultureInfo.InvariantCulture))
                {
                    throw new LayoutMessageException("Окно CorelDRAW изменилось. Запустите кнопку снова.","The CorelDRAW window changed. Run the command again.");
                }
                return app.ActiveDocument ?? throw new LayoutMessageException("Откройте исходный CDR.","Open the source CDR document.");
            });
            var inspection = Stopwatch.StartNew();
            stage = "чтение исходника";
            string pathIn = Drawing.DocumentName(original);
            int pageIn = original.ActivePage.Index, before = original.Pages.Count;
            source = Path.GetFileName(pathIn);
            bool EditContourSettings(IWin32Window parent)
            {
                return ContourSettings.Edit(parent, () => Locked(mutex, () =>
                {
                    if(!ReferenceEquals(app.ActiveDocument,original) || original.ActivePage.Index!=pageIn)
                        throw new LayoutMessageException("Активная страница изменилась.","The active page changed.");
                    return Drawing.SelectedContourColors(app);
                }));
            }
            ProgressFeed.File=source;
            ScanResult ReadSource()
            {
                ProgressFeed.Send("scan");
                try
                {
                    ProgressFeed.Trace("Ожидание доступа к CorelDRAW");
                    var result=Locked(mutex, () => Drawing.Scan(app, original, owner, test));
                    if(ProgressFeed.Stop?.WaitOne(0)==true)throw new OperationCanceledException();
                    return result;
                }
                finally { ProgressFeed.Send("pause"); }
            }
            ScanResult scan;
            while(true)
            {
                try { scan=ReadSource(); break; }
                catch(InvalidOperationException ex) when (!test && ProgressFeed.Stop?.WaitOne(0)!=true)
                {
                    if(LocalizedDialog.Show(owner,Ui.ErrorMessage(ex,"Could not read the artwork in CorelDRAW.")+"\n\n"+
                        Ui.T("Открыть настройки цветов контуров резки?","Open the cut contour color settings?"),
                        Ui.DialogTitle,Ui.English,MessageBoxButtons.YesNo)!=DialogResult.Yes ||
                        !EditContourSettings(owner)) return 0;
                }
            }
            arts = scan.Arts;
            Order[] orders;
            inspection.Stop();
            Settings settings;
            if (test)
            {
                if(testCase=="scan")
                {
                    foreach(var a in arts)Console.WriteLine($"{a.Name} · {a.Width:0.##} × {a.Height:0.##} · объектов {a.Selection.Count} · {a.Status} {a.Warning}");
                    return 0;
                }
                // Include an exact multiple and a remainder in one isolated test run.
                settings = fixture ? new Settings([400, 520], 90, 110, 1, true, 1, 50) :
                    new Settings([1050, 1270, 1360, 1520], 100, 110, 0, false, 152, 50);
                if(scratch || testCase is "current" or "new" or "report")
                    settings=new Settings([1050,1270],300,350,1,true,13,50,1,12,testCase is "current" or "blankCurrent");
                foreach(var a in arts) Console.WriteLine($"{a.Name} {a.Width:F2}×{a.Height:F2} {a.Status} тираж {a.Quantity} миниатюра {a.Picture != null}");
                if(testCase=="holes")
                {
                    if(arts.Length!=1 || !arts[0].Parts.Single().HasCut)
                        throw new Exception("Образец с отверстиями не распознан как одна наклейка.");
                    settings=new Settings([96],105,110,1,true,100,50);
                }
                if(testCase=="rows")settings=new Settings([990],300,400,5,false,100,50,1,12,true);
                if(scratch && testCase!="holes" && (arts.Length!=2 || arts.Any(a=>a.Parts.Any(p=>p.HasCut) || a.Status!="Без контура")))
                    throw new Exception("Проверка двух образцов без резки не прошла.");
                if (fixture && (arts.Length != 4 || arts.Sum(a=>a.Instances)!=5 || arts.Any(a=>a.Quantity == null || a.Picture == null || a.Warning != null)))
                    throw new Exception("Контрольный набор распознан не полностью.");
                if(testCase=="max") settings=settings with { Mode=2, Widths=[400], Gap=-0.5m };
                if(testCase=="separate") settings=settings with { Mode=1, Widths=[400] };
                orders = arts.Select((a,i)=>new Order(a, testCase=="max" && i==3 ? null : fixture ? a.Quantity : settings.Quantity, testCase=="holes" || fixture && i!=2)).ToArray();
            }
            else
            {
                while(true)
                {
                    using var form = new LayoutForm(pathIn, arts, scan.Notice,
                        a => Locked(mutex, () => Drawing.SelectSource(app, original, pageIn, a)));
                    form.ContourSettingsRequested+=()=>{
                        if(EditContourSettings(form))form.DialogResult=DialogResult.Retry;
                    };
                    DialogResult result;
                    try { result=form.ShowDialog(owner); }
                    finally { if (form.SelectionChanged) Locked(mutex, () => scan.Restore()); }
                    if(result==DialogResult.Retry)
                    {
                        foreach(var art in arts)art.Picture?.Dispose();
                        arts=[];
                        inspection.Start();
                        scan=ReadSource();
                        inspection.Stop();
                        arts=scan.Arts;
                        continue;
                    }
                    if(result!=DialogResult.OK)return 0;
                    orders=form.Orders;
                    settings=form.Settings!;
                    break;
                }
            }

            var clock = Stopwatch.StartNew();
            stage = "расчёт";
            ProgressFeed.Send("plan");
            if(ProgressFeed.Stop?.WaitOne(0)==true)throw new OperationCanceledException();
            var plans = Planner.Calculate(orders, settings, pathIn);
            if(ProgressFeed.Stop?.WaitOne(0)==true)throw new OperationCanceledException();
            if(fixture)
            {
                if(plans.Any(p=>p.Remainder && p.Copies!=1) ||
                    (settings.Mode!=0 && plans.Any(p=>p.Sections.Length!=1)) ||
                    (settings.Mode==0 && !plans.Any(p=>p.Sections.Length>1)) ||
                    (settings.Mode==2 && (plans.Length!=arts.Length || plans.Any(p=>p.Remainder))))
                    throw new Exception("Ошибка состава страниц контрольного набора.");
                Console.WriteLine("Повёрнутых сеток с раздельными слоями " + plans.SelectMany(p=>p.Sections)
                    .Where(s=>s.Job.Art.Parts.Length>1).Sum(s=>s.Block.Grids.Count(g=>g.AngleDeg==90)));
            }
            ProgressFeed.Blocks=plans.Length;
            ProgressFeed.Total=plans.Sum(p=>p.Count);
            var calculation = clock.Elapsed;
            stage = "проверка активного документа";
            string? viewWarning = null;
            void RecordProgress(string step)
            {
                stage=step;
                ProgressFeed.Send(step);
                if(test) { Console.WriteLine(step); return; }
                if(!ProgressFeed.DebugEnabled && step.Contains("· ряд ",StringComparison.Ordinal))return;
                try
                {
                    File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"last-layout.log"),
                        $"{DateTimeOffset.Now:O} · PID {Environment.ProcessId} · {source} · {step}");
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
            }

            string path = Locked(mutex, () =>
            {
                if (app.ActiveDocument is not { } active ||
                    Drawing.DocumentName(active)!=pathIn ||
                    active.ActivePage.Index != pageIn || active.Pages.Count != before || !ReferenceEquals(active,original))
                {
                    throw new LayoutMessageException("Активный документ изменился. Запустите раскладку снова.","The active document changed. Start the layout again.");
                }
                if (scratch || testCase=="undoLayers")
                    undoBaseline = UndoSnapshot(original);
                return Drawing.Write(app, original, pathIn, pageIn, plans, settings.CurrentPage, RecordProgress, () =>
                {
                    RecordProgress("показ всех страниц");
                    try
                    {
                        var view = app.ActiveWindow.ActiveView;
                        if (original.Pages.Count > 1)
                        {
                            if (!view.UseMultipageView)
                                view.UseMultipageView = true;
                            view.ToFitAllPages();
                        }
                        else
                        {
                            view.ToFitPage();
                        }
                        if (test) Console.WriteLine($"Масштаб страниц {view.Zoom:0.##}%.");
                    }
                    catch (System.Runtime.InteropServices.COMException) when (!test)
                    {
                        viewWarning = Ui.T("CorelDRAW не смог подогнать масштаб страниц. Раскладка готова.","The layout is complete. CorelDRAW could not fit the pages in the window.");
                    }
                });
            });
            RecordProgress("раскладка проверена, группа команд закрыта");
            ProgressFeed.Send("ready");
            string report = FormatReport(path,plans,orders,inspection.Elapsed,calculation,clock.Elapsed-calculation,settings.English);
            if (test)
            {
                Locked(mutex, () =>
                {
                    if(scratch || testCase=="undoLayers")
                    {
                        if(scratch && (!ReferenceEquals(testDocument,original)||!original.Dirty || File.Exists(original.FullFileName)))
                            throw new Exception("Изменилось состояние несохранённого документа.");
                        original.Undo(1);
                        if (!undoBaseline.SequenceEqual(UndoSnapshot(original)))
                            throw new Exception("После одного шага отмены осталось отличие. До → " +
                                string.Join(" | ",undoBaseline) + ". После → " + string.Join(" | ",UndoSnapshot(original)));
                        Console.WriteLine("Один шаг отмены восстановил размеры, страницы, слои и исходные объекты.");
                        return 0;
                    }
                    if(testPath==null || !Drawing.SamePath(testDocument!.FullFileName,testPath))
                        throw new InvalidOperationException("Изменился путь контрольной копии.");
                    testDocument.Save();
                    testDocument.Close();
                    testDocument = null;
                    var reopened=app.OpenDocument(path);
                    if(!Drawing.SamePath(reopened.FullFileName,testPath))
                        throw new InvalidOperationException("Повторно открыт другой документ.");
                    testDocument = reopened;
                    Drawing.CheckSavedPages(testDocument, pageIn, plans, before);
                    return 0;
                });
                if(testCase=="report")
                {
                    using var close=new System.Windows.Forms.Timer{Interval=300};
                    close.Tick+=(_,_)=>{
                        var dialog=System.Windows.Forms.Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f.Text=="Раскладка готова");
                        if(dialog!=null){close.Stop();dialog.AcceptButton!.PerformClick();}
                    };
                    close.Start();
                    Ui.ShowReport(owner,report);
                }
                Console.WriteLine(report);
                return 0;
            }
            ProgressFeed.Send("pause");
            Ui.ShowReport(owner, viewWarning is null ? report : $"{report}\n\n{viewWarning}",settings.English);
            return 0;
        }
        catch (OperationCanceledException) when (!test) { return 0; }
        catch (Exception error)
        {
            ProgressFeed.Send("pause");
            bool busy = error.GetBaseException().HResult is unchecked((int)0x80010001) or unchecked((int)0x8001010A);
            string message = busy
                ? $"CorelDRAW не принял команду. Этап — {stage}.\n" +
                  "Закройте открытые диалоги CorelDRAW и дождитесь завершения других команд. " +
                  (source == null ? "Выберите исходный CDR." : $"Вернитесь к исходнику «{source}».") +
                  " Перед повторным запуском проверьте добавленные страницы. Если они неполные, отмените раскладку в CorelDRAW."
                : Ui.ErrorMessage(error,"Sticker Layout could not finish. Details are in last-error.log.");
            if(busy && Ui.English)
                message="CorelDRAW did not accept the command. Close any open CorelDRAW dialogs and wait for other commands to finish. "+
                    (source==null?"Select the source CDR.":$"Return to the source document “{source}”.")+
                    " Before trying again, check the pages that were added. If they are incomplete, undo the layout in CorelDRAW.";
            try
            {
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "last-error.log"),
                    $"{DateTimeOffset.Now:O} · {stage} · повторов отклонённых вызовов {filter?.Retries ?? 0}\n{error}");
            }
            catch { /* Сбой записи журнала не должен скрывать исходную ошибку. */ }
            if (test || inspect) Console.Error.WriteLine(error);
            else LocalizedDialog.Show(null!,message,Ui.DialogTitle,Ui.English);
            return 1;
        }
        finally
        {
            if (testDocument is not null)
            {
                try { Locked(mutex!, () => {
                    if(scratch && string.IsNullOrEmpty(testDocument.FilePath))
                    {
                        testDocument.Dirty=false;
                        testDocument.Close();
                    }
                    else if(testPath!=null && Drawing.SamePath(testDocument.FullFileName,testPath))
                    {
                        if(testCase=="undoLayers")testDocument.Dirty=false;
                        testDocument.Close();
                    }
                    return 0;
                }); }
                catch { }
            }
            // The drawing command and every user dialog have finished. Any remaining work is local cleanup.
            mutex?.Dispose();
            ProgressFeed.Send("exit");
            if (ownsWindow) ArmExitWatchdog();
            try
            {
                foreach(var art in arts) art.Picture?.Dispose();
                filter?.Dispose();
            }
            finally
            {
                if (ownsWindow) windowInstance!.ReleaseMutex();
                windowInstance?.Dispose();
            }
        }
    }

    private static void ArmExitWatchdog()
    {
        new Thread(() =>
        {
            Thread.Sleep(TimeSpan.FromSeconds(8));
            try
            {
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"last-process.log"),
                    $"{DateTimeOffset.Now:O} · PID {Environment.ProcessId} · превышен срок завершения процесса после закрытия окна.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            finally
            {
                using var process=Process.GetCurrentProcess();
                process.Kill();
            }
        }) { IsBackground=true, Name="StickerLayout exit watchdog" }.Start();
    }

    private static string[] UndoSnapshot(Document doc)
    {
        return Enumerable.Range(1,doc.Pages.Count).SelectMany(i =>
        {
            var page = doc.Pages[i];
            return new[] {$"{page.Name} {page.SizeWidth:0.####}×{page.SizeHeight:0.####}"}.Concat(
                Enumerable.Range(1,page.Layers.Count).Select(j =>
                {
                    var layer = page.Layers[j];
                    return $"{layer.Name} {layer.Editable} {layer.Printable} {layer.Shapes.Count}";
                }));
        }).ToArray();
    }

    private static T Locked<T>(Mutex mutex, Func<T> work)
    {
        bool acquired;
        try { acquired=mutex.WaitOne(TimeSpan.FromSeconds(5)); }
        catch(AbandonedMutexException)
        {
            mutex.ReleaseMutex();
            throw new LayoutMessageException("Предыдущая операция прервалась. Проверьте документ перед повторным запуском.","The previous operation was interrupted. Check the document before trying again.");
        }
        if (!acquired)
        {
            throw new LayoutMessageException("CorelDRAW занят другой автоматизацией. Повторите запуск после её завершения.","CorelDRAW is busy with another automation task. Try again once it has finished.");
        }
        try { return work(); }
        finally { mutex.ReleaseMutex(); }
    }

    private sealed record Owner(nint Handle) : IWin32Window;
}

