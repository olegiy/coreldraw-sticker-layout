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
 static bool english;
 static string T(string ru,string en){return english?en:ru;}
 static string Title{get{return T("Разложить наклейки — CorelDRAW","Sticker Layout for CorelDRAW");}}
 const string Macro="OpenBotStickerLayout.gms",
 Command="OpenBotStickerLayout.StickerCommand.RunLayout", Icon="b665aa7b-f4ba-47b6-a383-e0aabc59bf11",
 Bar="c2b44f69-6dec-444e-a37e-5dbf7ff43dae", Button="6244d835-733a-45d7-8fa9-eeb96eaa8f15";
 static string Join(params string[] p){return Path.Combine(p);}
 static string LanguageWarning(){return T("\n\nВыбранный язык не удалось сохранить. Его можно выбрать в окне раскладки.",
     "\n\nThe language could not be saved. You can set it in the layout window.");}
 static bool SelectLanguage(string preference)
 {
     try
     {
         english=File.Exists(preference)?File.ReadAllText(preference).Trim()=="en"
             :System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="en";
     }
     catch(IOException){}
     catch(UnauthorizedAccessException){}
     using(var dialog=new Form{Text="Sticker Layout · Язык / Language",StartPosition=FormStartPosition.CenterScreen,
         FormBorderStyle=FormBorderStyle.FixedDialog,ClientSize=new System.Drawing.Size(335,95),
         MaximizeBox=false,MinimizeBox=false,AutoScaleMode=AutoScaleMode.Font})
     {
         var list=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Left=14,Top=12,Width=305};
         list.Items.AddRange(new[] {"Русский","English"});
         list.SelectedIndex=english?1:0;
         var ok=new Button{Text="OK",Left=107,Top=51,Width=92,DialogResult=DialogResult.OK};
         var cancel=new Button{Text="Отмена / Cancel",Left=205,Top=51,Width=114,DialogResult=DialogResult.Cancel};
         dialog.Controls.AddRange(new Control[]{list,ok,cancel});
         dialog.AcceptButton=ok;
         dialog.CancelButton=cancel;
         if(dialog.ShowDialog()!=DialogResult.OK)return false;
         english=list.SelectedIndex==1;
         return true;
     }
 }
 static void Patch(string file,byte[] ico){
 using(var z=ZipFile.Open(file,ZipArchiveMode.Update)){
 var entry=z.GetEntry("content/workspace.xml");
 var doc=new XmlDocument{PreserveWhitespace=true,XmlResolver=null};
 using(var s=entry.Open()) doc.Load(XmlReader.Create(s,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null}));
 var bar=doc.SelectSingleNode("/uiConfig/commandBars/commandBarData[@guid='"+Bar+"']/toolbar");
 var items=doc.SelectSingleNode("/uiConfig/items");
 if(bar==null||items==null)throw new Exception(T("Не найдена стандартная панель в ","The standard toolbar was not found in ")+Path.GetFileName(file));
 var button=(XmlElement)items.SelectSingleNode("itemData[@guid='"+Button+"']") ??
 (XmlElement)items.SelectSingleNode("itemData[@dynamicCommand='"+Command+"']");
 if(button==null){button=doc.CreateElement("itemData");button.SetAttribute("guid",Button);items.AppendChild(button);}
 button.SetAttribute("dynamicCommand",Command);
 button.SetAttribute("dynamicCategory","2cc24a3e-fe24-4708-9a74-9c75406eebcd");
 button.SetAttribute("userCaption",T("Разложить наклейки","Lay Out Stickers"));
 button.SetAttribute("userToolTip",T("Разложить наклейки","Lay Out Stickers"));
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
 static void Closed(){if(Process.GetProcessesByName("CorelDRW").Length>0||Process.GetProcessesByName("StickerLayout").Length>0)throw new Exception(T("Сохраните работу и закройте CorelDRAW и окно раскладки. Затем снова запустите установщик.","Save your work, close CorelDRAW and Sticker Layout, and run the installer again."));}
 sealed class CorelTarget
 {
     internal int Version;
     internal string Draw;
     internal string Library;
     public override string ToString(){return "CorelDRAW "+(Version+1999)+(Version<27?T(" (экспериментально)"," (experimental)"):"");}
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
         var title=new Label{Text=T("В какой версии CorelDRAW установить кнопку?","Which version of CorelDRAW should receive the toolbar button?"),Left=16,Top=16,Width=420};
         var versions=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Left=16,Top=46,Width=420};
         versions.Items.AddRange(targets);
         versions.SelectedIndex=0;
         var ok=new Button{Text=T("Продолжить","Continue"),Left=212,Top=92,Width=108,DialogResult=DialogResult.OK};
         var cancel=new Button{Text=T("Отмена","Cancel"),Left=328,Top=92,Width=108,DialogResult=DialogResult.Cancel};
         form.Controls.AddRange(new Control[]{title,versions,ok,cancel});
         form.AcceptButton=ok;
         form.CancelButton=cancel;
         return form.ShowDialog()==DialogResult.OK?(CorelTarget)versions.SelectedItem:null;
     }
 }

 [STAThread] static int Main(string[] args){
 bool test=args.Length==2&&(args[0]=="--check"||args[0]=="--check-en");
 english=test && args[0]=="--check-en";
 Application.EnableVisualStyles();
 try{
 string root=test?Path.GetFullPath(args[1]):Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
 string language=Join(root,"OpenBot","StickerSettings.language");
 if(!test && !SelectLanguage(language))return 0;
 var targets=new[]{27,26,25}.Select(FindCorel).Where(t=>t!=null).ToArray();
 if(targets.Length==0)throw new Exception(T("Не найден установленный CorelDRAW 2024–2026 x64 с библиотекой автоматизации.","No installation of CorelDRAW 2024–2026 x64 with the automation library was found."));
 if(!test)Closed();
 var target=test?targets[0]:ChooseCorel(targets);
 if(target==null)return 0;
 string draw=test?Join(root,"Draw"):target.Draw;
 string ws=Join(draw,"Workspace"), gms=Join(draw,"GMS",Macro);
 string parent=Join(root,"OpenBot"), app=Join(parent,"CorelStickerLayout");
 if(!test){
 if(LocalizedDialog.Show(null,T(
     "Установить раскладку наклеек для текущего пользователя в "+target+"?\n\nУстановщик добавит макрос и кнопку на стандартную панель и создаст резервную копию прежних файлов.",
     "Install Sticker Layout for the current user in "+target+"?\n\nThe installer adds the macro and toolbar button and backs up the existing files."),
     Title,english,MessageBoxButtons.OKCancel)!=DialogResult.OK)return 0;
 }
 if(!Directory.Exists(ws)||Directory.GetFiles(ws,"*.cdws").Length==0)throw new Exception(T("Откройте выбранную версию CorelDRAW один раз под своей учётной записью, закройте его и повторите установку.","Open the selected version of CorelDRAW once under your Windows account, close it, and run the installer again."));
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
 using(var p=Process.Start(start)){var err=p.StandardError.ReadToEnd(); p.WaitForExit(); if(p.ExitCode!=0)throw new Exception(T("Проверка расчёта не прошла. "+err,
     "The layout planner could not start. Check the installer log for details."),new Exception(err));}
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
 if(!test)
 {
     string preferenceWarning="";
     try {File.WriteAllText(language,english?"en":"ru");}
     catch(IOException){preferenceWarning=LanguageWarning();}
     catch(UnauthorizedAccessException){preferenceWarning=LanguageWarning();}
     LocalizedDialog.Show(null,T(
         "Установка завершена. Откройте CorelDRAW и нажмите «Разложить наклейки» на стандартной панели.\n\nРезервная копия настроек\n",
         "Installation complete. Open CorelDRAW and click Lay Out Stickers on the standard toolbar.\n\nSettings backup\n")
         +backup+preferenceWarning,Title,english);
 }
 }finally{try{Directory.Delete(temp,true);}catch{}}
 return 0;
 }catch(Exception e){
 if(test)File.WriteAllText(Join(args[1],"error.txt"),e.ToString());
 else
 {
     string details=Join(Path.GetTempPath(),"StickerLayout_Setup.log");
     try {File.WriteAllText(details,e.ToString());}
     catch(IOException){details="";}
     catch(UnauthorizedAccessException){details="";}
     string message=english && e.GetType()!=typeof(Exception)
         ?"Installation failed ("+e.GetType().Name+").":e.Message;
     if(details.Length>0)message+=T("\n\nЖурнал установки\n","\n\nInstaller log\n")+details;
     LocalizedDialog.Show(null,message,Title,english);
 }
 return 1;}

 }
}
