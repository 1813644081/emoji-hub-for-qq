using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace Kiku;

internal sealed partial class Profile
{
    public bool PasteInQQ { get; set; } = true;
    public bool PreviewGifs { get; set; } = true;
    public int Hotkey { get; set; }
    public PanelShortcut? CustomHotkey { get; set; }
    internal PanelShortcut PreferredShortcut => Hotkey == Hotkeys.Custom && CustomHotkey.HasValue
        ? CustomHotkey.Value : Hotkeys.Options[Hotkey];
    public int Size { get; set; } = 1;
    public List<string> Folders { get; set; } = new();
    public string LastSeries { get; set; } = "";
    public List<string> PinnedSeries { get; set; } = new();
    public List<string> Favorites { get; set; } = new();
    public List<string> Recent { get; set; } = new();
    public Dictionary<string,string> Notes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public static readonly StringComparer Case = StringComparer.OrdinalIgnoreCase;

    public void Clean()
    {
        Folders=(Folders??new()).Where(x=>!string.IsNullOrWhiteSpace(x) && Path.IsPathFullyQualified(x)).Distinct(Case).Take(250).ToList();
        Favorites=(Favorites??new()).Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct(Case).ToList();
        Recent=(Recent??new()).Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct(Case).Take(100).ToList();
        Notes=CleanMap(Notes);
        LastSeries??="";
        CleanSeries();
        PinnedSeries=(PinnedSeries??new()).Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct(Case).ToList();
        Size=Math.Clamp(Size,0,2);
        if(CustomHotkey is { } custom && (custom.TrayOnly || custom.Problem() != null)) CustomHotkey=null;
        if(Hotkey==Hotkeys.Custom && CustomHotkey==null)Hotkey=0;
        if(Hotkey<0 || Hotkey>Hotkeys.Custom)Hotkey=0;
    }
    public bool Pin(string key)
    {
        if(PinnedSeries.RemoveAll(x=>Case.Equals(x,key))>0)return false;
        PinnedSeries.Insert(0,key);
        return true;
    }
    public bool Star(string id)
    {
        if (Favorites.RemoveAll(x=>Case.Equals(x,id))>0) return false;
        Favorites.Insert(0,id); return true;
    }
    public void Remember(string id)
    {
        Recent.RemoveAll(x=>Case.Equals(x,id)); Recent.Insert(0,id);
        if(Recent.Count>100)Recent.RemoveRange(100,Recent.Count-100);
    }
}
internal sealed class Storage(string directory)
{
    private readonly string path=Path.Combine(directory,"偏好.json");
    public string? Warning {get;private set;}
    public Profile Read()
    {
        foreach(var p in new[]{path,path+".bak"})
        {
            if(!File.Exists(p))continue;
            try
            {
                var profile=JsonSerializer.Deserialize<Profile>(File.ReadAllText(p))??throw new FormatException();
                profile.Clean(); if(p!=path) Warning="配置异常，已从备份恢复";return profile;
            }
            catch(Exception){Warning="配置无法读取，已使用默认设置";}
        }
        return new();
    }
    public bool Write(Profile profile)
    {
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".new";
        bool created=false;
        try
        {
            Directory.CreateDirectory(directory);
            using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                created=true;
                JsonSerializer.Serialize(output,profile,new JsonSerializerOptions{WriteIndented=true, Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
            }
            if(File.Exists(path) && Warning==null) File.Replace(tmp,path,path+".bak");
            else File.Move(tmp,path,true);
            created=false;
            Warning=null;return true;
        }
        catch(Exception){Warning="无法保存偏好，请将程序放在可写文件夹";return false;}
        finally
        {
            if(created)try{File.Delete(tmp);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
internal record Person(string Name,string Terms,string Folder,string Work);
internal record Metadata(Dictionary<string,Person> People,Dictionary<string,string> Titles);
internal enum Filter { All, Stars, Recent }
internal sealed record Sticker(string Id,string Path,string Caption,string Name,string Work,string Search,string Main,string Source,string Format,string SeriesTags="")
{
    public bool Gif=>Format=="GIF";
    public string Tooltip=>Name+"   ·   "+Caption+(Work.Length>0?"\n"+Work:"");
}
internal sealed record Series(string Id,string Name,string Folder,string ContentPath,List<string> Covers,List<Sticker> Pictures,string Terms,bool InData)
{
    public string Label=>Name+"   ·   "+Pictures.Count.ToString("N0")+" 张";
    public string Initial=>System.Globalization.StringInfo.GetNextTextElement(Name).ToUpperInvariant();
    public IEnumerable<string> Icons=>Covers.Concat(Pictures.Take(1).Select(x=>x.Path));
}
internal record ScanResult(List<Series> Sets,List<Sticker> Items,List<string> Issues);
internal static partial class Library
{
    static readonly string[] Mood={"","收到 OK 好的 明白 知道 确认 了解 sd okk","笑 哈哈 开心 233 lol","喜欢 爱你 爱心 比心 love","问号 疑惑 啊 什么 不懂 困惑 ?","生气 愤怒 怒 气 鼓脸","难过 哭 伤心 委屈 呜 泪","开心 好耶 赞 棒 耶 庆祝 yes","盯 看 注视 偷看","晚安 睡 睡觉 困 休息 zzz","拜托 求求 请求 祈祷 求你","",""};
    static readonly Lazy<Metadata> Meta=new(()=>{
        using var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Kiku.catalog")!;
        return JsonSerializer.Deserialize<Metadata>(s)!;
    });
    [GeneratedRegex(@"^([0-9]{1,3})\s+(.+?)_(.+)$",RegexOptions.CultureInvariant)]
    private static partial Regex TitlePattern();
    [GeneratedRegex(@"^(\d{8}-\d{6}-\d{3})-[0-9a-fA-F]{12}(?:-\d+)?$",RegexOptions.CultureInvariant)]
    private static partial Regex CollectedPattern();
    public static string Fold(string s)=>s.Normalize(NormalizationForm.FormKC).ToLowerInvariant();

    static readonly Lazy<Dictionary<string,Person>> Names=new(()=>Meta.Value.People.Values
        .DistinctBy(p=>p.Name,Profile.Case).ToDictionary(p=>p.Name,p=>p,Profile.Case));
    [System.Runtime.InteropServices.DllImport("shlwapi.dll",ExactSpelling=true,CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int StrCmpLogicalW(string a,string b);
    internal static readonly IComparer<string> Natural=Comparer<string>.Create((a,b)=>{
        var byNumber=StrCmpLogicalW(a,b);return byNumber==0?StringComparer.Ordinal.Compare(a,b):byNumber;
    });
    internal static string SeriesTerms(string label)
    {
        var clean=Regex.Replace(label,@"^[0-9]+[ ._-]+","");
        if(!Names.Value.TryGetValue(clean,out var p))
            Names.Value.TryGetValue(Regex.Replace(clean,@"(?: \(\d+\))+$",""),out p);
        if(p!=null)return Fold(label+" "+p.Terms+" "+p.Work);
        return Fold(label);
    }
    internal static Sticker Make(string key,string name,string folderTerms,string file,string format,string seriesTags="")
    {
        string raw=Path.GetFileNameWithoutExtension(file);
        string title=raw, actor=name, work="", terms=folderTerms;
        var m=TitlePattern().Match(raw);
        if(m.Success&&Names.Value.TryGetValue(m.Groups[3].Value,out var person))
        {
            var idx=int.Parse(m.Groups[1].Value);
            actor=person.Name;work=person.Work;title=m.Groups[2].Value;
            int mood=actor=="圣诞琪露诺"&&idx<=2?(idx==1?0:1):idx;
            terms+=" "+person.Terms+" "+Meta.Value.Titles.GetValueOrDefault(title,"")+" "+
                (mood>=0&&mood<Mood.Length?Mood[mood]:"");
        }
        else if(CollectedPattern().Match(raw) is { Success:true } collected &&
                DateTime.TryParseExact(collected.Groups[1].Value,"yyyyMMdd-HHmmss-fff",CultureInfo.InvariantCulture,
                    DateTimeStyles.None,out var date))
            title=date.ToString("yyyy 年 M 月 d 日 HH:mm",CultureInfo.InvariantCulture)+" 收集";
        var main=Fold(actor+" "+title);
        var search=Fold(main+" "+actor+title+" "+terms+" "+raw+" "+format+(format=="GIF"?" 动图 animated":" 静图"));
        return new(key,file,title,actor,work,search,main,name,format,seriesTags);
    }
    internal static bool IsCover(string path)
    {
        string name=Path.GetFileName(path);
        return Profile.Case.Equals(name,"preview")||Profile.Case.Equals(Path.GetFileNameWithoutExtension(name),"preview");
    }
    static readonly EnumerationOptions One=new(){IgnoreInaccessible=true,AttributesToSkip=FileAttributes.System|FileAttributes.ReparsePoint,RecurseSubdirectories=false};
    static readonly EnumerationOptions Tree=new(){IgnoreInaccessible=true,AttributesToSkip=FileAttributes.System|FileAttributes.ReparsePoint,RecurseSubdirectories=true,MaxRecursionDepth=32};
    internal static bool ContainsFolder(string parent,string candidate)
    {
        var a=Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        var b=Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate));
        return Profile.Case.Equals(a,b)||b.StartsWith(a.EndsWith(Path.DirectorySeparatorChar)?a:a+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
    }
    internal static List<Series> Ordered(IEnumerable<Series> groups,IReadOnlyList<string> pins)
    {
        var priority=pins.Distinct(Profile.Case).Select((id,i)=>(id,i)).ToDictionary(x=>x.id,x=>x.i,Profile.Case);
        return groups.OrderBy(x=>priority.GetValueOrDefault(x.Id,int.MaxValue)).ThenBy(x=>x.InData?0:1)
            .ThenBy(x=>x.Name,Natural).ThenBy(x=>x.Id,Natural).ToList();
    }
    internal static ScanResult Scan(string data,string[] extras,string[] pins,CancellationToken token=default,SeriesInfo? info=null)
    {
        var sets=new List<Series>();var issues=new List<string>();
        var seen=new HashSet<string>(Profile.Case);
        var directories=new HashSet<string>(Profile.Case);
        void Add(string folder,bool inData)
        {
            token.ThrowIfCancellationRequested();
            if(!directories.Add(folder))return;
            var label=Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));if(label.Length==0)label=folder;
            var groupId=inData?"data/"+label:"extra/"+folder;
            var iconFiles=new List<string>();var images=new List<Sticker>();
            var src=Path.Combine(folder,"emotion");
            string terms=SeriesTerms(label);
            if(!inData && info?.Aliases.TryGetValue(groupId,out string? alias)==true)
            {
                label=alias;terms+=" "+SeriesTerms(alias);
            }
            string seriesTags=info?.Keywords.TryGetValue(groupId,out string? keywords)==true?Fold(keywords):"";
            if(seriesTags.Length>0)terms+=" "+seriesTags;
            try
            {
                if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)return;
                iconFiles=Directory.EnumerateFiles(folder,"*",One).Where(IsCover).OrderBy(f=>f,Natural).ToList();
                if(!inData&&!Directory.Exists(src))src=folder;
                if(Directory.Exists(src)&&(File.GetAttributes(src)&FileAttributes.ReparsePoint)==0)
                {
                    foreach(var file in Directory.EnumerateFiles(src,"*",Tree).OrderBy(f=>f,Natural))
                    {
                        token.ThrowIfCancellationRequested();
                        if(!inData&&IsCover(file)||!seen.Add(file))continue;
                        var format=Previews.Inspect(file);
                        if(format==null)continue;
                        var id=inData?groupId+"/emotion/"+Path.GetRelativePath(src,file).Replace('\\','/'):file;
                        images.Add(Make(id,label,terms,file,format,seriesTags));
                    }
                }
            }
            catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or ArgumentException)
            {issues.Add("无法完整读取 "+label);}
            sets.Add(new(groupId,label,folder,src,iconFiles,images,terms,inData));
        }
        try
        {
            if(Directory.Exists(data))
                foreach(var dir in Directory.EnumerateDirectories(data,"*",One).OrderBy(f=>f,Natural))Add(dir,true);
            else issues.Add("程序旁缺少 data 文件夹");
        }
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){issues.Add("无法读取 data 文件夹");}
        foreach(var path in extras)
        {
            try
            {
                if(ContainsFolder(data,path)||ContainsFolder(path,data))continue;
                if(Directory.Exists(path))Add(Path.TrimEndingDirectorySeparator(path),false);else issues.Add("找不到 "+path);
            }
            catch(Exception ex)when(ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException){issues.Add("额外文件夹不可用");}
        }
        var ordered=Ordered(sets,pins);
        return new(ordered,ordered.SelectMany(g=>g.Pictures).ToList(),issues);
    }
    internal static List<Series> FindSeries(List<Series> groups,string query)
    {
        var tokens=Keywords.Query(query);
        if(tokens.Length==0)return groups;
        return groups.Where(g=>tokens.All(t=>g.Terms.Contains(t,StringComparison.Ordinal))).ToList();
    }
    internal static List<Sticker> Find(IReadOnlyList<Sticker> items,Profile p,string query,Filter filter,string? source)
    {
        var tokens=Keywords.Query(query);
        IEnumerable<Sticker> seq=items;
        if(!string.IsNullOrEmpty(source))seq=seq.Where(x=>Profile.Case.Equals(x.Source,source));

        if(filter is Filter.Stars or Filter.Recent)
        {
            var ids=filter==Filter.Stars?p.Favorites:p.Recent;
            var pos=ids.Select((k,i)=>(k,i)).ToDictionary(v=>v.k,v=>v.i,Profile.Case);
            seq=seq.Where(x=>pos.ContainsKey(x.Id)).OrderBy(x=>pos[x.Id]);
        }
        if(tokens.Length>0)
        {
            seq=seq.Where(x=>{
                var note=p.Notes.TryGetValue(x.Id,out var n)&&!string.IsNullOrEmpty(n)?Fold(n):"";
                foreach(var t in tokens)
                {
                    if(note.Contains(t,StringComparison.Ordinal)||x.SeriesTags.Contains(t,StringComparison.Ordinal))continue;
                    if(t=="9" && x.Work.Length!=0)
                    {
                        if(!x.Search.Contains("琪露诺",StringComparison.Ordinal)&&!x.Main.Contains('9'))return false;
                    }
                    else if(!x.Search.Contains(t,StringComparison.Ordinal))return false;
                }
                return true;
            });
            // Put deliberately tagged stickers ahead of built-in mood/filename hits.
            // Do not reorder the user's favorites or history.
            if(filter==Filter.All)seq=seq.OrderByDescending(x=>{
                if(!p.Notes.TryGetValue(x.Id,out string? text)||string.IsNullOrEmpty(text))return 0;
                var note=Fold(text);
                var words=Keywords.Split(note);
                return tokens.Sum(t=>words.Contains(t,Profile.Case)?2:note.Contains(t,StringComparison.Ordinal)?1:0);
            }).ThenByDescending(x=>tokens.Count(t=>x.Main.Contains(t,StringComparison.Ordinal)));
        }
        return seq.ToList();
    }
}
