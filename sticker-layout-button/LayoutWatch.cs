using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace StickerLayout;

internal sealed record LayoutProgress(string Step,string File,int Block,int Blocks,int Done,int Total,bool Debug=false,int Batch=0,int Batches=0);

internal static class ProgressFeed
{
    internal static EventWaitHandle? Stop;
    internal static string File="";
    internal static int Block,Blocks,Done,Total;
    internal static bool DebugEnabled=System.IO.File.Exists(LayoutForm.DebugPath);
    private static long lastPulse;
    internal const int BatchSize=10;
    private static int batch,batches;
    internal static IEnumerable<(int Offset,int Count)> Groups(int total,string step)
    {
        try
        {
            for(int offset=0;offset<total;offset+=BatchSize)
            {
                if(Stop?.WaitOne(0)==true)throw new OperationCanceledException();
                batch=offset/BatchSize+1;
                batches=(total-1)/BatchSize+1;
                if(batches>1)Send(step);
                yield return (offset,Math.Min(BatchSize,total-offset));
            }
        }
        finally { batch=batches=0; }
    }

    internal static void Trace(string message)
    {
        if(Stop==null && !Console.IsOutputRedirected)return;
        if(DebugEnabled)
            Console.WriteLine($"TRACE {DateTime.Now:HH:mm:ss.fff} {message}");
        else if(Stop!=null && Environment.TickCount64-lastPulse>=1000)
        {
            lastPulse=Environment.TickCount64;
            Send("scan");
        }
    }

    internal static void Send(string step)
    {
        if(Stop==null)return;
        try { Console.WriteLine(JsonSerializer.Serialize(new LayoutProgress(step,File,Block,Blocks,Done,Total,DebugEnabled,batch,batches))); }
        catch(IOException) { Stop=null; }
    }

    internal static void Check()
    {
        if(Stop?.WaitOne(0)==true)
            throw new InvalidOperationException("Раскладка остановлена по запросу. Проверьте незавершённые блоки. Для отмены раскладки используйте Ctrl+Z в CorelDRAW.");
    }
}

internal sealed class StopButton : Button
{
    internal StopButton()
    {
        FlatStyle=FlatStyle.Flat;
        FlatAppearance.BorderSize=0;
        DoubleBuffered=true;
        Size=new Size(90,38);
        Anchor=AnchorStyles.Right;
        Margin=new Padding(0,0,3,0);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        g.Clear(Parent?.BackColor??Color.White);
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        bool hover=Enabled && ClientRectangle.Contains(PointToClient(Cursor.Position));
        var accent=Enabled ? Color.FromArgb(190,44,55) : Color.DimGray;
        var box=new RectangleF(1,1,Width-2,Height-2);
        var corner=new SizeF(Height/4f,Height/4f);
        using var fill=new SolidBrush(hover ? Color.FromArgb(255,226,228) : Color.FromArgb(255,246,246));
        using var edge=new Pen(accent,Focused ? 2f : 1.4f);
        g.FillRoundedRectangle(fill,box,corner);
        g.DrawRoundedRectangle(edge,box,corner);
        TextRenderer.DrawText(g,Text,Font,ClientRectangle,accent,
            TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding);
    }
}

internal sealed class LayoutWatch : Form
{
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window,out int processId);

    private readonly Label heading=new(){AutoEllipsis=true,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
    private readonly Label detail=new(){AutoEllipsis=true,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
    private readonly Label status=new(){Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
    private readonly ProgressBar bar=new(){Dock=DockStyle.Fill,Style=ProgressBarStyle.Marquee,MarqueeAnimationSpeed=28};
    private readonly Button wait=new(){AutoSize=true};
    private readonly Button stop=new StopButton();
    private readonly Button force=new(){AutoSize=true,Visible=false};
    private readonly bool english;
    private string T(string ru,string en)=>english?en:ru;
    protected override bool ShowWithoutActivation=>true;

    private LayoutWatch()
    {
        try { english=System.IO.File.ReadAllText(LayoutForm.LanguagePath)=="en"; }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
        Text=T("Раскладка наклеек","Sticker layout");
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedDialog;
        ControlBox=false;
        TopMost=true;
        FormClosing+=(_,e)=>{if(e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
        Font=new Font("Segoe UI",10);
        heading.Font=new Font(Font,FontStyle.Bold);
        ClientSize=new Size(525,215);
        BackColor=Color.White;
        ForeColor=Ui.Ink;
        Padding=new Padding(16);
        var body=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5};
        body.ColumnStyles.Add(new(SizeType.Percent,100));
        foreach(int height in new[]{32,31,29,44,44})body.RowStyles.Add(new(SizeType.Percent,height));
        wait.Text=T("Продолжить ожидание","Keep waiting");
        stop.Text=T("Стоп","Stop");
        stop.Font=heading.Font;
        force.Text=T("Завершить принудительно","Force quit");
        var header=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=2,Margin=Padding.Empty};
        header.ColumnStyles.Add(new(SizeType.Percent,100));
        header.ColumnStyles.Add(new(SizeType.Absolute,100));
        header.RowStyles.Add(new(SizeType.Percent,50));
        header.RowStyles.Add(new(SizeType.Percent,50));
        header.Controls.Add(heading,0,0);
        header.Controls.Add(detail,0,1);
        header.Controls.Add(stop,1,0);
        header.SetRowSpan(stop,2);
        body.Controls.Add(header,0,0);
        body.SetRowSpan(header,2);
        body.Controls.Add(bar);
        body.Controls.Add(status);
        body.Controls.Add(Ui.Flow(wait,force));
        Controls.Add(body);
    }

    internal static int Run(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var form=new LayoutWatch();
        return form.MonitorWorker(args);
    }

    private int MonitorWorker(string[] args)
    {
        string signal=@"Local\StickerStop-"+Guid.NewGuid().ToString("N");
        using var cancel=new EventWaitHandle(false,EventResetMode.ManualReset,signal);
        var info=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,RedirectStandardOutput=true,
            StandardOutputEncoding=System.Text.Encoding.UTF8,CreateNoWindow=true};
        foreach(var arg in args)info.ArgumentList.Add(arg);
        info.Environment["STICKER_PROGRESS_SIGNAL"]=signal;
        using var worker=new Process{StartInfo=info};
        LayoutProgress current=new("start","",0,0,0,0);
        LayoutProgress? shown=null;
        var trace=new System.Collections.Concurrent.ConcurrentQueue<string>();
        worker.OutputDataReceived+=(_,e)=>{
            if(e.Data is not {Length:>0} line)return;
            if(line.StartsWith("TRACE ",StringComparison.Ordinal)){trace.Enqueue(line[6..]);return;}
            if(line[0]!='{') { if(args[0]=="--test")Console.WriteLine(line); return; }
            try
            {
                if(JsonSerializer.Deserialize<LayoutProgress>(line) is {} next)
                    Interlocked.Exchange(ref current,next);
            }
            catch(JsonException) { }
        };
        int corelId=0;
        if(args[0]=="--window")GetWindowThreadProcessId(int.Parse(args[1]),out corelId);
        using var corel=corelId==0?null:Process.GetProcessById(corelId);
        using var timer=new System.Windows.Forms.Timer{Interval=150};
        var idle=Stopwatch.StartNew();
        var elapsed=Stopwatch.StartNew();
        bool stopping=false;
        var stopWait=new Stopwatch();
        bool CanForce(LayoutProgress progress) =>
            progress.Step=="scan" ? stopWait.Elapsed.TotalSeconds>=8 && idle.Elapsed.TotalSeconds>=8 :
            progress.Step is not ("pause" or "exit") && idle.Elapsed.TotalSeconds>=120;
        bool responsive=true;
        bool checking=false;
        int lastProbe=-1;
        bool initialized=false;
        bool warning=false;
        bool confirming=false;
        worker.Start();
        worker.BeginOutputReadLine();
        void Log(string text)
        {
            string dir=Path.Combine(AppContext.BaseDirectory,"runs");
            try
            {
                Directory.CreateDirectory(dir);
                string file=Path.Combine(dir,$"{worker.StartTime:yyyyMMdd-HHmmss}-{worker.Id}.log");
                File.AppendAllText(file,$"{DateTime.Now:HH:mm:ss} {text}{Environment.NewLine}");
                if(!initialized)
                    foreach(var old in Directory.GetFiles(dir,"*.log").OrderDescending().Skip(20))
                        File.Delete(old);
                initialized=true;
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
        }
        void FlushTrace()
        {
            if(trace.IsEmpty)return;
            idle.Restart();
            var lines=new System.Text.StringBuilder();
            while(trace.TryDequeue(out var line))lines.AppendLine(line);
            Log(lines.ToString().TrimEnd());
        }
        Log(ProgressFeed.DebugEnabled ? "Запуск · Debug" : "Запуск");
        wait.Click+=(_,_)=>idle.Restart();
        stop.Click+=(_,_)=>{
            if(stopping || worker.HasExited || Volatile.Read(ref current).Step is "ready" or "exit" or "pause")return;
            stopping=true;
            stop.Enabled=false;
            stop.Text=T("Ждём…","Stopping…");
            stopWait.Start();
            cancel.Set();
            Log("Запрошена остановка между операциями");
        };
        force.Click+=(_,_)=>{
            if(!stopping)return;
            var before=Volatile.Read(ref current);
            if(!CanForce(before) || confirming)return;
            confirming=true;
            try
            {
                string prompt=before.Step=="scan"
                    ? T("Распознавание не отвечает. Завершить процесс макроса? Выделение может измениться.",
                        "Recognition is not responding. End the layout process? The selection may change.")
                    : T("Принудительный выход может оставить незавершённую группу команд. Завершить процесс раскладки?",
                        "Force quitting may leave an unfinished undo group. End the layout process?");
                if(MessageBox.Show(this,prompt,Text,
                    MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes &&
                ReferenceEquals(before,Volatile.Read(ref current)) && CanForce(before) && !worker.HasExited)
            {
                    Log("Принудительная остановка подтверждена");
                    worker.Kill();
                }
            }
            finally { confirming=false; }
        };
        timer.Tick+=(_,_)=>{
            FlushTrace();
            if(worker.HasExited)
            {
                if(confirming)return;
                timer.Stop();
                System.Windows.Forms.Application.ExitThread();
                return;
            }
            var next=Volatile.Read(ref current);
            if(!ReferenceEquals(next,shown))
            {
                bool repeatedScan=next.Step=="scan" && shown?.Step=="scan";
                bool row=next.Step.Contains("· ряд ",StringComparison.Ordinal);
                int previousBatch=shown?.Batch??0;
                shown=next;
                idle.Restart();
                if(next.Debug || (!repeatedScan && !row) || next.Batches>1 && next.Batch!=previousBatch)
                    Log($"{next.File} · {next.Step}"+(next.Batches>1?$" · партия {next.Batch}/{next.Batches}":"")+$" · {next.Block}/{next.Blocks} · {next.Done}/{next.Total}");
            }
            if(corel?.HasExited==true || (next.Step=="exit" && idle.Elapsed.TotalSeconds>=8))
            {
                Log("Закрытие оставшегося процесса");
                if(!worker.HasExited)worker.Kill();
                return;
            }
            if(next.Step is "pause" or "exit" || elapsed.ElapsedMilliseconds<400){if(Visible)Hide();return;}
            if(!Visible)Show();
            var seconds=(int)idle.Elapsed.TotalSeconds;
            if(seconds>=30 && corel!=null && !checking && seconds!=lastProbe)
            {
                lastProbe=seconds;
                checking=true;
                _=Task.Run(()=>{
                    try { corel.Refresh(); responsive=corel.Responding; }
                    catch(InvalidOperationException) { responsive=false; }
                    finally { checking=false; }
                });
            }
            if(seconds>=60 && !warning)
            {
                Log("Нет прогресса 60 секунд");
                Activate();
            }
            warning=seconds>=60;
            heading.Text=next.Block>0?T($"Блок {next.Block} из {next.Blocks}   ·   {next.File}",$"Block {next.Block} of {next.Blocks}   ·   {next.File}"):next.File;
            detail.Text=next.Step switch {
                "start"=>T("Подключение к CorelDRAW","Connecting to CorelDRAW"),
                "scan"=>T("Распознавание наклеек","Reading designs"),
                "plan"=>T("Расчёт блоков","Planning blocks"),
                "ready"=>T("Раскладка проверена","Layout verified"),
                _=>english?"Placing and checking stickers":next.Step
            };
            if(next.Batches>1)
                detail.Text+=T($" · партия {next.Batch} из {next.Batches}",$" · batch {next.Batch} of {next.Batches}");
            if(next.Total>0)
            {
                bar.Style=ProgressBarStyle.Continuous;
                bar.Maximum=next.Total;
                bar.Value=Math.Min(next.Total,next.Done);
            }
            string count=next.Total==0?"":T($"Размещено {next.Done} из {next.Total} шт.",$"Placed {next.Done} of {next.Total}")+
                $"   ·   {100L*next.Done/next.Total}%";
            status.Text=stopping?T("Ожидаем завершения текущей операции","Waiting for the current operation to finish"):
                seconds>=30?T($"Без прогресса {seconds} с. CorelDRAW {(responsive?"отвечает":"не отвечает")}.",
                $"No progress for {seconds}s. CorelDRAW is {(responsive?"responding":"not responding")}."):count;
            status.ForeColor=seconds>=60?Color.Firebrick:Ui.Ink;
            wait.Visible=seconds>=60 && !stopping;
            stop.Enabled=!stopping && next.Step!="ready";
            force.Visible=stopping && CanForce(next);
        };
        timer.Start();
        System.Windows.Forms.Application.Run();
        timer.Stop();
        worker.WaitForExit();
        FlushTrace();
        Log($"Код завершения {worker.ExitCode} · {elapsed.Elapsed.TotalSeconds:F1} с");
        return worker.ExitCode;
    }
}

