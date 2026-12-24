using System.Diagnostics;
using System.Reflection;
namespace StickerLayout;
internal static class CheckStop
{
    [STAThread] static int Main(string[] args)
    {
        if(Environment.GetEnvironmentVariable("STICKER_PROGRESS_SIGNAL") is string name)
        {
            using var signal=EventWaitHandle.OpenExisting(name);
            ProgressFeed.Stop=signal;
            ProgressFeed.File="Проверка.cdr";
            using var groups=ProgressFeed.Groups(31,"scan").GetEnumerator();
            groups.MoveNext();
            groups.MoveNext();
            ProgressFeed.Send("scan");
            if(!signal.WaitOne(6000))return 2;
            try
            {
                typeof(Drawing).GetMethod("TraceScan",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,["Проверка отмены"]);
                return 3;
            }
            catch(TargetInvocationException ex) when(ex.InnerException is OperationCanceledException){return 0;}
        }
        ApplicationConfiguration.Initialize();
        using var form=(Form)Activator.CreateInstance(typeof(LayoutWatch),true)!;
        form.Opacity=0;
        var stop=(Button)typeof(LayoutWatch).GetField("stop",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(form)!;
        using var probe=new System.Windows.Forms.Timer{Interval=50};
        var clock=Stopwatch.StartNew();
        bool passed=false;
        probe.Tick+=(_,_)=>{
            if(!form.Visible || !stop.Visible || !stop.Enabled)return;
            probe.Stop();
            var pos=form.PointToClient(stop.PointToScreen(Point.Empty));
            Console.WriteLine($"Кнопка {stop.Text}, координаты {pos}, время {clock.ElapsedMilliseconds} мс");
            using var picture=new Bitmap(form.Width,form.Height);
            form.DrawToBitmap(picture,form.ClientRectangle with {Width=form.Width,Height=form.Height});
            picture.Save(Path.Combine(AppContext.BaseDirectory,"StopCheck.png"));
            if(stop.Width!=90 || stop.Height!=38)throw new Exception("Размер кнопки");
            stop.PerformClick();
            passed=!stop.Enabled && pos.X>form.ClientSize.Width/2 && pos.Y<form.ClientSize.Height/3 && clock.ElapsedMilliseconds<2000;
        };
        probe.Start();
        int result=(int)typeof(LayoutWatch).GetMethod("MonitorWorker",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(form,[new[]{"--test","scan"}])!;
        if(!passed || result!=0)throw new Exception($"Сбой остановки {result}");
        Console.WriteLine("Сигнал получен, распознавание остановлено, процесс завершился.");
        return 0;
    }
}
