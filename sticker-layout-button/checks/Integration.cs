using StickerLayout;
using Corel.Interop.VGCore;

internal static class Integration
{
    [STAThread] static void Main(string[] args)
    {
        using var mutex=new Mutex(false,@"Local\CorelDrawMcp_v27");
        if(!mutex.WaitOne(5000))throw new Exception("CorelDRAW занят");
        using var filter=new CorelCallFilter();
        var app=(Corel.Interop.VGCore.Application)Activator.CreateInstance(Type.GetTypeFromProgID("CorelDRAW.Application.27",true)!)!;
        if(app.Documents.Count!=0) throw new Exception("Проверка требует отдельной сессии.");
        string path=Path.Combine(Directory.CreateTempSubdirectory("StickerMulti-").FullName,"Виды.cdr");
        File.Copy(args[0],path);
        var doc=app.OpenDocument(path);
        try
        {
            if(doc.FullFileName!=path || doc.Pages.Count!=1)throw new Exception("Нужна одноcтраничная копия.");
            doc.Unit=cdrUnit.cdrMillimeter;
            var old=doc.Pages[1];
            var cut=Enumerable.Range(1,old.Shapes.Count).Select(i=>old.Shapes[i])
                .First(s=>!s.Layer.IsSpecialLayer && s.Outline.Type!=cdrOutlineType.cdrNoOutline && s.Outline.Color.Name=="CutContour");
            var outline=cut.Outline.GetCopy();
            var page=doc.InsertPagesEx(1,false,1,710,240);
            page.Activate();
            var art=page.CreateLayer("Образцы");
            var print=page.CreateLayer("PrintData");
            var cuts=page.CreateLayer("Резка");
            var notes=page.CreateLayer("Тиражи");
            Shape Make(int x,int y,int w,int h,string name,int n,bool separate,int bleed,int color)
            {
                double left=page.LeftX+x, bottom=page.BottomY+y;
                var frame=(separate?cuts:art).CreateRectangle2(left,bottom,w,h);
                frame.Fill.ApplyNoFill(); frame.Outline.CopyAssign(outline);
                var paint=(separate?print:art).CreateRectangle2(left-bleed,bottom+1,w+bleed+1,h-2);
                paint.Outline.SetNoOutline();
                paint.Fill.ApplyUniformFill(app.CreateRGBColor(19,color,190));
                var dot=(separate?print:art).CreateEllipse2(left+10,bottom+h/2,4,4);
                dot.Outline.SetNoOutline();dot.Fill.ApplyUniformFill(app.CreateRGBColor(255,215,44));
                Shape root=frame;
                if(!separate)
                {
                    var r=app.CreateShapeRange();
                    r.Add(frame);r.Add(paint);r.Add(dot);root=r.Group();
                }
                root.Name=name;
                if(n>0)notes.CreateArtisticTextWide(left+w/3,bottom-10,n.ToString()+" шт.",Font:"Arial",Size:12);
                return root;
            }
            var sample=Make(20,155,60,35,"Этикетка",73,false,0,75);
            Make(170,155,54,30,"Логотип",47,true,10,140);
            Make(320,155,39,24,"Марка",5,false,0,155);
            Make(470,155,46,19,"Артикул",4,true,2,195);
            sample.Duplicate(0,-95);
            if(args.Length>1)Make(325,55,42,26,"Проверить",5,true,11,220);
            old.Delete();
            doc.ClearSelection();
            doc.Save();
            Console.WriteLine(path);
        }
        finally {doc.Close();mutex.ReleaseMutex();}
    }
}
