#:property TargetFramework=net10.0-windows
#:property UseWindowsForms=true
#:property PublishAot=false
#:property PublishTrimmed=false
#:property OutputType=Exe
#:property NuGetAudit=false

using System.Reflection;
using System.Windows.Forms;
using System.Drawing;

internal static class CheckForm
{
    [STAThread] static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var folder=args.Length>0?Path.GetFullPath(args[0]):Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OpenBot","CorelStickerLayout");
        var lib=Assembly.LoadFrom(Path.Combine(folder,"StickerLayout.dll"));
        Type TypeOf(string t)=>lib.GetType("StickerLayout."+t,true)!;
        var art=TypeOf("Artwork");
        var formType=TypeOf("LayoutForm");
        var tmp=Directory.CreateTempSubdirectory("StickerUI-").FullName;
        var prefs=Path.Combine(tmp,"params.json");
        formType.GetField("PrefPath",BindingFlags.Static|BindingFlags.NonPublic)!.SetValue(null,prefs);
        var arts=Array.CreateInstance(art,4);
        for(int i=0;i<4;i++)
        {
            object a=Activator.CreateInstance(art)!;
            void Set(string key,object? v)=>art.GetField(key)!.SetValue(a,v);
            Set("Number",i+1);Set("Name",new[]{"Этикетка","Логотип","Марка","Артикул"}[i]);
            Set("Bounds",Activator.CreateInstance(TypeOf("Box"),0d,0d,51d+i,25d));
            Set("Key","asset"+i);Set("Status",i%2==0?"Группа":"По слоям");
            Set("Quantity",i==2?null:1100+i);
            using var brush=new SolidBrush(Color.FromArgb(21,82+i*36,165));
            var bmp=new Bitmap(90,40);
            using(var g=Graphics.FromImage(bmp)){g.FillRectangle(brush,0,0,90,40);g.FillEllipse(Brushes.Gold,10,10,20,20);}
            Set("Picture",bmp);
            arts.SetValue(a,i);
        }
        void Check(bool success,string reason){if(!success)throw new InvalidOperationException(reason);}
        Form Start()=> (Form)Activator.CreateInstance(formType,"Проверка.cdr",arts,"Активная страница",null)!;
        T Field<T>(Form f,string name)=>(T)formType.GetField(name,BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(f)!;
        void Simulate(Form f,Action<Form> act)
        {
            f.Opacity=0;f.ShowInTaskbar=false;
            Exception? failure=null;
            f.Shown+=(_,_)=>{try{act(f);}catch(Exception e){failure=e;}finally{if(f.DialogResult==DialogResult.None)f.DialogResult=DialogResult.Cancel;}};
            f.ShowDialog();
            if(failure!=null)throw failure;
        }
        using var form=Start();
        CheckBox DebugBox(Form f)=>(CheckBox)f.Controls.Find("debugLog",true).Single();
        Simulate(form,f=>{
            Check(!DebugBox(f).Checked,"По умолчанию нужен обычный журнал");
            DebugBox(f).Checked=true;
            var grid=Field<DataGridView>(f,"grid");
            var min=Field<NumericUpDown>(f,"minHeight");
            var max=Field<NumericUpDown>(f,"maxHeight");
            Check(min.Value==300 && max.Value==350 && min.Increment==10 && max.Increment==10,"Высота");
            Check(Field<NumericUpDown>(f,"margin").Value==50,"Поля");
            Check(Field<NumericUpDown>(f,"groupGap").Value==12 && Field<NumericUpDown>(f,"groupGap").Minimum==12,"Между видами");
            foreach(var r in Field<CheckBox[]>(f,"rolls"))r.Checked=true;
            var rotateAll=Field<CheckBox>(f,"rotation");
            typeof(CheckBox).GetMethod("OnClick",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(rotateAll,[EventArgs.Empty]);
            var gap=Field<NumericUpDown>(f,"gap");
            Check(gap.Increment==1 && gap.DecimalPlaces==2,"Шаг зазора и дробный ввод");
            var fill=Field<CheckBox>(f,"maxFill");
            Check(fill.Checked,"Настройки заполнения");
            fill.Checked=false;
            gap.Value=-0.5m;
            gap.UpButton();
            Check(gap.Value==0.5m,"Увеличение зазора на 1 мм");
            gap.DownButton();
            Check(gap.Value==-0.5m,"Уменьшение зазора на 1 мм");
            Field<NumericUpDown>(f,"margin").Value=40;
            Field<NumericUpDown[]>(f,"sizes")[0].Value=1040;
            Check(grid.Rows.Count==4 && grid.Rows[0].Cells["qty"].Value?.ToString()=="1100","Тираж");
            grid.Rows[1].Cells["rotate"].Value=false;
            grid.Rows[3].Cells["use"].Value=false;
            using var img=new Bitmap(f.Width,f.Height);
            f.DrawToBitmap(img,new Rectangle(Point.Empty,f.Size));
            img.Save(Path.Combine(tmp,"form.png"));
            Console.WriteLine(Path.Combine(tmp,"form.png"));
            min.Value=351;f.AcceptButton!.PerformClick();
            Check(f.DialogResult==DialogResult.None,"Недопустимая высота");
            min.Value=300;f.AcceptButton.PerformClick();
            Check(f.DialogResult==DialogResult.None,"Пустой тираж");
            grid.EndEdit();grid.Rows[2].Cells["qty"].Value="8";f.AcceptButton.PerformClick();
            Check(f.DialogResult==DialogResult.OK,"Команда отклонена. "+Field<Label>(f,"error").Text);
        });
        var orders=(Array)formType.GetProperty("Orders")!.GetValue(form)!;
        Check(orders.Length==3 && (bool)TypeOf("Order").GetProperty("Rotate")!.GetValue(orders.GetValue(0))! &&
            !(bool)TypeOf("Order").GetProperty("Rotate")!.GetValue(orders.GetValue(1))!,"Выбор и повороты");
        Size remembered=default;
        using(var resized=Start())
            Simulate(resized,f=>{
                f.WindowState=FormWindowState.Normal;
                f.Size=new Size(1015,665);
                remembered=f.Size;
                f.DialogResult=DialogResult.Cancel;
            });
        using var next=Start();
        Simulate(next,f=>{
            Check(f.Size==remembered,"Размер окна после отмены");
            Check(!Field<CheckBox>(f,"maxFill").Checked,"Память заполнения");
            Check(DebugBox(f).Checked,"Debug не сохранился");
            DebugBox(f).Checked=false;
            var grid=Field<DataGridView>(f,"grid");
            Check(Field<NumericUpDown>(f,"gap").Value==-0.5m && Field<NumericUpDown[]>(f,"sizes")[0].Value==1040,"Память");
            Check(grid.Rows[2].Cells["qty"].Value?.ToString()=="8" && grid.Rows[3].Cells["use"].Value is false,"Тираж и выбор не восстановлены");
            var fill=Field<CheckBox>(f,"fillFirst");
            fill.Checked=true;
            grid.Rows[0].Cells["qty"].Value="741";
            Check(grid.Rows[1].Cells["qty"].Value?.ToString()=="741" && grid.Rows[2].Cells["qty"].Value?.ToString()=="741","Заполнение по первой строке");
            grid.CurrentCell=grid.Rows[0].Cells["qty"];
            grid.Focus();
            Check(grid.BeginEdit(true),"Тираж не открыт для редактирования");
            var editor=grid.EditingControl!;
            editor.Focus();
            var clipboardBefore=Clipboard.GetDataObject();
            try
            {
                Clipboard.SetText("842");
                var shortcut=editor.GetType().GetMethod("ProcessCmdKey",BindingFlags.NonPublic|BindingFlags.Instance)!;
                Check((bool)shortcut.Invoke(editor,[new Message(),Keys.Control|Keys.V])! &&
                    grid.CurrentCell.RowIndex==0 && grid.CurrentCell.ColumnIndex==4 &&
                    grid.Rows[0].Cells["qty"].Value?.ToString()=="842" &&
                    grid.Rows[1].Cells["qty"].Value?.ToString()=="842",
                    "Тираж и заполнение по первой строке должны обновляться при вставке без смены ячейки");
            }
            finally
            {
                if(clipboardBefore==null)Clipboard.Clear();
                else Clipboard.SetDataObject(clipboardBefore,true);
            }
            var paste=formType.GetMethod("PasteCounts",BindingFlags.NonPublic|BindingFlags.Instance)!;
            Check((bool)paste.Invoke(f,["31\r\n42\r\n53",0])! && !fill.Checked &&
                grid.Rows[1].Cells["qty"].Value?.ToString()=="42","Вставка столбца");
            Check(!(bool)paste.Invoke(f,["12\nabc",0])! && grid.Rows[0].Cells["qty"].Value?.ToString()=="31","Частичная вставка");
            Field<ComboBox>(f,"destination").SelectedIndex=1;
            Field<ComboBox>(f,"mode").SelectedIndex=2;
            var language=(ComboBox)f.Controls.Find("layoutLanguage",true).Single();
            language.SelectedIndex=1;
            Check(f.Text=="Lay Out Stickers" && grid.Columns["qty"]!.HeaderText=="Quantity" &&
                Field<ComboBox>(f,"destination").SelectedIndex==1 && Field<ComboBox>(f,"mode").SelectedIndex==2 &&
                grid.Rows[1].Cells["qty"].Value?.ToString()=="42","Язык и параметры после переключения");
            grid.Rows[0].Cells["qty"].Value="";
            f.AcceptButton!.PerformClick();
            Check(f.DialogResult==DialogResult.OK,"MaxBlock");
        });
        using var last=Start();
        Check(!DebugBox(last).Checked,"Debug не выключился");
        Simulate(last,f=>Check(f.Text=="Lay Out Stickers" && Field<ComboBox>(f,"destination").SelectedIndex==1 && Field<ComboBox>(f,"mode").SelectedIndex==2 && Field<DataGridView>(f,"grid").Rows[1].Cells["qty"].Value?.ToString()=="42","Размещение и тираж из памяти"));
        var mt=TypeOf("MatchChoice");var list=(System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(mt))!;
        list.Add(Activator.CreateInstance(mt,null,"Пример","Несколько контуров",new[]{"Первый","Второй"}));
        using var chooser=(Form)Activator.CreateInstance(TypeOf("MatchForm"),list)!;
        Simulate(chooser,f=>{
            var shell=(TableLayoutPanel)f.Controls[0];var table=(DataGridView)shell.GetControlFromPosition(0,1)!;
            Check(f.Text=="Match artwork to cut contours" && table.Columns[0].HeaderText=="Preview" &&
                table.Columns[3].HeaderText=="Assign to contour" &&
                ((DataGridViewComboBoxCell)table.Rows[0].Cells[3]).Items[0]?.ToString()=="Skip object",
                "Перевод сопоставления");
            table.Rows[0].Cells[3].Value="Второй";
            ((Button)shell.GetControlFromPosition(0,2)!.Controls[0]).PerformClick();
            Check(((int[])f.GetType().GetProperty("Assignments")!.GetValue(f)!)[0]==1,"Не выбран контур");
        });
        var contourType=TypeOf("ContourSettings");
        var flags=BindingFlags.NonPublic|BindingFlags.Static;
        var load=contourType.GetMethod("Load",flags)!;
        var edit=contourType.GetMethod("Edit",flags)!;
        var defaults=(HashSet<string>)load.Invoke(null,null)!;
        Check(defaults.SetEquals(["CutContour","FlexCut"]),"Цвета контуров по умолчанию");
        using var contourTimer=new System.Windows.Forms.Timer{Interval=100};
        Exception? contourFailure=null;
        contourTimer.Tick+=(_,_)=>{
            var dialog=Application.OpenForms.Cast<Form>().SingleOrDefault(x=>x.Text=="Cut contour colors");
            if(dialog==null)return;
            contourTimer.Stop();
            try
            {
                var panel=(TableLayoutPanel)dialog.Controls[0];
                var input=panel.Controls.OfType<TextBox>().Single();
                Check(input.Text=="CutContour, FlexCut","Список имён через запятую");
                input.Text=" cutcontour , FlexCut, FLEXCUT ";
                panel.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>().First().PerformClick();
                dialog.AcceptButton!.PerformClick();
            }
            catch(Exception e){contourFailure=e;dialog.DialogResult=DialogResult.Cancel;}
        };
        contourTimer.Start();
        Check((bool)edit.Invoke(null,[form,(Func<string[]>)(()=>["MARK"])])!,"Список цветов не применился");
        if(contourFailure!=null)throw contourFailure;
        Check(((HashSet<string>)load.Invoke(null,null)!).SetEquals(["CutContour","FlexCut","MARK"]),
            "Список цветов и выбор из выделения не сохранились");
        void CheckDialog(string title,Action<Form> verify,Action show)
        {
            using var timer=new System.Windows.Forms.Timer{Interval=80};
            Exception? failure=null;
            bool seen=false;
            timer.Tick+=(_,_)=>{
                var dialog=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f.Text==title);
                if(dialog==null)return;
                timer.Stop();
                seen=true;
                try {verify(dialog);}
                catch(Exception ex){failure=ex;}
                finally {dialog.DialogResult=DialogResult.Cancel;}
            };
            timer.Start();
            show();
            if(failure!=null)throw failure;
            Check(seen,"Окно не появилось");
        }
        var texts=BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
        var report=TypeOf("Ui").GetMethod("ShowReport",texts)!;
        CheckDialog("Layout complete",d=>{
            Check(((Control)d.AcceptButton!).Text=="Done","Кнопка отчёта");
            Check(d.Controls.OfType<TextBox>().Single().Text==@"C:\Расчёт\зазор.cdr","Путь не преобразуется при показе отчёта");
        },()=>report.Invoke(null,[form,@"C:\Расчёт\зазор.cdr",true]));
        var warning=lib.GetType("LocalizedDialog",true)!.GetMethod("Show",texts)!;
        CheckDialog("Sticker layout",d=>{
            var buttons=d.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>().Select(b=>b.Text);
            Check(buttons.Order().SequenceEqual(new[]{"No","Yes"}),"Кнопки подтверждения");
        },()=>warning.Invoke(null,[form,"Open contour settings?","Sticker layout",true,MessageBoxButtons.YesNo]));
        Console.WriteLine("Проверены форма, выбор видов, поворот, тираж, высота, отрицательный зазор, память, MaxBlock и сопоставление.");
    }
}
