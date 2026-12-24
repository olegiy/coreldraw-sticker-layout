namespace StickerLayout;

internal static class ContourSettings
{
    internal const string Default = "CutContour, FlexCut";
    private static string SettingsPath => Path.ChangeExtension(LayoutForm.PrefPath, ".contours");

    internal static HashSet<string> Parse(string text) => new(
        text.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries),
        StringComparer.OrdinalIgnoreCase);

    internal static HashSet<string> Load()
    {
        try { return Parse(File.Exists(SettingsPath) ? File.ReadAllText(SettingsPath) : Default); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Parse(Default); }
    }

    internal static bool Edit(IWin32Window owner, Func<string[]> selectedColors)
    {
        bool english = Ui.English;
        string T(string ru,string en) => english ? en : ru;
        using var dialog = new Form
        {
            Text=T("Цвета контуров резки","Cut contour colors"),
            ClientSize=new Size(650,175), AutoScaleMode=AutoScaleMode.Font, Font=new Font("Segoe UI",10),
            StartPosition=FormStartPosition.CenterParent, FormBorderStyle=FormBorderStyle.FixedDialog,
            MaximizeBox=false, MinimizeBox=false, ShowInTaskbar=false, Padding=new Padding(12)
        };
        var body=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=4 };
        body.Controls.Add(Ui.Caption(T("Имена цветов абрисов через запятую","Outline color names separated by commas"),true));
        var input=new TextBox { Dock=DockStyle.Top, Text=string.Join(", ",Drawing.ContourColors) };
        body.Controls.Add(input);
        var note=Ui.Caption(T("Сначала выделите нужный контур в CorelDRAW, чтобы взять цвет из выделения.",
            "Select the contour in CorelDRAW first to pick its color."));
        body.Controls.Add(note);
        var pick=new Button { Text=T("Взять из выделенного контура","Pick from selected contour"), AutoSize=true };
        var save=Ui.ActionButton(T("Применить","Apply"));
        var cancel=Ui.Cancel();
        cancel.Text=T("Отмена","Cancel");
        body.Controls.Add(Ui.Flow(pick,save,cancel));
        dialog.Controls.Add(body);
        dialog.AcceptButton=save;
        dialog.CancelButton=cancel;

        pick.Click+=(_,_)=>{
            try
            {
                var names=selectedColors();
                if(names.Length==0)
                {
                    note.Text=T("В выделении нет абриса с плашечным цветом.","No spot-color outline is selected.");
                    return;
                }
                var colors=Parse(input.Text);
                colors.UnionWith(names);
                input.Text=string.Join(", ",colors);
            }
            catch(Exception ex) when(ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
            { note.Text=Ui.ErrorMessage(ex,"Could not read the selected contour in CorelDRAW."); }
        };
        bool changed=false;
        save.Click+=(_,_)=>{
            var colors=Parse(input.Text);
            changed=!colors.SetEquals(Drawing.ContourColors);
            if(changed)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
                    var temporary=SettingsPath+"."+Guid.NewGuid().ToString("N");
                    File.WriteAllText(temporary,string.Join(", ",colors));
                    File.Move(temporary,SettingsPath,true);
                    Drawing.ContourColors=colors;
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
                {
                    note.Text=T("Не удалось сохранить список цветов.","Could not save the color list.");
                    return;
                }
            }
            dialog.DialogResult=DialogResult.OK;
        };
        return dialog.ShowDialog(owner)==DialogResult.OK && changed;
    }
}
