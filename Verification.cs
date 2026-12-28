#if VERIFY
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Security.Cryptography;
namespace Kiku;

internal static partial class Verification
{
    static string report="";
    public static void Note(string text)=>File.AppendAllText(report,text+"\n",Encoding.UTF8);
    public static void Check(bool yes,string label){if(!yes)throw new Exception("FAILED   "+label);Note("OK   "+label);}
    internal static async void Run(string dest)
    {
        int exit=1;
        try
        {
            Directory.CreateDirectory(dest);report=Path.Combine(dest,"结果.txt");
            File.WriteAllText(report,"表情快发 / 离线验证   "+DateTime.Now.ToString("s")+"\n",Encoding.UTF8);
            using(var ico=Application.GetResourceStream(new Uri("icon.ico",UriKind.Relative))!.Stream)
            using(var i=new System.Drawing.Icon(ico,32,32))Check(i.Width==32,"tray icon");
            dest=Path.Combine(dest,"fixtures-"+Guid.NewGuid().ToString("N"));
            TestData.Create(dest);
            var demo=Path.Combine(dest,"示例","data");
            var formats=Path.Combine(dest,"格式");
            var many=Path.Combine(dest,"多系列","data");
            var empty=Path.Combine(dest,"空目录","data");
            var dir=Path.Combine(dest,"run-"+Guid.NewGuid().ToString("N")[..6]);
            Directory.CreateDirectory(dir);
            var first=Directory.GetFiles(Path.Combine(demo,"博丽灵梦","emotion")).OrderBy(x=>x).First();
            var gif=Directory.GetFiles(Path.Combine(many,"257 圣诞琪露诺","emotion")).OrderBy(x=>x).First();
            File.Copy(gif,Path.Combine(formats,"preview.gif"),true);
            File.Copy(first,Path.Combine(formats,"Preview"),true);
            File.Copy(first,Path.Combine(formats,"pReViEw.WeIrD"),true);
            foreach(BitmapEncoder enc in new BitmapEncoder[]{new BmpBitmapEncoder(),new TiffBitmapEncoder()})
            {
                var src=Previews.Read(first)!;enc.Frames.Add(BitmapFrame.Create(src));
                using var f=File.Create(Path.Combine(formats,enc is BmpBitmapEncoder?"preview.bmp":"preview.tiff"));enc.Save(f);
            }
            foreach(var file in Directory.GetFiles(formats).OrderBy(x=>x))
            {
                var name=Path.GetFileName(file);
                var fmt=Previews.Inspect(file);var photo=Previews.Read(file);
                Note("FORMAT   "+name+"   "+fmt+"   decoded="+(photo!=null));
                Check(fmt!=null&&photo!=null&&photo.IsFrozen,"decode "+name);
            }
            Check(Library.IsCover("Preview.aaa")&&Library.IsCover("PREVIEW")&&!Library.IsCover("preview-other.png")&&!Library.IsCover("preview.old.jpg"),"exact preview basename");
            var e0=Library.Scan(empty,[],[]);
            Check(e0.Sets.Count==1&&e0.Items.Count==0&&e0.Sets[0].Name=="test"&&!e0.Sets[0].Icons.Any(),"empty test set listed");
            Check(!Directory.EnumerateFileSystemEntries(Path.Combine(empty,"test")).Any(),"empty set untouched by scan");
            var watch=Stopwatch.StartNew();
            var sample=Library.Scan(demo,[],["data/雾雨魔理沙","data/博丽灵梦"]);
            Check(sample.Sets.Count==3&&sample.Items.Count==36&&sample.Sets.All(x=>x.Pictures.Count==12),"3 folders x 12 pictures in "+watch.ElapsedMilliseconds+" ms");
            Check(sample.Sets[0].Name=="雾雨魔理沙"&&sample.Sets[1].Name=="博丽灵梦","pinned order");
            Check(sample.Items.All(x=>x.Path.Contains(@"\emotion\")&&!x.Path.Contains("preview")),"no cover in payload");
            Check(sample.Sets.SelectMany(g=>g.Covers).Count()==3,"three distinct preview paths");
            var p=new Profile();p.Clean();p.Pin(sample.Sets[0].Id);p.LastSeries=sample.Sets[1].Id;
            foreach(string q in new[]{"灵梦 收到","Marisa","咲夜 红茶","lingmeng shoudao","魔理沙 收到","红白 sd"})
                Check(Library.Find(sample.Items,p,q,Filter.All,null).Count>0,"search "+q);
            Check(Library.FindSeries(sample.Sets,"marisa").Single().Name=="雾雨魔理沙"&&Library.FindSeries(sample.Sets,"咲夜").Count==1,"filter series names");
            var one=sample.Items.First();var two=sample.Items.Last();
            p.Star(one.Id);p.Remember(one.Id);p.Remember(two.Id);p.Remember(one.Id);p.Notes[two.Id]="小横幅";
            Check(Library.Find(sample.Items,p,"",Filter.Recent,null).Select(x=>x.Id).SequenceEqual(new[]{one.Id,two.Id}),"recents order");
            Check(Library.Find(sample.Items,p,"",Filter.Stars,null).Single()==one&&Library.Find(sample.Items,p,"小横幅",Filter.All,null).Single()==two,"favorite and user tag");
            var store=new Storage(Path.Combine(dir,"settings"));Check(store.Write(p)&&store.Write(p),"save preferences");
            var saved=store.Read();Check(saved.LastSeries==p.LastSeries&&saved.PinnedSeries.SequenceEqual(p.PinnedSeries)&&saved.Favorites.Single()==one.Id&&saved.Recent.Count==2,"settings round trip");
            File.WriteAllText(Path.Combine(dir,"settings","偏好.json"),"bad");
            Check(store.Read().LastSeries==p.LastSeries&&store.Warning!=null,"recover from backup");
            var root=Path.Combine(dir,"data");
            var s1=Directory.CreateDirectory(Path.Combine(root,"系列 10")).FullName;
            var s2=Directory.CreateDirectory(Path.Combine(root,"系列 2")).FullName;
            var emotion=Directory.CreateDirectory(Path.Combine(s2,"EMOTION")).FullName;
            var nested=Directory.CreateDirectory(Path.Combine(emotion,"more")).FullName;
            var ignored=Directory.CreateDirectory(Path.Combine(s2,"other")).FullName;
            File.Copy(first,Path.Combine(root,"ignore.png"));
            File.Copy(first,Path.Combine(s2,"photo.png"));
            File.Copy(first,Path.Combine(ignored,"ignore.png"));
            File.Copy(first,Path.Combine(s1,"preview.png"));
            File.Copy(first,Path.Combine(s2,"PreView"));
            File.Copy(first,Path.Combine(emotion,"10.png"));
            File.Copy(first,Path.Combine(emotion,"2.png"));
            File.Copy(gif,Path.Combine(nested,"a.gif"));
            File.WriteAllText(Path.Combine(s2,"preview.abc"),"not an image");
            File.WriteAllText(Path.Combine(emotion,"broken.jpg"),"bad jpg");
            File.WriteAllText(Path.Combine(emotion,"readme.txt"),"skip");
            var test=Library.Scan(root,[s2,root,emotion,dir],[]);
            Check(test.Sets.Count==2&&test.Sets[0].Name=="系列 2"&&test.Sets[1].Name=="系列 10","two direct folders, natural sort and no overlapping extras");
            Check(test.Items.Count==3&&test.Items[0].Caption=="2"&&test.Items[1].Caption=="10","original files only from emotion, nested dirs, malformed skipped");
            Check(test.Sets[1].Pictures.Count==0&&test.Sets[1].Covers.Count==1,"cover-only group placeholder");
            Check(test.Sets[0].Covers.Count==2&&!test.Items.Any(x=>x.Path.Contains("PreView")),"cover case insensitive and extensionless");
            Check(test.Items.Select(x=>x.Id).Distinct().Count()==3&&test.Items.Count(x=>x.Gif)==1,"stable unique file ids");
            var root2=Directory.CreateDirectory(Path.Combine(dir,"外部")).FullName;
            File.Copy(first,Path.Combine(root2,"表情.png"));
            File.Copy(first,Path.Combine(root2,"preview.png"));
            Check(Library.Scan(root,[root2],[]).Items.Count==4,"legacy extra folder excludes its cover");
            await GuardTests();
            await ClickTests(dest,demo);
            await PackChecks.Run(dest,first,gif,sample.Sets);
            await FriendChecks.Run(dest,first,gif);
            await SeriesChecks.Run(dest,first,gif,demo,many);
            await QQImportChecks.Run(dest,first,gif);
            var w1=new Window{ShowInTaskbar=false};var w2=new Window{ShowInTaskbar=false};
            using(var k2=new Hotkeys(w2,_=>{}))
            {
                using(var k1=new Hotkeys(w1,_=>{}))
                {
                    if(k1.Set(0))Check(!k2.Set(0),"detect default shortcut conflict");
                    else Note("Default shortcut is in use");

                }
                Check(k2.Set(Hotkeys.Options.Length-1),"tray-only fallback");
            }
            w1.Close();w2.Close();
            Check(Marshal.SizeOf<Desktop.Input>()==40&&Desktop.PasteKeys().Select(x=>x.data.key.vk).SequenceEqual(new ushort[]{17,86,86,17})&&Desktop.PasteKeys().Select(x=>x.data.key.flags).SequenceEqual(new uint[]{0,0,2,2}),"Ctrl+V only, never presses send");
            var data=Desktop.ForFile(gif);
            Check(data.GetFileDropList().Cast<string>().Single()==gif&&!data.GetDataPresent(DataFormats.Bitmap,false),"file-drop GIF data, no flattened bitmap, no clipboard writes");
            var panel=new PanelWindow(new Storage(Path.Combine(dir,"state")),demo,true);
            await panel.Proof(dest,0);
            var example=Path.Combine(dir,"混合示例","data");
            foreach(var group in sample.Sets)
            {
                string label=group.Name=="雾雨魔理沙"?"幻想乡":group.Name;
                var target=Path.Combine(example,label);
                Directory.CreateDirectory(Path.Combine(target,"emotion"));
                File.Copy(group.Covers[0],Path.Combine(target,"preview.png"));
                foreach(var item in group.Pictures)
                    File.Copy(item.Path,Path.Combine(target,"emotion",Path.GetFileName(item.Path)));
            }
            for(int i=13;i<=16;i++)
            {
                var input=i is 13 or 16?gif:first;
                File.Copy(input,Path.Combine(example,"幻想乡","emotion",i+Path.GetExtension(input)));
            }
            var mixed=new PanelWindow(new Storage(Path.Combine(dir,"show")),example,true);
            await mixed.Proof(dest,4);
            var blank=new PanelWindow(new Storage(Path.Combine(dir,"blank")),empty,true);
            await blank.Proof(dest,1);
            var full=new PanelWindow(new Storage(Path.Combine(dir,"full")),many,true);
            await full.Proof(dest,2);
            var changed=new PanelWindow(new Storage(Path.Combine(dir,"change")),root,true);
            await changed.Proof(dest,3);
            await Task.Run(()=>{
                foreach(var file in Directory.GetFiles(Path.GetDirectoryName(gif)!,"*.gif"))
                {
                    var m=Previews.MotionFor(file,default);if(m==null)throw new Exception("no frames");
                    var hashes=new HashSet<string>();
                    foreach(var f in m.Images){int stride=4*f.PixelWidth;var b=new byte[stride*f.PixelHeight];f.CopyPixels(b,stride,0);hashes.Add(Convert.ToHexString(SHA256.HashData(b)));}
                    Check(m.Images.Count==30&&hashes.Count==30&&m.Intervals.Sum()==1800,"GIF 30 unique frames   "+Path.GetFileName(file));
                }
            });
            Note("ALL CHECKS PASSED");exit=0;
        }
        catch(Exception exc){Note(exc.ToString());}
        finally{Application.Current.Shutdown(exit);}
    }
    class Mock:IPasteHost
    {
        public bool ok=true,restore=true,ready=true,key=true,paste=true;
        public uint seq=7; public int sends=0;
        public bool IsTarget(QQTarget t)=>ok;
        public bool ReturnTo(QQTarget t)=>restore;
        public bool Ready(QQTarget t)=>ready;
        public bool ModifiersClear()=>key;
        public uint Sequence()=>seq;
        public bool Paste(){sends++;return paste;}
    }
    static async Task GuardTests()
    {
        var t=new QQTarget(12,100,36,Environment.TickCount64);
        async Task<PasteOutcome> Test(Mock m,QQTarget? target,bool enabled=true,bool session=true)
        {
            var r=await PasteGuard.Apply(m,target,enabled,7,()=>session,()=>{},_=>Task.CompletedTask);
            if(r!=PasteOutcome.HandedOff&&m.sends!=0)throw new Exception("should not paste");
            return r;
        }
        var ok=new Mock();
        Check(await Test(ok,t)==PasteOutcome.HandedOff&&ok.sends==1,"expected target, once");
        Check(await Test(new(),null)==PasteOutcome.Copied&&await Test(new(),t,false)==PasteOutcome.Copied,"non-QQ target / copy-only");
        Check(await Test(new(),t with{When=t.When-151000})==PasteOutcome.Copied,"expired target");
        Check(await Test(new(){ok=false},t)==PasteOutcome.FocusLost&&await Test(new(){restore=false},t)==PasteOutcome.FocusLost&&await Test(new(){ready=false},t)==PasteOutcome.FocusLost,"changed window, failed reactivation and lost focus");
        Check(await Test(new(){seq=8},t)==PasteOutcome.ClipboardChanged&&await Test(new(){key=false},t)==PasteOutcome.ModifierDown,"clipboard change and pressed key");
        Check(await Test(new(),t,true,false)==PasteOutcome.FocusLost,"stale UI session");
        var mid=new Mock();
        Check(await PasteGuard.Apply(mid,t,true,7,()=>true,()=>mid.seq++,_=>Task.CompletedTask)==PasteOutcome.ClipboardChanged&&mid.sends==0,"clipboard change during handoff");
    }
}
public partial class PanelWindow
{
    internal async Task Proof(string dest,int kind)
    {
        var root=(FrameworkElement)Content;Content=null;
        void Layout(int w,int h){root.Measure(new Size(w,h));root.Arrange(new Rect(0,0,w,h));root.UpdateLayout();Reflow();root.UpdateLayout();}
        async Task Draw(string name,int w=670,int h=504,double scale=1)
        {
            Layout(w,h);
            for(int n=0;n<150;n++)
            {
                await Task.Delay(20);root.UpdateLayout();
                if(n>=5&&!loading&&tiles.Concat(recentTiles).Where(v=>v.Item!=null).All(v=>v.HasPreview)&&avatars.Concat(cards).Where(v=>v.Group!=null).All(v=>v.Ready))break;
            }
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);root.UpdateLayout();
            var render=new RenderTargetBitmap((int)(w*scale),(int)(h*scale),96*scale,96*scale,PixelFormats.Pbgra32);render.Render(root);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(render));
            using(var fs=File.Create(Path.Combine(dest,name+".png")))png.Save(fs);
            Verification.Note($"{name} rows {rows} cols {cols} results {VisibleCount} icons {avatars.Count} cards {cards.Count} previews {tiles.Count(v=>v.HasPreview)}");
            Verification.Check(!loading&&tiles.Count(v=>v.HasPreview)==(gallery?0:Math.Min(result.Count-firstRow*cols,rows*cols))&&avatars.Concat(cards).Where(v=>v.Group!=null).All(v=>v.Ready),"UI "+name);
        }
        if(kind==0)state.PinnedSeries=["data/雾雨魔理沙","data/博丽灵梦"];
        if(kind==4)state.PinnedSeries=["data/幻想乡","data/博丽灵梦"];
        Layout(670,504);Start();await Draw(new[]{"系列预览","空系列","多系列","目录变化","混合排列示例"}[kind]);
        if(kind==0)
        {
            Verification.Check(active?.Name=="雾雨魔理沙"&&result.Count==12&&avatars.Count==3,"active series at startup");
            Verification.Check(avatars.All(x=>x.ImagePath!=null&&Path.GetFileName(x.ImagePath)=="preview.png"),"all dock covers loaded from preview");
            ChooseSeries(groups[1]);await Draw("第二个系列");
            Verification.Check(result.All(x=>x.Name=="博丽灵梦")&&state.LastSeries==groups[1].Id,"switching only changes series");
            await Reload();Verification.Check(result.Count==12&&active==groups[1],"reload keeps selected series");
            ToggleIndex();await Draw("系列目录");SetQuery("咲夜");FilterNow();await Draw("查找系列");
            Verification.Check(groupResults.Count==1&&groupResults[0].Name=="十六夜咲夜","directory search");
            ChooseSeries(groupResults[0]);Verification.Check(active?.Name=="十六夜咲夜"&&result.Count==12&&!gallery,"choose series from index");
            NextSeries(1);Verification.Check(active==groups[0],"keyboard wrap");
            EnterSearch("灵梦 收到");await Draw("查找表情");Verification.Check(result.Single().Name=="博丽灵梦","global search from different pack");
            ExitSearch();Verification.Check(active==groups[0]&&result.Count==12,"restore after search");
            foreach(var thumb in items.Take(7))state.Remember(thumb.Id);
            Select(Filter.All);await Draw("最近与全部");
            Verification.Check(result.Count==36&&recentTiles.Count>0,"home and recent row");
            ScrollRows(9999);await Draw("滚动末页");Verification.Check(tiles.Any(x=>x.Item==items.Last()),"last image reachable");
            state.Star(items[1].Id);state.Star(items[3].Id);Select(Filter.Stars);await Draw("收藏",500,370);
            Select(Filter.Recent);await Draw("最近");Verification.Check(result.Count==7,"recent filter");

            Pin(groups[2]);Verification.Check(groups[0].Name=="十六夜咲夜","pin to first");
            var settings=new SettingsWindow(state,data);var before=new Profile();settings.Apply(before);
            Verification.Check(before.PasteInQQ&&before.PreviewGifs&&before.Hotkey==0,"settings round trip");
        }
        else if(kind==1)
        {
            Verification.Check(avatars.Count==1&&avatars[0].ImagePath==null&&active?.Name=="test"&&result.Count==0,"empty test gets initial tile");
            await Draw("空系列窄屏",436,318);
        }
        else if(kind==4)
        {
            Verification.Check(result.Count==16&&result.Count(p=>p.Gif)==2&&result[12].Gif&&result[15].Gif,"16 mixed thumbnails in natural file order");
            Verification.Check(avatars.Count==3&&Tools.Columns==3,"search, home, heart and three series without a GIF button");
        }
        else if(kind==2)
        {
            Verification.Check(groups.Count==257&&items.Count==12,"257 series with only last pack populated");
            ShiftStrip(999);Verification.Check(avatars.Last().Group==groups.Last(),"dock reaches last series");
            ChooseSeries(groups.Last());await Draw("最后一组",670,504,1.5);
            Verification.Check(result.Count==12&&result.All(x=>x.Gif),"GIF series");
            ToggleIndex();await Draw("全部系列",670,504,1.5);ScrollRows(1000);await Draw("系列末页",500,390);
            Verification.Check(cards.Any(v=>v.Group==groups.Last()),"gallery reaches last");
            ExitSearch();NextSeries(1);Verification.Check(active==groups[0]&&stripOffset==0,"wrap to first icon");Select(Filter.All);await Draw("含动图");
        }
        else
        {
            Verification.Check(active!=null&&result.Count==3&&result.Any(x=>x.Gif)&&result.Any(x=>!x.Gif),"GIF and stills share one series grid");
            Select(Filter.All);
            Verification.Check(result.Count==3&&result.Any(x=>x.Gif)&&result.Any(x=>!x.Gif),"both visible on home");
            Watch();int was=loadId;
            var testDir=Path.Combine(data,"新系列");
            Directory.CreateDirectory(testDir);
            async Task WaitChange()
            {
                for(int i=0;i<140&&(was==loadId||loading||fileTimer.IsEnabled);i++)await Task.Delay(35);
                Verification.Check(loadId>was&&!loading,"file watcher observed edit");was=loadId;
            }
            await WaitChange();var added=groups.Single(g=>g.Name=="新系列");ChooseSeries(added);
            Verification.Check(result.Count==0,"empty new series appears");
            Directory.CreateDirectory(Path.Combine(testDir,"emotion"));
            File.Copy(Path.Combine(dest,"格式","preview.bmp"),Path.Combine(testDir,"preview.bmp"));
            File.Copy(Path.Combine(dest,"格式","preview.jpeg"),Path.Combine(testDir,"emotion","1.jpg"));
            await WaitChange();await Draw("自动更新");
            Verification.Check(active?.Name=="新系列"&&result.Count==1&&avatars.Single(x=>x.Group==active).ImagePath!.EndsWith("preview.bmp"),"live thumbnail + one emotion");
            File.Copy(Path.Combine(dest,"格式","preview.png"),Path.Combine(testDir,"preview.bmp"),true);
            File.Move(Path.Combine(testDir,"emotion","1.jpg"),Path.Combine(testDir,"hidden.jpg"));
            await WaitChange();Verification.Check(active?.Name=="新系列"&&result.Count==0,"moving outside emotion removes payload");
            Directory.Move(testDir,Path.Combine(data,"改名后"));
            await WaitChange();Verification.Check(groups.Any(g=>g.Name=="改名后")&&!groups.Any(g=>g.Name=="新系列"),"renamed folder becomes new series");
        }
        ExitApp();
    }
}
#endif
