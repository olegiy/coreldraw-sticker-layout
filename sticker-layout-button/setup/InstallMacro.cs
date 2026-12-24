using Corel.Interop.VGCore;

const string projectName = "OpenBotStickerLayout";
const string moduleName = "StickerCommand";

if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
{
    int status = 1;
    var thread = new Thread(() =>
    {
        try { Install(args); status = 0; }
        catch (Exception error) { Console.Error.WriteLine(error); }
    });
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    return status;
}

Install(args);
return 0;

static void Install(string[] args)
{
    if(args is ["--update-copy",var moduleFile,var sourceGms,var targetGms])
    {
        UpdateCopy(moduleFile,sourceGms,targetGms);
        return;
    }
    if (args.Length != 2) throw new ArgumentException("Нужны путь к исходнику макроса и путь для GMS.");
    bool complete = args[0] == "--complete";
    string output = Path.GetFullPath(args[1]);
    if (File.Exists(output) != complete) throw new IOException("Состояние файла GMS не соответствует операции.");
    using var mutex = new Mutex(false, @"Local\CorelDrawMcp_v27");
    if (!mutex.WaitOne(TimeSpan.FromSeconds(10))) throw new InvalidOperationException("CorelDRAW занят.");
    try
    {
        var application = (Corel.Interop.VGCore.Application)Activator.CreateInstance(
            Type.GetTypeFromProgID("CorelDRAW.Application.27", true)!)!;
        var projects = application.GMSManager.Projects;
        var known = Enumerable.Range(1, projects.Count).Select(index => projects[index])
            .SingleOrDefault(project => project.Name == projectName);
        if ((known is not null) != complete ||
            (known is not null && !string.Equals(known.FullFileName, output, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Не подтверждён путь загруженного проекта.");
        if (!application.InitializeVBA()) throw new InvalidOperationException("Не удалось запустить VBA.");
        dynamic editor = application.VBE;
        dynamic vbaProjects = editor.VBProjects;
        for (int index = 1; index <= (int)vbaProjects.Count; index++)
        {
            if ((int)vbaProjects.Item(index).Mode != 2)
                throw new InvalidOperationException("Редактор VBA занят.");
        }
        var project = known ?? projects.Create(projectName, false, output);
        for (int index = 1; index <= (int)vbaProjects.Count; index++)
        {
            dynamic item = vbaProjects.Item(index);
            if ((string)item.Name != projectName) continue;
            if (!complete)
            {
                dynamic module = item.VBComponents.Add(1);
                module.Name = moduleName;
                module.CodeModule.AddFromString(File.ReadAllText(Path.GetFullPath(args[0])));
            }
            editor.ActiveVBProject = item;
            dynamic command = editor.CommandBars.FindControl(1, 3);
            if (command is null || !(bool)command.Enabled || (int)command.Id != 3 ||
                !((string)editor.ActiveVBProject.Name).Equals(projectName, StringComparison.Ordinal))
                throw new InvalidOperationException("Редактор не подтвердил команду сохранения проекта.");
            command.Execute();
            if (project.Dirty || !File.Exists(output))
                throw new InvalidOperationException("VBA не подтвердил сохранение GMS.");
            project.Unload();
            var reloaded = projects.Load(output, false, false);
            object[] parameters = [];
            var response = application.GMSManager.RunMacro(projectName, moduleName + ".CheckInstall", ref parameters);
            if (reloaded.Name != projectName || !Equals(response, "StickerLayout/2"))
                throw new InvalidOperationException("Контрольный вызов макроса не прошёл.");
            Console.WriteLine(output);
            return;
        }
        throw new InvalidOperationException("Редактор VBA не показал созданный проект.");
    }
    finally { mutex.ReleaseMutex(); }
}

static void UpdateCopy(string modulePath,string originalPath,string outputPath)
{
    var original=Path.GetFullPath(originalPath);
    var output=Path.GetFullPath(outputPath);
    string code=File.ReadAllText(modulePath);
    File.Copy(original,output);
    using var mutex=new Mutex(false,@"Local\CorelDrawMcp_v27");
    if(!mutex.WaitOne(TimeSpan.FromSeconds(10)))
        throw new InvalidOperationException("CorelDRAW занят.");

    try
    {
        var application=(Corel.Interop.VGCore.Application)Activator.CreateInstance(
            Type.GetTypeFromProgID("CorelDRAW.Application.27",true)!)!;
        if(!application.InitializeVBA())throw new InvalidOperationException("Не удалось открыть VBA.");
        dynamic editor=application.VBE;
        dynamic vbaProjects=editor.VBProjects;
        for(int i=1;i<=(int)vbaProjects.Count;i++)
            if((int)vbaProjects.Item(i).Mode!=2)
                throw new InvalidOperationException("Редактор VBA занят.");

        var projects=application.GMSManager.Projects;
        var source=Enumerable.Range(1,projects.Count).Select(i=>projects[i]).SingleOrDefault(p=>p.Name==projectName);
        if(source!=null && (source.Dirty || !string.Equals(source.FullFileName,original,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Проект VBA открыт из другой папки или имеет несохранённые изменения.");

        bool restoreSource=source!=null;
        source?.Unload();
        try
        {
            var staged=projects.Load(output,false,false);
            try
            {
                if(staged.Name!=projectName || !string.Equals(staged.FullFileName,output,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Не подтверждён путь копии VBA.");
                dynamic item=vbaProjects.Item(projectName);
                dynamic module=item.VBComponents.Item(moduleName).CodeModule;
                module.DeleteLines(1,(int)module.CountOfLines);
                module.AddFromString(code);
                editor.ActiveVBProject=item;
                dynamic save=editor.CommandBars.FindControl(1,3);
                if(save is null || !(bool)save.Enabled || (string)editor.ActiveVBProject.Name!=projectName)
                    throw new InvalidOperationException("Не удалось выбрать команду сохранения копии VBA.");
                save.Execute();
                if(staged.Dirty)throw new InvalidOperationException("Копия VBA не сохранена.");
            }
            finally { staged.Unload(); }

            var verified=projects.Load(output,false,false);
            try
            {
                object[] parameters=[];
                var response=application.GMSManager.RunMacro(projectName,moduleName+".CheckInstall",ref parameters);
                if(!Equals(response,"StickerLayout/2"))
                    throw new InvalidOperationException("Обновлённый макрос не подтвердил версию.");
            }
            finally { verified.Unload(); }
        }
        finally
        {
            if(restoreSource)projects.Load(original,false,false);
        }
    }
    finally { mutex.ReleaseMutex(); }
}
