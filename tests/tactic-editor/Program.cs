using System.IO;
using LiKanhaiTools;
using System.Drawing;
using System.Text.Json;
var root=Path.GetFullPath("outputs/tactic-editor-complete-tests");
Directory.CreateDirectory(Path.Combine(root,"0010_SC"));Directory.CreateDirectory(Path.Combine(root,"0002"));
var source=Path.GetFullPath("outputs/190-200-手动测试交付/原资源恢复");
foreach(var name in new[]{"ScreenLayout.rdb","ScreenLayout.rdb.bin21","KIDSSystemResource.rdb","KIDSSystemResource.rdb.bin21"})File.Copy(Path.Combine(source,"0002",name),Path.Combine(root,"0002",name),true);
string fix=Path.Combine(root,"0010_SC","fixdataex.s14");File.Copy(Path.Combine(source,"0010_SC","fixdataex.s14"),fix,true);
var file=TacticDataService.Load(fix);var original=(byte[])file.Bytes.Clone();
if(file.Slots.Count!=201)throw new Exception("Not all records listed");
if(file.BaseTactics.Any(r=>r.Id==27))throw new Exception("Invalid empty template listed");
foreach(int id in Enumerable.Range(0,201)){
 var draft=TacticDataService.ReadDraft(original,id);
 var staged=TacticDataService.PrepareSave(file,draft,false);
 if(!staged.Before.AsSpan().SequenceEqual(staged.After))throw new Exception($"Record {id} no-edit roundtrip differs");
}
Console.WriteLine("PASS: all 201 records read and no-edit roundtrip byte-identically; empty templates excluded");

var malformed=(byte[])original.Clone();
int malformedAt=TacticDataService.RecordOffset(192);
original.AsSpan(malformedAt,93).CopyTo(malformed.AsSpan(malformedAt));
var desired=new TacticDraft{SlotId=192,BaseTacticId=192,Name="老乌龟",Pinyin="LaoWuGui",Category=3,Ability=5,Effect1Id=21,Effect2Id=8,Effect1Value=30,Effect2Value=40,Effect1Duration=6,Effect2Duration=6};
System.Text.Encoding.Unicode.GetBytes("老乌龟").CopyTo(malformed,malformedAt);
malformed[malformedAt+48]=3;malformed[malformedAt+80]=21;malformed[malformedAt+81]=8;
malformed[malformedAt+84]=30;malformed[malformedAt+85]=40;malformed[malformedAt+86]=6;malformed[malformedAt+87]=6;malformed[malformedAt+88]=5;
TacticDataService.WriteChecksum(malformed);File.WriteAllBytes(fix,malformed);
var badFile=TacticDataService.Load(fix);
var repaired=TacticDataService.PrepareSave(badFile,desired,false);
if(repaired.After[malformedAt+51]==0)throw new Exception("Legacy empty target field not initialized");
var repairedDraft=TacticDataService.ReadDraft(repaired.After,192);
if(repairedDraft.Name!="老乌龟"||repairedDraft.Effect1Id!=21||repairedDraft.Effect2Id!=8||repairedDraft.Effect1Value!=30||repairedDraft.Effect2Value!=40||repairedDraft.Effect1Duration!=6||repairedDraft.Effect2Duration!=6||repairedDraft.Ability!=5)throw new Exception("Repair lost user effects");
if(!TacticDataService.IsValidTemplate(repaired.After,192))throw new Exception("Repair still invalid");
var repairedKeep=TacticDataService.PrepareSave(badFile,desired,true);
if(repairedKeep.After[malformedAt+80]!=21||repairedKeep.After[malformedAt+84]!=30||repairedKeep.After[malformedAt+51]==0)throw new Exception("Keep-effects repair lost data");
File.WriteAllBytes(fix,original);file=TacticDataService.Load(fix);
Console.WriteLine("PASS: malformed LaoWuGui 192 repaired from valid foundation with both custom effects preserved");

foreach(int id in TacticDataService.PlaceholderSlotIds)TacticDataService.Save(file,new TacticDraft{SlotId=id,BaseTacticId=1,Name=$"试{id}",Pinyin=$"T{id}"},true);
TacticEditorService.Delete(file,190);var empty=TacticDataService.ReadDraft(file.Bytes,190);
if(empty.Category!=0||empty.Effect1Id!=0||empty.Effect2Id!=0)throw new Exception("Delete left effects");
Console.WriteLine("PASS: all writable slots filled then delete really clears effects");
using var big=TacticTitleRenderer.Render("战法测试","赤红");using var small=new Bitmap(big,512,128);
foreach(int id in new[]{0,1,49,174,183,184,189,190,192,200}){
 var draft=new TacticDraft{SlotId=id,BaseTacticId=49,Name=$"试{id:D3}",Pinyin=$"Test{id}"};
 TacticEditorService.Save(file,draft,true,big,small);
 using var decoded=TacticIndependentResourceService.ReadTitle(fix,id);
 if(decoded?.Width!=1024||decoded.Height!=256)throw new Exception($"Title {id} not decoded");
}
Console.WriteLine("PASS: original and new slots can write independent title, reload actual title and correct definition");
var paths=new[]{fix,Path.Combine(root,"0002","ScreenLayout.rdb"),Path.Combine(root,"0002","ScreenLayout.rdb.bin21"),Path.Combine(root,"0002","KIDSSystemResource.rdb"),Path.Combine(root,"0002","KIDSSystemResource.rdb.bin21")};
var before=paths.ToDictionary(p=>p,File.ReadAllBytes);
using(var locked=new FileStream(fix,FileMode.Open,FileAccess.Read,FileShare.Read)){
 try{TacticEditorService.Save(file,new TacticDraft{SlotId=191,BaseTacticId=49,Name="回退测试",Pinyin="Rollback"},true,big,small);throw new Exception("Lock ignored");}
 catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){}
}
foreach(var p in paths)if(!before[p].AsSpan().SequenceEqual(File.ReadAllBytes(p)))throw new Exception("Five-file rollback failed: "+p);
if(!file.Bytes.AsSpan().SequenceEqual(before[fix]))throw new Exception("Snapshot changed on failure");
if(Directory.GetFiles(root,"*",SearchOption.AllDirectories).Any(p=>p.Contains("backup",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".tmp")))throw new Exception("Unexpected backup or temporary file");
Console.WriteLine("PASS: late failure restores all five files, leaves no backup or temp files");
using(var still=TacticIndependentResourceService.ReadTitle(fix,192)){if(still is null)throw new Exception("Other slot lost");}
TacticEditorService.Delete(file,190);
if(TacticIndependentResourceService.ReadTitle(fix,190) is not null)throw new Exception("Deleted title still present");
using(var still=TacticIndependentResourceService.ReadTitle(fix,192)){if(still is null)throw new Exception("Other slot lost after delete");}
Console.WriteLine("PASS: independent deletion preserves other slots");
Console.WriteLine("Font: "+TacticTitleRenderer.FindFont());
File.WriteAllText(Path.Combine(root,"result.json"),JsonSerializer.Serialize(new{passed=true,records=201,backupsCreated=0,rollbackFiles=5,originalAndNewTitles=true,gameplayValidated=false},new JsonSerializerOptions{WriteIndented=true}));


string fullFix=Path.GetFullPath("outputs/independent-title-tests/full-game-copy/0010_SC/fixdataex.s14");
var titles=new List<object>();
if(File.Exists(fullFix)) {
 foreach(var record in TacticDataService.Load(fullFix).AllRecords.Where(r=>TacticDataService.IsValidTemplate(original,r.Id))) {
  try {using var title=TacticIndependentResourceService.ReadTitle(fullFix,record.Id);if(title is null)throw new Exception("Missing catalog");titles.Add(new{id=record.Id,ok=true});}
  catch(Exception ex){titles.Add(new{id=record.Id,ok=false,error=ex.Message});}
 }
 File.WriteAllText(Path.Combine(root,"original-titles.json"),JsonSerializer.Serialize(titles,new JsonSerializerOptions{WriteIndented=true}));
 Console.WriteLine("Original title decoding: "+titles.Count+" inspected; details in original-titles.json");
}

Exception? uiError=null;
var uiThread=new Thread(()=>{
 try {
  var dispatcher=System.Windows.Threading.Dispatcher.CurrentDispatcher;
  SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(dispatcher));
  var app=new LiKanhaiTools.App();app.InitializeComponent();
  var page=new TacticMakerPage();
  async Task VerifyUi() {
   var load=(Task<bool>)typeof(TacticMakerPage).GetMethod("LoadFileAsync",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(page,new object[]{fix})!;
   if(!await load)throw new Exception("UI failed to load");
   var box=(System.Windows.Controls.ComboBox)page.FindName("SlotBox");
   if(box.Items.Count!=201)throw new Exception("UI does not list all tactics");
   object entry=box.Items.Cast<object>().Single(o=>(int)o.GetType().GetProperty("Id")!.GetValue(o)! ==118);
   box.SelectedItem=entry;
   // Re-enter its task-returning loader so the title is fully awaited, not a timing assertion.
   await (Task)typeof(TacticMakerPage).GetMethod("LoadSelectedTacticAsync",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(page,null)!;
   var expected=TacticDataService.ReadDraft(file.Bytes,118);
   if(((System.Windows.Controls.TextBox)page.FindName("NameBox")).Text!=expected.Name)throw new Exception("UI name did not reload");
   var range=((System.Windows.Controls.ComboBox)page.FindName("Effect1RangeBox")).SelectedItem as TacticRangeOption;
   if(range?.Id!=5)throw new Exception("UI lost original range code 5");
   if(((Wpf.Ui.Controls.NumberBox)page.FindName("Effect1ValueBox")).Value!=expected.Effect1Value)throw new Exception("UI values do not match disk");
   // The minimal write test root lacks original title bins; use the read-only full copy for visual verification.
   if(File.Exists(fullFix)) {
    await (Task<bool>)typeof(TacticMakerPage).GetMethod("LoadFileAsync",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(page,new object[]{fullFix})!;
    box=(System.Windows.Controls.ComboBox)page.FindName("SlotBox");
    box.SelectedItem=box.Items.Cast<object>().Single(o=>(int)o.GetType().GetProperty("Id")!.GetValue(o)! ==1);
    await (Task)typeof(TacticMakerPage).GetMethod("LoadSelectedTacticAsync",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(page,null)!;
    if(((System.Windows.Controls.Image)page.FindName("OriginalImage")).Source is null)throw new Exception("UI did not display existing title");
    if(((System.Windows.Controls.Image)page.FindName("PreviewImage")).Source is null)throw new Exception("UI did not automatically display pending title");
    page.Measure(new System.Windows.Size(1000,650));page.Arrange(new System.Windows.Rect(0,0,1000,650));page.UpdateLayout();
    foreach(string name in new[]{"OriginalImage","PreviewImage"}) {
     var image=(System.Windows.Controls.Image)page.FindName(name);
     var top=image.TransformToAncestor(page).Transform(new System.Windows.Point(0,0));
     if(image.ActualHeight<20 || top.Y<0 || top.Y+image.ActualHeight>650)throw new Exception(name+" not visible in comparison layout");
    }
   }
   Console.WriteLine("PASS: WPF page loads 201 choices, reads actual fields/range code and displays existing title");
  }
  var task=VerifyUi();var frame=new System.Windows.Threading.DispatcherFrame();
  task.ContinueWith(_=>dispatcher.BeginInvoke(()=>frame.Continue=false));
  System.Windows.Threading.Dispatcher.PushFrame(frame);task.GetAwaiter().GetResult();
 }
 catch(Exception ex){uiError=ex;}
});
uiThread.SetApartmentState(ApartmentState.STA);uiThread.Start();uiThread.Join();
if(uiError is not null)throw new Exception("WPF binding test failed",uiError);
