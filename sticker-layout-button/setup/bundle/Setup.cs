using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Diagnostics;
using System.Windows.Forms;
using System.Xml;
using System.Collections.Generic;
using Microsoft.Win32;

class Setup {
 const string Title="Разложить наклейки — CorelDRAW", Macro="OpenBotStickerLayout.gms",
 Command="OpenBotStickerLayout.StickerCommand.RunLayout", Icon="b665aa7b-f4ba-47b6-a383-e0aabc59bf11",
 Bar="c2b44f69-6dec-444e-a37e-5dbf7ff43dae", Button="6244d835-733a-45d7-8fa9-eeb96eaa8f15";
 static string Join(params string[] p){return Path.Combine(p);}
 static void Patch(string file,byte[] ico){
 using(var z=ZipFile.Open(file,ZipArchiveMode.Update)){
 var entry=z.GetEntry("content/workspace.xml");
 var doc=new XmlDocument{PreserveWhitespace=true,XmlResolver=null};
 using(var s=entry.Open()) doc.Load(XmlReader.Create(s,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null}));
 var bar=doc.SelectSingleNode("/uiConfig/commandBars/commandBarData[@guid='"+Bar+"']/toolbar");
 var items=doc.SelectSingleNode("/uiConfig/items");
 if(bar==null||items==null)throw new Exception("Не найдена стандартная панель в "+Path.GetFileName(file));
 var button=(XmlElement)items.SelectSingleNode("itemData[@guid='"+Button+"']") ??
 (XmlElement)items.SelectSingleNode("itemData[@dynamicCommand='"+Command+"']");
 if(button==null){button=doc.CreateElement("itemData");button.SetAttribute("guid",Button);items.AppendChild(button);}
 button.SetAttribute("dynamicCommand",Command);
 button.SetAttribute("dynamicCategory","2cc24a3e-fe24-4708-9a74-9c75406eebcd");
 button.SetAttribute("userCaption","Разложить наклейки");
 button.SetAttribute("userToolTip","Разложить наклейки");
 button.SetAttribute("icon","guid://"+Icon);
 string id=button.GetAttribute("guid");
 var link=(XmlElement)bar.SelectSingleNode("item[@guidRef='"+id+"']") ?? (XmlElement)bar.SelectSingleNode("item[@guidRef='"+Button+"']");
 if(link==null){link=doc.CreateElement("item");bar.AppendChild(link);}
 link.SetAttribute("guidRef",id);link.RemoveAttribute("excluded");
 using(var s=entry.Open()){s.SetLength(0);doc.Save(s);}
 string iconPath="content/icons/"+Icon+".ico";
 var icon=z.GetEntry(iconPath)??z.CreateEntry(iconPath);
 using(var s=icon.Open()){s.SetLength(0);s.Write(ico,0,ico.Length);}
 }}
 static void Closed(){if(Process.GetProcessesByName("CorelDRW").Length>0||Process.GetProcessesByName("StickerLayout").Length>0)throw new Exception("Сохраните работу и закройте CorelDRAW и окно раскладки. Затем снова запустите установщик.");}
 sealed class CorelTarget
 {
     internal int Version;
     internal string Draw;
     internal string Library;
     public override string ToString(){return "CorelDRAW "+(Version+1999)+(Version<27?" (экспериментально)":"");}
 }

 static CorelTarget FindCorel(int version)
 {
     using(var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64))
     using(var key=machine.OpenSubKey(@"SOFTWARE\Corel\CorelDRAW\"+version+".0"))
     using(var server=Registry.ClassesRoot.OpenSubKey(@"CorelDRAW.Application."+version+@"\CLSID"))
     {
         var programs=key==null?null:key.GetValue("ProgramsDir") as string;
         if(string.IsNullOrWhiteSpace(programs)||server==null||!File.Exists(Join(programs,"CorelDRW.exe")))return null;
         var interop=Join(programs,"Assemblies","Corel.Interop.VGCore.dll");
         if(!File.Exists(interop)||AssemblyName.GetAssemblyName(interop).Version.Major!=version)return null;
         return new CorelTarget {
             Version=version,Library=interop,
             Draw=Join(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Corel",
                 "CorelDRAW Graphics Suite "+(version+1999),"Draw")
         };
     }
 }

 static CorelTarget ChooseCorel(CorelTarget[] targets)
 {
     if(targets.Length==1)return targets[0];
     using(var form=new Form{Text=Title,StartPosition=FormStartPosition.CenterScreen,
         FormBorderStyle=FormBorderStyle.FixedDialog,ClientSize=new System.Drawing.Size(460,145),
         MinimizeBox=false,MaximizeBox=false})
     {
         var title=new Label{Text="В какой версии CorelDRAW установить кнопку?",Left=16,Top=16,Width=420};
         var versions=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Left=16,Top=46,Width=420};
         versions.Items.AddRange(targets);
         versions.SelectedIndex=0;
         var ok=new Button{Text="Продолжить",Left=212,Top=92,Width=108,DialogResult=DialogResult.OK};
         var cancel=new Button{Text="Отмена",Left=328,Top=92,Width=108,DialogResult=DialogResult.Cancel};
         form.Controls.AddRange(new Control[]{title,versions,ok,cancel});
         form.AcceptButton=ok;
         form.CancelButton=cancel;
         return form.ShowDialog()==DialogResult.OK?(CorelTarget)versions.SelectedItem:null;
     }
 }

 [STAThread] static int Main(string[] args){
 bool test=args.Length==2&&args[0]=="--check";
 Application.EnableVisualStyles();
 try{
 string root=test?Path.GetFullPath(args[1]):Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
 var targets=new[]{27,26,25}.Select(FindCorel).Where(t=>t!=null).ToArray();
 if(targets.Length==0)throw new Exception("Не найден установленный CorelDRAW 2024–2026 x64 с библиотекой автоматизации.");
 if(!test)Closed();
 var target=test?targets[0]:ChooseCorel(targets);
 if(target==null)return 0;
 string draw=test?Join(root,"Draw"):target.Draw;
 string ws=Join(draw,"Workspace"), gms=Join(draw,"GMS",Macro);
 string parent=Join(root,"OpenBot"), app=Join(parent,"CorelStickerLayout");
 if(!test){
 if(MessageBox.Show("Установить раскладку наклеек для текущего пользователя в "+target+"?\n\nБудут добавлены макрос и кнопка на стандартную панель существующих рабочих областей. Прежние файлы будут сохранены в резервной копии.",Title,MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return 0;
 }
 if(!Directory.Exists(ws)||Directory.GetFiles(ws,"*.cdws").Length==0)throw new Exception("Откройте выбранную версию CorelDRAW один раз под своей учётной записью, закройте его и повторите установку.");
 var files=Directory.GetFiles(ws,"*.cdws");
 Directory.CreateDirectory(parent);
 string temp=Join(parent,"StickerTemp-"+Guid.NewGuid().ToString("N"));
 string backup=Join(parent,"StickerBackup-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
 string work=Join(temp,"app");
 Directory.CreateDirectory(temp);
 try{
 using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("payload"))
 using(var zip=new ZipArchive(stream,ZipArchiveMode.Read))zip.ExtractToDirectory(temp);
 File.WriteAllText(Join(work,"corel-version.txt"),target.Version.ToString());
 File.WriteAllText(Join(work,"python-path.txt"),Join(app,"python","python.exe"));
 var start=new ProcessStartInfo(Join(work,"python","python.exe"),"-X utf8 \""+Join(work,"plan_single_sticker.py")+"\" --help"){CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
 using(var p=Process.Start(start)){var err=p.StandardError.ReadToEnd(); p.WaitForExit(); if(p.ExitCode!=0)throw new Exception("Проверка расчёта не прошла. "+err);}
 var ico=File.ReadAllBytes(Join(work,"Sticker.ico"));
 foreach(var f in files){string dest=Join(temp,Path.GetFileName(f));File.Copy(f,dest);Patch(dest,ico);}
 if(!test)Closed();
 Directory.CreateDirectory(backup);Directory.CreateDirectory(Path.GetDirectoryName(gms));
 var undo=new Stack<Action>();
 try{
 if(Directory.Exists(app)){Directory.Move(app,Join(backup,"app"));undo.Push(()=>Directory.Move(Join(backup,"app"),app));}
 Directory.Move(work,app);undo.Push(()=>Directory.Move(app,work));
 foreach(var f in files.Concat(new[]{gms})){
 string old=Join(backup,Path.GetFileName(f));
 bool exists=File.Exists(f);
 if(exists)File.Copy(f,old);
 undo.Push(()=>{if(exists)File.Copy(old,f,true);else File.Delete(f);});
 File.Copy(Join(temp,Path.GetFileName(f)),f,true);
 }
 }catch{while(undo.Count>0)undo.Pop()();throw;}
 if(!test)MessageBox.Show("Установка завершена. Откройте CorelDRAW и нажмите «Разложить наклейки» на стандартной панели.\n\nРезервная копия настроек\n"+backup,Title);
 }finally{try{Directory.Delete(temp,true);}catch{}}
 return 0;
 }catch(Exception e){if(test)File.WriteAllText(Join(args[1],"error.txt"),e.ToString());else MessageBox.Show(e.Message,Title,MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
 }
}
