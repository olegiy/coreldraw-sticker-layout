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
            if (reloaded.Name != projectName || !Equals(response, "StickerLayout/1"))
                throw new InvalidOperationException("Контрольный вызов макроса не прошёл.");
            Console.WriteLine(output);
            return;
        }
        throw new InvalidOperationException("Редактор VBA не показал созданный проект.");
    }
    finally { mutex.ReleaseMutex(); }
}
