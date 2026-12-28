#if VERIFY
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Kiku.Verification;

namespace Kiku;

internal static class QQImportChecks
{
    static string Dir(params string[] names) => Directory.CreateDirectory(Path.Combine(names)).FullName;
    internal static string Originals(string home, string account) =>
        Dir(home, account, "nt_qq", "nt_data", "Emoji", "personal_emoji", "Ori");

    static void Reject(Action action, string message)
    {
        try { action(); }
        catch (Exception e) when (e is IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException)
        { Check(true, message); return; }
        Check(false, message);
    }

    static string Digest(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    internal static void DistinctPNG(string path, int value)
    {
        byte[] pixels = BitConverter.GetBytes(value | 0x00770000);
        pixels[3] = 255;
        var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 4);
        var image = new PngBitmapEncoder();
        image.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        image.Save(stream);
    }

    internal static async Task Run(string dest, string png, string gif)
    {
        var root = Dir(dest, "qq-import");
        var data = Dir(root, "data");
        var prefs = new Storage(Path.Combine(root, "settings"));
        var home = Dir(root, "Tencent Files");
        string ori = Originals(home, "12345678");
        string personal = Directory.GetParent(ori)!.FullName;
        string emoji = Directory.GetParent(personal)!.FullName;
        string thumb = Dir(personal, "Thumb");
        string received = Dir(emoji, "emoji-recv");
        string pack = Dir(emoji, "marketface");
        string photo = Dir(Directory.GetParent(emoji)!.FullName, "Pic", "Ori");
        foreach (var other in new[] { thumb, received, pack, photo, Dir(ori, "nested") })
            DistinctPNG(Path.Combine(other, "ignore.png"), 29);
        string a = Path.Combine(ori, "a.jpg"), b = Path.Combine(ori, "b.jpg");
        File.Copy(gif, a);
        File.Copy(png, b);
        File.Copy(gif, Path.Combine(ori, "renamed.png"));
        File.Copy(png, Path.Combine(ori, "download.tmp"));
        string partialGif = Path.Combine(ori, "unfinished.jpg");
        File.WriteAllBytes(partialGif, File.ReadAllBytes(gif)[..^1]);
        using (var incomplete = QQFavorites.Prepare(data, new Profile(), ori, default))
            Check(incomplete.Skipped==1 && incomplete.Added==2, "partial GIF is retried even if a decoder can read its first frame");
        File.Move(partialGif, Path.Combine(root,"unfinished.jpg"));
        string bad = Path.Combine(ori, "broken.jpg");
        File.WriteAllText(bad, "not ready");
        var profile = new Profile { Favorites = ["other"], LastSeries = "data/原有", Notes = new() { ["other"] = "原有" } };
        foreach (string folder in new[] { home, Path.Combine(home,"12345678"), Path.Combine(home,"12345678","nt_qq"),
            Directory.GetParent(emoji)!.FullName, emoji, personal, ori })
            Check(QQFavorites.Discover([folder,folder]).SequenceEqual([ori]), "QQ discover " + Path.GetFileName(folder));
        Check(QQFavorites.Count(ori) == 4 && QQFavorites.Label(ori).Contains("5678"), "only top-level originals, masked account");
        Check(QQFavorites.Discover([thumb,received,pack,photo]).Count == 0, "never import recent chat pictures, thumbnails or market packs");
        Check(QQFavorites.DefaultFolder(profile,[ori]) == ori, "one detected account needs no dialog");
        Reject(() => QQFavorites.Prepare(data,profile,photo,default), "reject a different Ori");
        Reject(() => QQFavorites.Prepare(home,profile,ori,default), "reject source and library overlap");
        var cancel = new CancellationTokenSource();
        Reject(() => QQFavorites.Prepare(data,profile,ori,cancel.Token, p => { if (p.Done==4) cancel.Cancel(); }),
            "cancel even after publishing part of a batch");
        Check(!Directory.EnumerateFileSystemEntries(data).Any(), "cancel rolls back new collection and cover");

        string errorFile = Path.Combine(root, "not-a-folder");
        File.WriteAllText(errorFile, "blocked");
        Reject(() => { using var failed = QQFavorites.Prepare(data,profile,ori,default);
            failed.Commit(profile,new Storage(errorFile),false); }, "fail transaction when ledger cannot be saved");
        Check(profile.QQImports.Count==0 && !Directory.EnumerateFileSystemEntries(data).Any(), "failed ledger rolls back images too");
        using (var first = QQFavorites.Prepare(data,profile,ori,default))
        {
            Check(first.Added==2 && first.Known==1 && first.Skipped==1 && first.Gifs==1, "first import validates formats and deduplicates");
            Check(first.Focus!=null && first.Focus.EndsWith(".gif") && Digest(first.Focus)==Digest(a), "animated GIF in .jpg remains byte-exact");
            profile.Remember("after-start");
            profile = first.Commit(profile,prefs,true);
        }
        var group = Library.Scan(data,[],[]).Sets.Single();
        Check(group.Pictures.Count==2 && group.Pictures.Any(p=>p.Format=="PNG") && group.Pictures.Count(p=>p.Gif)==1,
            "mixed series displays and uses real image types");
        Check(group.Covers.Count==1 && Digest(group.Covers[0])==Digest(a), "first valid image as automatic cover");
        profile = prefs.Read();
        Check(profile.QQImports.Single().Imported.Count==2 && profile.AutoImportQQ && profile.Recent.Contains("after-start") &&
              profile.Notes["other"]=="原有" && profile.LastSeries=="data/原有", "durable journal preserves concurrent edits");
        using(var repeat = QQFavorites.Prepare(data,profile,ori,default))
        {
            Check(repeat.Added==0 && repeat.Known==3 && repeat.Skipped==1 && repeat.Message().Contains("没有新增"), "second import after restart");
            Check(ReferenceEquals(profile,repeat.Commit(profile,prefs,true)), "unchanged run does not rewrite settings");
        }
        string local = group.Pictures.Single(p=>p.Gif).Path;
        File.Move(local, Path.Combine(root,"removed.gif"));
        File.Move(b,Path.Combine(ori,"changed-name.jpg"));
        var oldTime = File.GetLastWriteTimeUtc(bad);
        DistinctPNG(bad,1);
        File.SetLastWriteTimeUtc(bad,oldTime);
        using(var changed = QQFavorites.Prepare(data,profile,ori,default))
        {
            Check(changed.Added==1 && changed.Known==3 && changed.Skipped==0, "retry repaired file without restoring manually removed old files");
            profile = changed.Commit(profile,prefs,true);
        }
        string later = Path.Combine(ori, "late.jpg");
        DistinctPNG(later, 2);
        using (var locked = new FileStream(later,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        using (var skip = QQFavorites.Prepare(data,profile,ori,default))
            Check(skip.Skipped==1 && skip.Added==0 && !skip.Changed, "do not record an in-progress QQ write");

        var current = Library.Scan(data,[],[]).Sets.Single();
        var renamed = SeriesFiles.Commit(data,profile,prefs,new(current,"收藏改名","可爱",true,CoverImage.Read(png)));
        profile = prefs.Read();
        Check(profile.QQImports.Single().Name==renamed.Name, "panel rename follows imported collection");
        using (var next = QQFavorites.Prepare(data,profile,ori,default))
        {
            Check(next.Added==1 && next.Link.Name=="收藏改名", "new originals follow a renamed series");
            profile = next.Commit(profile,prefs,false);
        }
        var after = Library.Scan(data,[],[],info:profile.Info()).Sets.Single();
        Check(after.Pictures.Count==3 && Digest(after.Covers.Single())==Digest(png) &&
            profile.PinnedSeries.Contains(after.Id) && profile.SeriesKeywords[after.Id]=="可爱", "keep custom cover, pin and series tags");
        Check(!Directory.EnumerateFiles(root,"*.tmp",SearchOption.AllDirectories).Any(x=>!x.EndsWith("download.tmp")), "no stranded staging files");
        DistinctPNG(Path.Combine(after.ContentPath,"manual.png"), 3);
        DistinctPNG(Path.Combine(ori,"different-name.jpg"), 3);
        using (var existing = QQFavorites.Prepare(data,profile,ori,default))
        {
            Check(existing.Added==0 && existing.Changed && existing.Known==6, "recognize a manually added file by content");
            profile = existing.Commit(profile,prefs,false);
        }
        DistinctPNG(bad, 4);
        File.SetLastWriteTimeUtc(bad,oldTime);
        using (var replaced = QQFavorites.Prepare(data,profile,ori,default))
            Check(replaced.Added==1, "recognize changed bytes at previous filename and time");
        Check(Library.Scan(data,[],[]).Items.Count==4, "uncommitted batch discarded after existing series");
        string second = Originals(home,"87654321");
        File.Copy(gif,Path.Combine(second,"a.jpg"));
        Check(QQFavorites.DefaultFolder(new(),[ori,second])==null && QQFavorites.DefaultFolder(profile,[second])==null &&
              QQFavorites.DefaultFolder(profile,[second,ori])==ori, "multiple accounts require choice, no silent fallback");
        Dir(data,QQFavorites.SeriesName);
        using(var other=QQFavorites.Prepare(data,profile,second,default))
        {
            Check(other.Link.Name=="QQ 收藏 (2)" && other.Added==1, "account isolation and occupied destination handling");
            profile=other.Commit(profile,prefs,true);
        }
        Check(prefs.Read().QQImports.Count==2 && prefs.Read().QQImports[0].Folder==second, "remember selected account per library");
        var dirty = new Profile { QQImports = [new() { Name="..",Folder=ori },new() { Name="bad", Folder=photo }], AutoImportQQ=true };
        dirty.Clean();
        Check(dirty.QQImports.Count==0 && !dirty.AutoImportQQ,"unsafe source and destination settings discarded");
        var bulk=Originals(home,"77777777");
        for(int i=0; i<116; i++) DistinctPNG(Path.Combine(bulk,$"emoji{i}.jpg"),i);
        using(var many=QQFavorites.Prepare(data,profile,bulk,default))
            Check(many.Added==116 && many.Skipped==0, "bulk import has no clipboard 100-picture limit");
        var empty=Originals(home,"55555555");
        var separate=Dir(root,"empty-library");
        var newProfile=new Profile();
        using(var firstEmpty=QQFavorites.Prepare(separate,newProfile,empty,default))
        {
            newProfile=firstEmpty.Commit(newProfile,new Storage(Path.Combine(root,"empty-settings")),true);
            Check(firstEmpty.Added==0 && !Directory.EnumerateFileSystemEntries(separate).Any(),
                "empty cache remembers its source without producing a blank series");
        }
        var manual=Dir(separate,QQFavorites.SeriesName);
        File.Copy(gif,Path.Combine(empty,"later.jpg"));
        using(var late=QQFavorites.Prepare(separate,newProfile,empty,default))
            Check(late.Added==1 && late.Link.Name=="QQ 收藏 (2)" && !Directory.EnumerateFileSystemEntries(manual).Any(),
                "a manually created series after an empty scan is never taken over");
        CheckScroll();
        await PanelWindow.CheckQQFlow(root,png,gif);
    }

    static void CheckScroll()
    {
        var start=new ScrollTarget(10,11,800,801,-120,144);
        QQScroll Begin()=>new(start,0);
        var s=Begin();
        Check(s.Tick(600,start,true,false)==ScrollStep.Wait && s.Tick(700,start,false,false)==ScrollStep.Wait &&
              s.Tick(900,start,false,false)==ScrollStep.Wheel && s.Tick(1000,start,false,false)==ScrollStep.Wait,
              "scroll waits for shortcut release and paces movement");
        Check(s.Tick(1500,start,true,false)==ScrollStep.Wait && s.Tick(1700,start,true,false)==ScrollStep.Wait &&
              s.Tick(1750,start,false,false)==ScrollStep.Stop && Begin().Tick(4000,start,true,false)==ScrollStep.Stop,
              "hold modifier until stop chord arrives, no zoom and no accidental restart");
        Check(Begin().Tick(400,start with {X=-119},false,false)==ScrollStep.Stop &&
              Begin().Tick(400,start with {Y=145},false,false)==ScrollStep.Stop,"any cursor motion stops assistance");
        Check(Begin().Tick(400,null,false,false)==ScrollStep.Stop &&
              Begin().Tick(400,start with {Receiver=14},false,false)==ScrollStep.Stop &&
              Begin().Tick(400,start with {Foreground=18},false,false)==ScrollStep.Stop &&
              Begin().Tick(400,start with {ReceiverPid=999},false,false)==ScrollStep.Stop,
              "no wheel input after leaving QQ or switching controls");
        Check(Begin().Tick(400,start,false,true)==ScrollStep.Stop &&
              Begin().Tick(180000,start,false,false)==ScrollStep.TimeLimit,"interrupt and scroll timeout");
        var run=Begin();
        for(int i=0;i<QQScroll.MaxSteps;i++) run.Tick(400+i*QQScroll.Interval,start,false,false);
        Check(run.Steps==QQScroll.MaxSteps && run.Tick(169000,start,false,false)==ScrollStep.TimeLimit,"bounded scrolling");
        int coords=(int)Desktop.ScrollCoordinates(-32,-41);
        Check((short)(coords & 0xffff)==-32 && (short)(coords>>16)==-41 && unchecked((short)(Desktop.WheelDown>>16))==-120,
              "signed multi-monitor coordinates and a single downward wheel notch");
        Check(Desktop.VerifyWheelDelivery(), "one wheel message delivered only to the private test window");
    }
}

internal sealed partial class Desktop
{
    internal static bool VerifyWheelDelivery()
    {
        // A hidden, test-owned HWND exercises the real native transport without using
        // the foreground window, requesting focus or moving the system pointer.
        using var host = new HwndSource(new HwndSourceParameters("EmojiHubWheelCheck")
            { WindowStyle = unchecked((int)0x80000000), Width = 1, Height = 1 });
        int received = 0;
        nint Inspect(nint hwnd, int message, nint wp, nint lp, ref bool handled)
        {
            if (message != 0x020A) return 0;
            handled = true;
            if (hwnd == host.Handle && (short)(wp >> 16) == -120 && (wp & 65535) == 0 &&
                (short)lp == -45 && (short)(lp >> 16) == 108) received++;
            return 0;
        }
        host.AddHook(Inspect);
        return SendWheel(host.Handle, -45, 108) && received == 1;
    }
}
#endif
