using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text.Json;

namespace StickerLayout;

internal sealed record Settings(decimal[] Widths, decimal MinHeight, decimal MaxHeight, decimal Gap,
    bool Rotate, int Quantity, decimal Margin, int Mode=0, decimal GroupGap=12,bool CurrentPage=false,bool FillFirst=false,bool MaxFill=true,bool English=false);
internal sealed record MatchChoice(Bitmap? Image,string Text,string Reason,string[] Options);

internal static class Ui
{
    internal static readonly Color Ink=Color.FromArgb(29,48,70), Blue=Color.FromArgb(0,98,142);
    internal static bool? SessionEnglish;
    internal static bool English => SessionEnglish ?? LayoutForm.ReadSavedEnglish();
    internal static string T(string russian,string english) => English ? english : russian;
    internal static string DialogTitle => T("Раскладка наклеек","Sticker layout");

    internal static string ErrorMessage(Exception error,string englishFallback)
    {
        if(!English || error is LayoutMessageException)return error.Message;
        return $"{englishFallback} (0x{error.HResult:X8})";
    }

    public static Label Caption(string text,bool bold=false) => new() {Text=text,AutoSize=true,UseMnemonic=false,
        ForeColor=Ink,Font=new Font("Segoe UI",bold?10:9.5f,bold?FontStyle.Bold:FontStyle.Regular),Margin=new Padding(3,6,6,4)};
    public static FlowLayoutPanel Flow(params Control[] controls)
    {
        var p=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=new Padding(0),Dock=DockStyle.Fill};
        p.Controls.AddRange(controls);
        return p;
    }
    public static DataGridView Table()=>new(){
        Dock=DockStyle.Fill,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToResizeRows=false,
        RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,
        BackgroundColor=Color.White,BorderStyle=BorderStyle.None,CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal,
        GridColor=Color.FromArgb(222,229,236),SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false,
        EnableHeadersVisualStyles=false,ColumnHeadersHeight=35,ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
        ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{Font=new Font("Segoe UI",9.5f,FontStyle.Bold),BackColor=Ink,ForeColor=Color.White,SelectionBackColor=Ink},
        DefaultCellStyle=new DataGridViewCellStyle{ForeColor=Ink,SelectionBackColor=Color.FromArgb(215,237,251),SelectionForeColor=Ink,Padding=new Padding(3)},
        RowTemplate={Height=60},EditMode=DataGridViewEditMode.EditOnEnter};
    public static DataGridViewImageColumn IconColumn()=>new(){Name="icon",HeaderText="Образец",ImageLayout=DataGridViewImageCellLayout.Zoom,
        ReadOnly=true,FillWeight=104,DefaultCellStyle=new DataGridViewCellStyle{NullValue=null,Padding=new Padding(4)}};
    public static Button ActionButton(string text)=>new(){Text=text,AutoSize=true,BackColor=Blue,ForeColor=Color.White,
        FlatStyle=FlatStyle.Flat,Padding=new Padding(13,5,13,5),Cursor=Cursors.Hand};

    internal enum Glyph { Roll, Margins, MinHeight, MaxHeight, Gap, DesignSpacing, Sliders, Layout, Close }

    internal static void AddIcon(ButtonBase button,Glyph glyph)
    {
        const int iconWidth=24;
        Bitmap? image=null;
        void Update()
        {
            var next=new Bitmap(button.LogicalToDeviceUnits(iconWidth),button.LogicalToDeviceUnits(24));
            using var g=Graphics.FromImage(next);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.ScaleTransform((float)next.Width/iconWidth,next.Height/24f);
            Color color=button.Enabled?button.ForeColor:SystemColors.GrayText;
            bool on=button is CheckBox { Checked:true };
            if(glyph==Glyph.Roll)
            {
                DrawBadge(g,glyph,on);
            }
            else
            {
                g.TranslateTransform(3,3);
                g.ScaleTransform(18f/16,18f/16);
                DrawGlyph(g,glyph,color);
            }
            button.Image=next;
            image?.Dispose();
            image=next;
        }
        button.TextImageRelation=TextImageRelation.ImageBeforeText;
        button.HandleCreated+=(_,_)=>Update();
        button.DpiChangedAfterParent+=(_,_)=>Update();
        button.EnabledChanged+=(_,_)=>Update();
        if(button is CheckBox toggle)
            toggle.CheckedChanged+=(_,_)=>Update();
        button.Disposed+=(_,_)=>image?.Dispose();
        Update();
    }

    internal static CheckBox IconToggle()=>new()
    {
        Appearance=Appearance.Button,FlatStyle=FlatStyle.Flat,AutoSize=false,Size=new Size(30,29),
        FlatAppearance={BorderSize=0,CheckedBackColor=Color.FromArgb(231,241,247),
            MouseOverBackColor=Color.FromArgb(231,241,247)},Cursor=Cursors.Hand
    };

    internal static Control FieldIcon(Glyph glyph)=>new FieldBadge(glyph);

    private sealed class FieldBadge : Control
    {
        private readonly Glyph glyph;

        internal FieldBadge(Glyph glyph)
        {
            this.glyph=glyph;
            Size=new Size(30,29);
            TabStop=false;
            SetStyle(ControlStyles.Selectable,false);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;
            var state=g.Save();
            g.SmoothingMode=SmoothingMode.AntiAlias;
            float scale=Math.Min(Width/30f,Height/29f);
            g.TranslateTransform((Width-24*scale)/2,(Height-24*scale)/2);
            g.ScaleTransform(scale,scale);
            DrawBadge(g,glyph);
            g.Restore(state);
        }
    }

    private static void DrawBadge(Graphics g,Glyph glyph,bool selected=false)
    {
        using var fill=new SolidBrush(selected?Blue:Color.FromArgb(224,238,247));
        g.FillEllipse(fill,0,0,24,24);
        var transform=g.Save();
        g.TranslateTransform(4,4);
        DrawGlyph(g,glyph,selected?Color.White:Blue);
        g.Restore(transform);
        if(selected)
        {
            g.FillEllipse(Brushes.White,15,0,9,9);
            using var check=new Pen(Blue,1.2f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
            g.DrawLines(check,[new PointF(17.3f,4.4f),new PointF(19,6),new PointF(21.8f,2.9f)]);
        }
    }

    private static void DrawGlyph(Graphics g,Glyph glyph,Color color)
    {
        using var pen=new Pen(color,1.35f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
        switch(glyph)
        {
            case Glyph.Roll:
                g.DrawEllipse(pen,2,2,6,9);
                g.DrawEllipse(pen,4,5,2,3);
                g.DrawLine(pen,5,2,13,2);
                g.DrawLines(pen,[new Point(5,11),new Point(10,11),new Point(13,14),new Point(14,14),new Point(14,5)]);
                break;
            case Glyph.Margins:
                g.DrawRectangle(pen,1,3,14,10);
                g.DrawLine(pen,5,4,5,12);
                g.DrawLine(pen,11,4,11,12);
                break;
            case Glyph.MinHeight:
            case Glyph.MaxHeight:
                bool max=glyph==Glyph.MaxHeight;
                g.DrawLine(pen,2,max?2:14,14,max?2:14);
                g.DrawLine(pen,8,5,8,11);
                g.DrawLines(pen,[new Point(5,8),new Point(8,max?5:11),new Point(11,8)]);
                break;
            case Glyph.Gap:
                g.DrawLine(pen,2,3,2,13);
                g.DrawLine(pen,14,3,14,13);
                g.DrawLine(pen,4,8,12,8);
                g.DrawLines(pen,[new Point(6,6),new Point(4,8),new Point(6,10)]);
                g.DrawLines(pen,[new Point(10,6),new Point(12,8),new Point(10,10)]);
                break;
            case Glyph.DesignSpacing:
                g.DrawRectangle(pen,2,1.5f,12,3);
                g.DrawRectangle(pen,2,11.5f,12,3);
                g.DrawLine(pen,6,8,10,8);
                break;
            case Glyph.Sliders:
                g.DrawLine(pen,2,4,5,4);
                g.DrawLine(pen,9,4,14,4);
                g.DrawEllipse(pen,5,2,4,4);
                g.DrawLine(pen,2,12,8,12);
                g.DrawLine(pen,12,12,14,12);
                g.DrawEllipse(pen,8,10,4,4);
                break;
            case Glyph.Layout:
                g.DrawRectangle(pen,2,2,12,12);
                g.DrawLine(pen,8,2,8,14);
                g.DrawLine(pen,8,8,14,8);
                break;
            case Glyph.Close:
                g.DrawLine(pen,4,4,12,12);
                g.DrawLine(pen,12,4,4,12);
                break;
        }
    }

    public static void ShowReport(IWin32Window owner,string text,bool english=false)
    {
        using var form=new Form{Text=english?"Layout complete":"Раскладка готова",StartPosition=FormStartPosition.CenterParent,
            Font=new Font("Segoe UI",10),ClientSize=new Size(740,Math.Clamp(100+text.Split('\n').Length*23,290,650)),MinimizeBox=false};
        var report=new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
            Dock=DockStyle.Fill,BackColor=Color.White,Text=text.ReplaceLineEndings(),BorderStyle=BorderStyle.None,ForeColor=Ink};
        var close=ActionButton(english?"Done":"Готово");close.DialogResult=DialogResult.OK;
        var line=Flow(close);line.Dock=DockStyle.Bottom;line.FlowDirection=FlowDirection.RightToLeft;
        form.Padding=new Padding(16);form.Controls.Add(report);form.Controls.Add(line);
        form.AcceptButton=close;form.CancelButton=close;
        form.Shown+=(_,_)=>{report.Select(0,0);report.ScrollToCaret();close.Focus();};
        form.ShowDialog(owner);
    }
    public static Button Cancel()=>new(){Text="Отмена",AutoSize=true,DialogResult=DialogResult.Cancel,Padding=new Padding(10,5,10,5)};
    public static TableLayoutPanel Shell(Form form,string title,int w,int h)
    {
        form.Text=title;form.Font=new Font("Segoe UI",9.5f);form.StartPosition=FormStartPosition.CenterParent;
        form.BackColor=Color.FromArgb(244,247,250);form.ShowInTaskbar=false;form.MinimizeBox=false;
        form.AutoScaleMode=AutoScaleMode.Dpi;form.AutoScaleDimensions=new SizeF(96,96);
        form.MinimumSize=new Size(780,490);form.ClientSize=new Size(w,h);
        form.Shown+=(_,_)=>{
            var area=Screen.FromControl(form).WorkingArea;
            if(form.Height>area.Height || form.Width>area.Width)form.WindowState=FormWindowState.Maximized;
        };
        var body=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(16),ColumnCount=1,RowCount=3,AutoScroll=true};
        body.ColumnStyles.Add(new(SizeType.Percent,100));
        body.RowStyles.Add(new(SizeType.AutoSize));body.RowStyles.Add(new(SizeType.Percent,100));body.RowStyles.Add(new(SizeType.AutoSize));
        form.Controls.Add(body);
        return body;
    }
}

internal sealed class LayoutMessageException(string russian,string english) : InvalidOperationException(Ui.T(russian,english));

internal sealed class MatchForm : Form
{
    public int[] Assignments {get; private set;}=[];
    public MatchForm(List<MatchChoice> matches)
    {
        bool english=Ui.English;
        string T(string ru,string en)=>english?en:ru;
        var body=Ui.Shell(this,T("Сопоставление графики и контуров","Match artwork to cut contours"),940,510);
        body.Controls.Add(Ui.Caption(T("Выберите контур для каждого объекта. Допуск наружу — 10 мм. Можно пропустить лишнюю графику.","Select a cut contour for each object. Up to 10 mm of overhang is allowed. Unneeded artwork can be skipped."),true),0,0);
        var table=Ui.Table();
        var sample=Ui.IconColumn();sample.HeaderText=T("Образец","Preview");
        table.Columns.Add(sample);
        table.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=T("Графика","Artwork"),ReadOnly=true,FillWeight=180});
        table.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=T("Причина","Reason"),ReadOnly=true,FillWeight=150});
        table.Columns.Add(new DataGridViewComboBoxColumn{HeaderText=T("К какому контуру отнести","Assign to contour"),FillWeight=280});
        foreach(DataGridViewColumn c in table.Columns)c.SortMode=DataGridViewColumnSortMode.NotSortable;
        foreach(var m in matches)
        {
            var row=table.Rows[table.Rows.Add(m.Image!,m.Text,m.Reason,null!)];
            var pick=(DataGridViewComboBoxCell)row.Cells[3];
            pick.Items.Add(T("Пропустить объект","Skip object"));
            pick.Items.AddRange(m.Options);
        }
        body.Controls.Add(table,0,1);
        var ok=Ui.ActionButton(T("Продолжить","Continue"));var cancel=Ui.Cancel();cancel.Text=T("Отмена","Cancel");
        ok.Click+=(_,_)=>{
            table.EndEdit();
            var cells=table.Rows.Cast<DataGridViewRow>().Select(r=>(DataGridViewComboBoxCell)r.Cells[3]).ToArray();
            if(cells.Any(c=>c.Value==null)){LocalizedDialog.Show(this,T("Выберите контур или пропуск в каждой строке.","Choose a contour or select Skip object in each row."),Text,english);return;}
            Assignments=cells.Select(c=>c.Items.IndexOf(c.Value)-1).ToArray();
            DialogResult=DialogResult.OK;
        };
        var actions=Ui.Flow(ok,cancel);actions.FlowDirection=FlowDirection.RightToLeft;
        body.Controls.Add(actions,0,2);CancelButton=cancel;
    }
}

internal sealed class LayoutForm : Form
{
    private static readonly int[] RollWidths=[1050,1270,1360,1520];
    private readonly CheckBox[] rolls=RollWidths.Select(_=>Ui.IconToggle()).ToArray();
    private readonly NumericUpDown[] sizes=RollWidths.Select(v=>Number(v,1,5000)).ToArray();
    private readonly NumericUpDown margin=Number(50,0,5000),minHeight=Number(300,1,2000,10),maxHeight=Number(350,1,2000,10),
        gap=Number(0,-5000,100,decimalPlaces:2),groupGap=Number(12,12,2000);
    private readonly TextBox extraRoll=new(){Width=74,TextAlign=HorizontalAlignment.Right};
    private readonly CheckBox useExtraRoll=Ui.IconToggle();
    private readonly CheckBox maxFill=new(){Checked=true,AutoSize=true,Margin=new Padding(12,6,0,0)};
    private readonly CheckBox rotation=new(){Text="Всем разрешить 90°",AutoSize=true,Margin=new Padding(12,6,0,0)};
    private readonly ComboBox mode=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=255};
    private readonly DataGridView grid=Ui.Table();
    private readonly ComboBox destination=new(){DropDownStyle=ComboBoxStyle.DropDownList};
    private readonly CheckBox fillFirst=new(){AutoSize=true,BackColor=Ui.Ink,ForeColor=Color.White};
    private readonly ToolTip hints=new(){ShowAlways=true};
    private readonly Dictionary<string,RowState> history=new();
    private readonly Label error=Ui.Caption("");
    private readonly Artwork[] arts;
    internal static string PrefPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OpenBot","StickerSettings.json");
    private readonly string documentKey;
    private readonly List<Action> translate = [];
    private bool english;
    private string T(string russian, string englishText) => english ? englishText : russian;

    private void Bind(Action update)
    {
        translate.Add(update);
        update();
    }

    internal static string DebugPath => Path.ChangeExtension(PrefPath, ".debug");
    internal static string LanguagePath => Path.ChangeExtension(PrefPath, ".language");
    internal static bool ReadSavedEnglish()
    {
        try { return File.Exists(LanguagePath) && File.ReadAllText(LanguagePath).Trim()=="en"; }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private sealed record WindowSize(int Width,int Height,int Dpi,bool Maximized);
    private static string WindowPath => Path.ChangeExtension(PrefPath,".window.json");

    private void RestoreWindowSize()
    {
        try
        {
            if(!File.Exists(WindowPath) || JsonSerializer.Deserialize<WindowSize>(File.ReadAllText(WindowPath))
                is not {Width:>0,Height:>0,Dpi:>0} saved)return;
            var area=Screen.FromControl(this).WorkingArea;
            int ScaleDimension(int pixels,int limit)=>(int)Math.Min(limit,Math.Round(pixels*(double)DeviceDpi/saved.Dpi));
            Size=new Size(ScaleDimension(saved.Width,area.Width),ScaleDimension(saved.Height,area.Height));
            if(saved.Maximized)WindowState=FormWindowState.Maximized;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException)
        { System.Diagnostics.Trace.WriteLine(ex.Message); }
    }

    private void SaveWindowSize()
    {
        var size=WindowState==FormWindowState.Normal ? Size : RestoreBounds.Size;
        if(size.Width<=0 || size.Height<=0)return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(WindowPath)!);
            File.WriteAllText(WindowPath,JsonSerializer.Serialize(new WindowSize(size.Width,size.Height,
                DeviceDpi,WindowState==FormWindowState.Maximized)));
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        { System.Diagnostics.Trace.WriteLine(ex.Message); }
    }

    private string ArtTitle(Artwork art) => art.DisplayTitle(english);

    private record RowState(int? Count,bool Rotate,bool Enabled,int? SourceCount=null,string? Document=null);
    private record Prefs(decimal[] Sizes,bool[] Selected,string Extra,Settings Last,
        Dictionary<string,RowState>? Rows=null,bool? UseExtraRoll=null);
    public Settings? Settings {get;private set;}
    public Order[] Orders {get;private set;}=[];
    public bool SelectionChanged {get;private set;}
    public event Action? ContourSettingsRequested;

    public LayoutForm(string document,Artwork[] source,string notice,Action<Artwork>? highlight)
    {
        arts=source;
        english=ReadSavedEnglish();

        documentKey=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(document)));
        Disposed+=(_,_)=>hints.Dispose();
        var body=Ui.Shell(this,"Разложить наклейки",1100,Math.Clamp(507+arts.Length*61,707,886));
        Load+=(_,_)=>RestoreWindowSize();
        FormClosing+=(_,e)=>{if(!e.Cancel)SaveWindowSize();};
        var head=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,Margin=new Padding(0)};
        var title = Ui.Caption("", true);
        var language = new ComboBox { Name="layoutLanguage", DropDownStyle=ComboBoxStyle.DropDownList, Width=128 };
        language.Items.AddRange(["Русский", "English"]);
        language.SelectedIndex = english ? 1 : 0;
        var sourceNotice = notice.Replace("Активная страница", "Active page")
            .Replace("Выделенные объекты", "Selected objects")
            .Replace("вне раскладки объектов ", "objects excluded ");
        Bind(() => {
            Text = T("Разложить наклейки", "Lay Out Stickers");
            title.Text = $"{Path.GetFileName(document)}    ·    {T(notice,sourceNotice)}    ·    {T($"Видов {arts.Length}",$"Designs: {arts.Length}")}";
        });
        var cutSettings=new Button { AutoSize=true,ForeColor=Ui.Blue };
        Ui.AddIcon(cutSettings,Ui.Glyph.Sliders);
        cutSettings.Click+=(_,_)=>ContourSettingsRequested?.Invoke();
        Bind(() => {
            cutSettings.Text=T("Цвета контуров резки","Cut contour colors");
            hints.SetToolTip(cutSettings,T("Настройте имена цветов абрисов резки.",
                "Set the outline color names used for cutting."));
        });
        var debug=new CheckBox { Name="debugLog",Text="Debug",AutoSize=true,
            Checked=File.Exists(DebugPath),Margin=new Padding(8,6,6,0) };
        Bind(()=>hints.SetToolTip(debug,T(
            "Подробный журнал операций и объектов. Для записи распознавания включите до следующего запуска.",
            "Log detailed operations and object IDs. Enable before the next run to trace recognition.")));
        debug.CheckedChanged+=(_,_)=>{
            try
            {
                if(debug.Checked)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(DebugPath)!);
                    File.WriteAllText(DebugPath,"1");
                }
                else File.Delete(DebugPath);
                ProgressFeed.DebugEnabled=debug.Checked;
                error.Text="";
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
            {
                debug.Checked=File.Exists(DebugPath);
                error.Text=T("Не удалось сохранить режим Debug.","Could not save Debug mode.");
            }
        };
        head.Controls.Add(Ui.Flow(language,cutSettings,debug,title));
        var fields=new TableLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,ColumnCount=6,RowCount=4,Margin=new Padding(0,5,0,7)};
        for(int i=0;i<6;i++)fields.ColumnStyles.Add(new(SizeType.Percent,100f/6));
        TableLayoutPanel ValueSlot(Control icon,Control value)
        {
            var slot=new TableLayoutPanel
            {
                ColumnCount=2,RowCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Anchor=AnchorStyles.Left
            };
            slot.ColumnStyles.Add(new(SizeType.AutoSize));
            slot.ColumnStyles.Add(new(SizeType.Absolute,value.Width));
            icon.Anchor=AnchorStyles.Left;
            icon.Margin=new Padding(0,0,4,0);
            value.Anchor=AnchorStyles.Left|AnchorStyles.Right;
            value.Margin=Padding.Empty;
            slot.Controls.Add(icon,0,0);
            slot.Controls.Add(value,1,0);
            return slot;
        }
        void Field(int col,int row,string caption,string englishCaption,Control input,string hint,string englishHint,int span=1)
        {
            var label=Ui.Caption("",true);
            Bind(() => {
                label.Text=T(caption,englishCaption);
                string text=T(hint,englishHint);
                hints.SetToolTip(label,text);
                hints.SetToolTip(input,text);
                foreach(Control child in input.Controls)hints.SetToolTip(child,text);
            });
            label.Margin=new Padding(5,6,2,2);
            fields.Controls.Add(label,col,row);
            fields.SetColumnSpan(label,span);
            input.Margin=new Padding(5,2,4,6);
            fields.Controls.Add(input,col,row+1);
            fields.SetColumnSpan(input,span);
        }
        for(int i=0;i<4;i++)
        {
            int rollNumber=i+1;
            var roll=rolls[i];
            var width=sizes[i];
            Ui.AddIcon(roll,Ui.Glyph.Roll);
            Field(i,0,$"Ширина рулона {rollNumber}, мм",$"Roll {rollNumber} width, mm",ValueSlot(roll,width),
                "Нажмите на значок рулона, чтобы включить или выключить эту ширину.",
                "Click the roll icon to include or exclude this width.");
            Bind(()=>{
                roll.AccessibleName=T($"Использовать рулон {rollNumber}",$"Use roll {rollNumber}");
                width.AccessibleName=T($"Ширина рулона {rollNumber}, мм",$"Roll {rollNumber} width, mm");
            });
        }
        useExtraRoll.Name="useExtraRoll";
        Ui.AddIcon(useExtraRoll,Ui.Glyph.Roll);
        Field(4,0,"Своя ширина, мм","Custom width, mm",ValueSlot(useExtraRoll,extraRoll),
            "Дополнительная ширина рулона.","Additional roll width.");
        void UpdateExtraRoll()
        {
            extraRoll.Enabled=useExtraRoll.Checked;
            useExtraRoll.AccessibleName=T("Использовать свою ширину","Use custom width");
            hints.SetToolTip(useExtraRoll,useExtraRoll.Checked
                ? T("Выключить свою ширину","Turn off custom width")
                : T("Включить свою ширину","Turn on custom width"));
        }
        Bind(UpdateExtraRoll);
        useExtraRoll.CheckedChanged+=(_,_)=>UpdateExtraRoll();
        Field(5,0,"Поля всего, мм","Total margins, mm",ValueSlot(Ui.FieldIcon(Ui.Glyph.Margins),margin),
            "Сумма полей по двум краям рулона.","Combined margins on both edges of the roll.");
        Field(0,2,"Высота блока от, мм","Min. block height, mm",ValueSlot(Ui.FieldIcon(Ui.Glyph.MinHeight),minHeight),
            "Нижняя граница высоты блока.","Minimum allowed block height.");
        Field(1,2,"Высота блока до, мм","Max. block height, mm",ValueSlot(Ui.FieldIcon(Ui.Glyph.MaxHeight),maxHeight),
            "Верхняя граница высоты блока.","Maximum allowed block height.");
        Field(2,2,"Зазор, мм","Gap, mm",ValueSlot(Ui.FieldIcon(Ui.Glyph.Gap),gap),
            "При максимальном заполнении зазор может меняться на ±25% для экономии материала. Ноль и перекрытие всегда фиксированы.","Maximum fill can adjust spacing by ±25% to save material. Zero and negative gaps remain fixed.");
        Field(3,2,"Между видами, мм","Design spacing, mm",ValueSlot(Ui.FieldIcon(Ui.Glyph.DesignSpacing),groupGap),
            "Расстояние между разными видами на общей странице.","Distance between different designs on a shared page.");
        void TranslateChoices(ComboBox box, string[] options)
        {
            int selected = Math.Max(0,box.SelectedIndex);
            box.Items.Clear();
            box.Items.AddRange(options);
            box.SelectedIndex = selected;
        }
        Bind(() => TranslateChoices(destination,english
            ? ["On new pages","On the current page"]
            : ["На новых страницах","На текущей странице"]));
        destination.Anchor=AnchorStyles.Left|AnchorStyles.Right;
        Field(4,2,"Размещение","Place results",destination,
            "Создайте новые страницы или добавьте раскладку под образцами текущей страницы.",
            "Create new pages or place the layout below the samples on the current page.",2);
        head.ColumnStyles.Add(new(SizeType.Percent,100));
        head.Controls.Add(fields);
        Bind(() => TranslateChoices(mode,english
            ? ["Small runs and remainders","Each design separately","MaxBlock"]
            : ["Малые тиражи и остатки","Каждый вид отдельно","MaxBlock"]));
        void ModeHint()
        {
            groupGap.Enabled=mode.SelectedIndex==0;
            hints.SetToolTip(mode,mode.SelectedIndex switch
            {
                2=>T("Полный блок на вид. Тираж необязателен.","One full block per design. Quantity is optional."),
                1=>T("Каждый вид на отдельных страницах.","Place each design on separate pages."),
                _=>T("Остатки разных видов могут делить страницу.","Remainders of different designs can share a page.")
            });
        }
        mode.SelectedIndexChanged+=(_,_)=>ModeHint();
        var modeLabel = Ui.Caption("",true);
        rotation.Font=new Font("Segoe UI",9.5f,FontStyle.Bold);
        Bind(() => {
            modeLabel.Text = T("Режим","Mode");
            rotation.Text = T("Всем разрешить 90°","Allow 90° for all");
            extraRoll.PlaceholderText = T("Не задана","Optional");
            hints.SetToolTip(rotation,T("Разрешает поворот наклеек на 90° для всех видов.","Allows 90° rotation for all designs."));
            hints.SetToolTip(language,T("Язык окна раскладки.","Layout window language."));
            ModeHint();
        });
        maxFill.Font=rotation.Font;
        Bind(()=>{
            maxFill.Text=T("Максимальное заполнение","Maximum fill");
            hints.SetToolTip(maxFill,T("Заполнить свободное место и подобрать зазор в пределах ±25% для экономии материала. Например, от 3 до 5 мм при заданных 4 мм. Без галочки зазор точный, перепечатка минимальна. MaxBlock всегда печатает полный блок.",
                "Fill unused space and adjust gaps by up to ±25% to save material. For example, 4 mm allows 3 to 5 mm. Clear to keep exact spacing and minimize overruns. MaxBlock always prints full blocks."));
        });
        var options=Ui.Flow(modeLabel,mode,rotation,maxFill);
        options.WrapContents=true;
        head.Controls.Add(options);
        body.Controls.Add(head,0,0);
        error.ForeColor=Color.Firebrick;error.MaximumSize=new Size(850,0);
        Prefs? prefs=null;
        try
        {
            if(File.Exists(PrefPath) && JsonSerializer.Deserialize<Prefs>(File.ReadAllText(PrefPath)) is
                {Sizes.Length:4,Selected.Length:4,Last:{} last} pref)
            {
                for(int i=0;i<4;i++){sizes[i].Value=decimal.Round(pref.Sizes[i]);rolls[i].Checked=pref.Selected[i];}
                extraRoll.Text=pref.Extra;
                useExtraRoll.Checked=pref.UseExtraRoll ?? !string.IsNullOrWhiteSpace(pref.Extra);
                minHeight.Value=decimal.Round(last.MinHeight);maxHeight.Value=decimal.Round(last.MaxHeight);gap.Value=last.Gap;
                margin.Value=decimal.Round(last.Margin);rotation.Checked=last.Rotate;
                maxFill.Checked=last.MaxFill;
                groupGap.Value=Math.Max(12,decimal.Round(last.GroupGap));
                mode.SelectedIndex=Math.Clamp(last.Mode,0,2);
                destination.SelectedIndex=last.CurrentPage?1:0;
                if(pref.Rows!=null)foreach(var pair in pref.Rows)history[pair.Key]=pair.Value;
                prefs=pref;
            }
        }
        catch(Exception ex) when(ex is IOException or JsonException or ArgumentOutOfRangeException or UnauthorizedAccessException)
        { error.Text=T("Не удалось прочитать все настройки. Проверьте значения.","Some settings could not be loaded. Check the values."); }
        ModeHint();
        grid.Columns.Add(new DataGridViewCheckBoxColumn{Name="use",HeaderText="Использовать",FillWeight=125});
        grid.Columns.Add(Ui.IconColumn());
        grid.Columns.Add(new DataGridViewTextBoxColumn{Name="name",HeaderText="Вид",ReadOnly=true,FillWeight=145});
        grid.Columns.Add(new DataGridViewTextBoxColumn{Name="size",HeaderText="Габариты, мм",ReadOnly=true,FillWeight=155});
        grid.Columns.Add(new DataGridViewTextBoxColumn{CellTemplate=new QuantityCell(),Name="qty",HeaderText="Тираж, шт.",FillWeight=145});
        grid.Columns.Add(new DataGridViewCheckBoxColumn{Name="rotate",HeaderText="90°",FillWeight=46});
        grid.Columns.Add(new DataGridViewTextBoxColumn{Name="status",HeaderText="Распознавание",ReadOnly=true,FillWeight=200});
        Bind(() => {
            grid.Columns["use"]!.HeaderText=T("Использовать","Use");
            grid.Columns["icon"]!.HeaderText=T("Образец","Sample");
            grid.Columns["name"]!.HeaderText=T("Вид","Design");
            grid.Columns["size"]!.HeaderText=T("Габариты, мм","Size, mm");
            grid.Columns["qty"]!.HeaderText=T("Тираж, шт.","Quantity");
            grid.Columns["status"]!.HeaderText=T("Распознавание","Recognition");
            grid.Columns["use"]!.ToolTipText=T("Включить наклейки этого вида в раскладку.","Include this design in the layout.");
            grid.Columns["icon"]!.ToolTipText=T("Нажмите на строку, чтобы выделить и приблизить исходник в CorelDRAW.","Click a row to select and zoom to the source in CorelDRAW.");
            grid.Columns["rotate"]!.ToolTipText=T("Разрешить поворот этого вида на 90°.","Allow 90° rotation for this design.");
            grid.Columns["qty"]!.ToolTipText=T("Минимальный тираж каждого вида.","Minimum quantity for each design.");
            fillFirst.AccessibleName=T("Тираж как в первой строке","Use the quantity from the first row");
            hints.SetToolTip(fillFirst,fillFirst.AccessibleName);
        });
        foreach(DataGridViewColumn col in grid.Columns)col.SortMode=DataGridViewColumnSortMode.NotSortable;
        grid.Columns["status"]!.DefaultCellStyle.WrapMode=DataGridViewTriState.True;
        foreach(var art in arts)
        {
            RowState? previous=null;
            if(art.Key!="")prefs?.Rows?.TryGetValue(art.Key,out previous);
            bool same=previous?.Document==documentKey && previous.SourceCount==art.Quantity;
            int? qty=art.UnclearQuantity?null:same?previous!.Count:art.Quantity??previous?.Count;
            if(!art.UnclearQuantity && qty==null && arts.Length==1 && prefs?.Last.Quantity>0)qty=prefs.Last.Quantity;
            var row=grid.Rows[grid.Rows.Add(art.Warning==null && (previous?.Enabled??true),art.Picture!,
                art.Title,$"{art.Width:0} × {art.Height:0}",qty?.ToString()??"",previous?.Rotate??rotation.Checked,"")];
            row.Tag=art;
            Bind(() => {
                string state=art.Warning==null ? T(art.Status,art.Status switch
                {
                    "Без контура"=>"No cut contour",
                    "По слоям"=>"Matched by layers",
                    "Группа"=>"Grouped",
                    "По контуру"=>"Matched by contour",
                    _=>art.Status
                }) : T(art.Warning,art.Warning switch
                {
                    "Нулевой размер"=>"Zero size",
                    "Заблокировано"=>"Locked",
                    _=>art.Warning
                });
                if(art.Instances>1)state+=T($" · образцов {art.Instances}",$" · {art.Instances} samples");
                if(art.Picture==null && art.Warning==null)state+=T(" · без миниатюры"," · no thumbnail");
                if(art.UnclearQuantity)state+=T(" · уточните тираж"," · check quantity");
                else if(art.Quantity!=qty && qty!=null)state+=T(" · из памяти"," · from saved settings");
                row.Cells["name"].Value=ArtTitle(art);
                row.Cells["status"].Value=state;
                row.Cells["size"].ToolTipText=$"{art.Width:0.####} × {art.Height:0.####} {T("мм","mm")}";
                row.Cells["qty"].ToolTipText=art.Instances>1
                    ? T("Укажите общий тираж для всех одинаковых образцов.","Enter the total quantity for all identical samples.")
                    : T("Минимальный тираж этого вида","Minimum quantity for this design");
            });
            row.Cells["qty"].Style.BackColor=qty==null?Color.LemonChiffon:Color.FromArgb(232,246,251);
            if(art.Warning!=null){row.ReadOnly=true;row.DefaultCellStyle.ForeColor=Color.Firebrick;}
        }
        grid.EditingControlShowing+=(_,e)=>{
            if(e.Control is QuantityEditor editor)editor.ClipboardShortcut=HandleClipboard;
        };
        grid.CurrentCellDirtyStateChanged+=(_,_)=>{if(grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewCheckBoxCell)grid.CommitEdit(DataGridViewDataErrorContexts.Commit);};
        grid.CellMouseClick+=(_,e)=>{
            if(e.Button!=MouseButtons.Left || e.RowIndex<0 || highlight==null ||
                grid.Rows[e.RowIndex].Tag is not Artwork art)return;
            try {SelectionChanged=true;highlight(art);error.Text="";}
            catch(Exception exc){error.Text=Ui.ErrorMessage(exc,"Could not show the source in CorelDRAW.");}
        };
        bool syncing=false;
        void SyncRotate()
        {
            if(syncing)return;
            var flags=grid.Rows.Cast<DataGridViewRow>().Where(r=>!r.ReadOnly && r.Cells["use"].Value is true)
                .Select(r=>r.Cells["rotate"].Value is true).Distinct().ToArray();
            if(flags.Length>0)rotation.CheckState=flags.Length>1 ? CheckState.Indeterminate :
                flags[0] ? CheckState.Checked : CheckState.Unchecked;
        }
        grid.CellValueChanged+=(_,e)=>{if(e.ColumnIndex is 0 or 5)SyncRotate();};
        rotation.Click+=(_,_)=>{
            syncing=true;
            foreach(DataGridViewRow row in grid.Rows)if(!row.ReadOnly)row.Cells["rotate"].Value=rotation.Checked;
            syncing=false;
        };
        SyncRotate();
        fillFirst.Enabled=grid.Rows.Count>1 && !grid.Rows[0].ReadOnly;
        void SyncCount()
        {
            if(!fillFirst.Checked)return;
            var first=grid.Rows[0].Cells["qty"].Value;
            if(!int.TryParse(first?.ToString(),out var count)||count<=0)return;
            foreach(DataGridViewRow row in grid.Rows)
                if(row.Index>0 && !row.ReadOnly && row.Cells["use"].Value is true)row.Cells["qty"].Value=first;
        }
        fillFirst.CheckedChanged+=(_,_)=>{grid.EndEdit();SyncCount();};
        grid.CellValueChanged+=(_,e)=>{
            if(e.RowIndex<0)return;
            if(e.ColumnIndex==4)
            {
                var cell=grid.Rows[e.RowIndex].Cells["qty"];
                cell.Style.BackColor=int.TryParse(cell.Value?.ToString(),out var n)&&n>0?Color.FromArgb(232,246,251):Color.LemonChiffon;
                if(e.RowIndex==0)SyncCount();
            }
            if(e.ColumnIndex==0)SyncCount();
        };
        grid.CellBeginEdit+=(_,e)=>{if(e.ColumnIndex==4 && e.RowIndex>0 && fillFirst.Checked)fillFirst.Checked=false;};
        if(fillFirst.Enabled && prefs?.Last.FillFirst==true && arts.All(a=>!a.UnclearQuantity && (a.Quantity==null || (history.TryGetValue(a.Key,out var lastRow) && lastRow.Document==documentKey && lastRow.SourceCount==a.Quantity))))
            fillFirst.Checked=true;
        grid.Controls.Add(fillFirst);
        var quantityColumn=grid.Columns["qty"]!;
        void PositionFillFirst()
        {
            var header=grid.GetCellDisplayRectangle(quantityColumn.Index,-1,false);
            var buttonSize=fillFirst.GetPreferredSize(Size.Empty);
            int inset=grid.LogicalToDeviceUnits(7);
            int padding=buttonSize.Width+inset*2;
            if(quantityColumn.HeaderCell.Style.Padding.Right!=padding)
                quantityColumn.HeaderCell.Style.Padding=new Padding(0,0,padding,0);
            fillFirst.Visible=header.Width>padding && header.Right<=grid.ClientSize.Width;
            fillFirst.SetBounds(header.Right-buttonSize.Width-inset,
                header.Y+(header.Height-buttonSize.Height)/2,buttonSize.Width,buttonSize.Height);
            fillFirst.BringToFront();
        }
        grid.Layout+=(_,_)=>PositionFillFirst();
        grid.ColumnWidthChanged+=(_,_)=>PositionFillFirst();
        grid.Scroll+=(_,_)=>PositionFillFirst();
        body.Controls.Add(grid,0,1);
        var foot=new TableLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,ColumnCount=1};
        foot.Controls.Add(error);
        var run=Ui.ActionButton("Разложить");var cancel=Ui.Cancel();
        Ui.AddIcon(run,Ui.Glyph.Layout);
        Ui.AddIcon(cancel,Ui.Glyph.Close);
        run.Click+=(_,_)=>ReadSettings();
        var resultHint=Ui.Caption("");
        Bind(() => {
            run.Text=T("Разложить","Lay Out");
            cancel.Text=T("Отмена","Cancel");
            resultHint.Text=T("Результат останется в открытом документе.","The results stay in the open document.");
        });
        language.SelectedIndexChanged+=(_,_)=>{
            grid.EndEdit();
            english=language.SelectedIndex==1;
            Ui.SessionEnglish=english;
            error.Text="";
            foreach(var update in translate)update();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LanguagePath)!);
                File.WriteAllText(LanguagePath,english?"en":"ru");
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
            {error.Text=T("Язык не сохранён.","The language preference could not be saved.");}
        };
        var actions=Ui.Flow(run,cancel,resultHint);
        actions.FlowDirection=FlowDirection.RightToLeft;
        foot.Controls.Add(actions);body.Controls.Add(foot,0,2);
        CancelButton=cancel;AcceptButton=run;
    }

    private void ReadSettings()
    {
        grid.EndEdit();
        foreach(var field in sizes.Concat([minHeight,maxHeight,margin,groupGap,gap]))
            field.Value=decimal.Round(field.Value,field.DecimalPlaces,MidpointRounding.AwayFromZero);
        var widths=sizes.Where((_,i)=>rolls[i].Checked).Select(n=>n.Value).ToList();
        if(useExtraRoll.Checked)
        {
            if(!decimal.TryParse(extraRoll.Text.Trim().Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var w)
                || w<1 || w>5000)
            {
                error.Text=T("Своя ширина должна быть от 1 до 5000 мм.","Custom width must be between 1 and 5000 mm.");
                extraRoll.Focus();
                return;
            }
            w=decimal.Round(w,MidpointRounding.AwayFromZero);extraRoll.Text=w.ToString("0");widths.Add(w);
        }
        if(widths.Count==0 || minHeight.Value>maxHeight.Value || widths.Any(w=>w<=margin.Value))
        {error.Text=T("Выберите рулоны и проверьте высоту. Суммарные поля должны быть меньше ширины рулона.","Select rolls and check the heights. Total margins must be smaller than the roll width.");return;}
        var orders=new List<Order>();
        var memory=history;
        foreach(DataGridViewRow row in grid.Rows)
        {
            var art=(Artwork)row.Tag!;
            if(art.Warning!=null)continue;
            bool enabled=row.Cells["use"].Value is true,rotate=row.Cells["rotate"].Value is true;
            var input=row.Cells["qty"].Value?.ToString()?.Trim()??"";
            int? qty=int.TryParse(input,out var count)&&count>0?count:null;
            if(art.Key!="")memory[art.Key]=new(qty,rotate,enabled,art.Quantity,documentKey);
            if(!enabled)continue;
            if(qty==null && (mode.SelectedIndex!=2 || input.Length!=0))
            {
                error.Text=$"{ArtTitle(art)}. {T("Укажите положительный целый тираж.","Enter a positive whole number for the quantity.")}";
                grid.CurrentCell=row.Cells["qty"];grid.BeginEdit(true);return;
            }
            if(gap.Value<=-(decimal)Math.Min(art.Width,art.Height))
            {error.Text=$"{ArtTitle(art)}. {T("Перекрытие должно быть меньше короткой стороны наклейки.","Overlap must be smaller than the shorter side of the sticker.")}";return;}
            orders.Add(new(art,qty,rotate));
        }
        if(orders.Count==0){error.Text=T("Выберите хотя бы один вид для раскладки.","Select at least one design.");return;}
        Orders=orders.ToArray();
        Settings=new Settings(widths.Distinct().Order().ToArray(),minHeight.Value,maxHeight.Value,gap.Value,
            rotation.CheckState==CheckState.Checked,arts.Length==1 ? orders[0].Quantity??0 : 0,margin.Value,mode.SelectedIndex,groupGap.Value,destination.SelectedIndex==1,fillFirst.Checked,maxFill.Checked,english);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PrefPath)!);
            var prefs=new Prefs(sizes.Select(v=>v.Value).ToArray(),rolls.Select(r=>r.Checked).ToArray(),
                extraRoll.Text,Settings,memory.TakeLast(500).ToDictionary(),useExtraRoll.Checked);
            var tmp=PrefPath+Guid.NewGuid().ToString("N");
            File.WriteAllText(tmp,JsonSerializer.Serialize(prefs));
            File.Move(tmp,PrefPath,true);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {LocalizedDialog.Show(this,T("Настройки не сохранены. Раскладка продолжится.","Settings could not be saved. Layout will continue."),Text,english);}
        DialogResult=DialogResult.OK;
    }
    private bool PasteCounts(string raw,int start)
    {
        var values=raw.Trim().Split(['\r','\n','\t'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        if(values.Length==0 || start+values.Length>grid.Rows.Count ||
            values.Any(v=>!int.TryParse(v,out var n)||n<=0) ||
            Enumerable.Range(start,values.Length).Any(i=>grid.Rows[i].ReadOnly))
        {
            error.Text=T("Для вставки нужны положительные целые числа по одному на строку. Проверьте число строк.","Paste one positive whole number per line. Check the number of rows.");
            return false;
        }
        if(grid.IsCurrentCellInEditMode && !grid.CancelEdit())return false;
        if(values.Length>1 || start>0)fillFirst.Checked=false;
        for(int i=0;i<values.Length;i++)grid.Rows[start+i].Cells["qty"].Value=values[i];
        error.Text="";
        return true;
    }

    private sealed class QuantityCell : DataGridViewTextBoxCell
    {
        public override Type EditType => typeof(QuantityEditor);
    }

    private sealed class QuantityEditor : DataGridViewTextBoxEditingControl
    {
        internal Func<Keys,bool>? ClipboardShortcut;

        protected override bool ProcessCmdKey(ref Message msg,Keys keyData) =>
            ClipboardShortcut?.Invoke(keyData)==true || base.ProcessCmdKey(ref msg,keyData);
    }

    protected override bool ProcessCmdKey(ref Message msg,Keys keyData) =>
        HandleClipboard(keyData) || base.ProcessCmdKey(ref msg,keyData);

    private bool HandleClipboard(Keys keyData)
    {
        if(grid.ContainsFocus && grid.CurrentCell is {ColumnIndex:4,RowIndex:>=0} cell &&
           (keyData==(Keys.Control|Keys.C)||keyData==(Keys.Control|Keys.V)))
        {
            try
            {
                if(keyData==(Keys.Control|Keys.C))
                {
                    string value=cell.EditedFormattedValue?.ToString()??"";
                    if(value.Length>0)Clipboard.SetText(value);
                }
                else if(!cell.ReadOnly)PasteCounts(Clipboard.GetText(),cell.RowIndex);
            }
            catch(System.Runtime.InteropServices.ExternalException){error.Text=T("Буфер обмена занят. Повторите вставку.","The clipboard is busy. Try pasting again.");}
            return true;
        }
        return false;
    }

    private sealed class CompactNumber : NumericUpDown
    {
        protected override void UpdateEditText()
        {
            base.UpdateEditText();
            if(!UserEdit && DecimalPlaces>0){
                string text=Value.ToString("0.##",CultureInfo.CurrentCulture);
                if(Text!=text){ChangingText=true;Text=text;}
            }
        }
    }
    private static NumericUpDown Number(int value,int min,int max,decimal step=1,int decimalPlaces=0)=>new CompactNumber()
        {Minimum=min,Maximum=max,Increment=step,Width=decimalPlaces>0?78:74,TextAlign=HorizontalAlignment.Right,
            DecimalPlaces=decimalPlaces,Value=value};
}
