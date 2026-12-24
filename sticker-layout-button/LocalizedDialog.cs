using System;
using System.Drawing;
using System.Windows.Forms;

// Shared by the application and the .NET Framework installer.
internal static class LocalizedDialog
{
    internal static DialogResult Show(IWin32Window owner,string message,string title,bool english,
        MessageBoxButtons choices=MessageBoxButtons.OK)
    {
        using (var form=new Form())
        {
            form.Text=title;
            form.StartPosition=owner==null?FormStartPosition.CenterScreen:FormStartPosition.CenterParent;
            form.FormBorderStyle=FormBorderStyle.FixedDialog;
            form.MaximizeBox=false;
            form.MinimizeBox=false;
            form.ShowInTaskbar=false;
            form.Font=new Font("Segoe UI",10);
            form.AutoScaleMode=AutoScaleMode.Font;
            form.Padding=new Padding(16);
            form.ClientSize=new Size(525,Math.Max(155,Math.Min(420,106+message.Length/4)));
            var body=new TextBox {
                Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,
                Text=message.Replace("\r\n","\n").Replace("\n",Environment.NewLine),
                BorderStyle=BorderStyle.None,BackColor=SystemColors.Control,TabStop=false
            };
            var actions=new FlowLayoutPanel {
                Dock=DockStyle.Bottom,Height=44,FlowDirection=FlowDirection.RightToLeft,WrapContents=false
            };
            bool yesNo=choices==MessageBoxButtons.YesNo;
            bool confirm=yesNo||choices==MessageBoxButtons.OKCancel;
            var accept=new Button {
                Text=yesNo?(english?"Yes":"Да"):"OK",
                DialogResult=yesNo?DialogResult.Yes:DialogResult.OK,AutoSize=true,MinimumSize=new Size(86,32)
            };
            if(confirm)
            {
                var cancel=new Button {
                    Text=yesNo?(english?"No":"Нет"):(english?"Cancel":"Отмена"),
                    DialogResult=yesNo?DialogResult.No:DialogResult.Cancel,AutoSize=true,MinimumSize=new Size(86,32)
                };
                actions.Controls.Add(cancel);
                form.CancelButton=cancel;
                form.AcceptButton=cancel;
            }
            else
            {
                form.AcceptButton=accept;
                form.CancelButton=accept;
            }
            actions.Controls.Add(accept);
            form.Controls.Add(body);
            form.Controls.Add(actions);
            form.Shown+=delegate {
                body.Select(0,0);
                body.ScrollToCaret();
                ((Control)form.AcceptButton).Focus();
            };
            return owner==null?form.ShowDialog():form.ShowDialog(owner);
        }
    }
}
