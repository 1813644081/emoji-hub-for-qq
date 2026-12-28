using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Win=System.Windows.Forms;
using Microsoft.Win32;

namespace Kiku;
public partial class PanelWindow : Window
{
    readonly Storage store;
    readonly string data;
    readonly DispatcherTimer fileTimer=new(){Interval=TimeSpan.FromMilliseconds(420)};
    FileSystemWatcher? watcher;
    readonly List<StickerTile> recentTiles=new();
    readonly List<SeriesTile> avatars=new(), cards=new();
    List<Series> groups=new(), groupResults=new();
    List<Sticker> recents=new();
    Series? active;
    string? restoreId;
    bool gallery,searching,settingQuery,initial=true;
    int stripOffset,stripSlots=1,stripWheel;
    bool showRecents;
    int VisibleCount=>gallery?groupResults.Count:result.Count;
    readonly bool testing;
    readonly Button[] tabs;
    readonly List<StickerTile> tiles=new();
    readonly DispatcherTimer statusTimer=new(){Interval=TimeSpan.FromSeconds(3.5)};
    readonly DispatcherTimer queryTimer=new(){Interval=TimeSpan.FromMilliseconds(60)};
    readonly DispatcherTimer sizeTimer=new(){Interval=TimeSpan.FromMilliseconds(65)};
    readonly DispatcherTimer expiryTimer=new(){Interval=TimeSpan.FromSeconds(1)};
    Profile state;
    List<Sticker> items=new(), result=new();
    List<string> issues=new();
    Filter tab;
    int firstRow,cols=1,rows=1,cursor=-1,session,wheel,loadId;
    bool started,quitting,updating,loading,hotReady=true,busy,inDialog,composing,transferring;

    int boundShortcut;
    string ActiveKeys=>Hotkeys.Options[boundShortcut].Text;
    Hotkeys? hotkeys;
    Desktop? desktop;
    QQTarget? target;
    QQActivation? activation;
    Win.NotifyIcon? tray;
    System.Drawing.Icon? icon;
    CancellationTokenSource? loader;
    internal PanelWindow(Storage store,string data,bool testing)
    {
        this.store=store;this.data=data;this.testing=testing;
        state=store.Read();
        InitializeComponent();
        if(!testing)
        {
            var work=SystemParameters.WorkArea;
            Width=Math.Max(MinWidth,Math.Min(Width,work.Width-16));
            Height=Math.Max(MinHeight,Math.Min(Height,work.Height-16));
        }
        tabs=new[]{AllTab,StarTab,RecentTab};
        messageTimer.Tick+=(_,_)=>{messageTimer.Stop();MessageBar.Visibility=Visibility.Collapsed;};
        statusTimer.Tick+=(_,_)=>DefaultStatus();
        queryTimer.Tick+=(_,_)=>FilterNow();
        sizeTimer.Tick+=(_,_)=>Reflow();
        fileTimer.Tick+=(_,_)=>{fileTimer.Stop();if(busy||inDialog||qqWorking){fileTimer.Start();return;}if(!quitting)_=Reload(false);};
        expiryTimer.Tick+=(_,_)=>{if(target!=null&&!PasteGuard.Eligible(target,true,Environment.TickCount64))DropTarget();};
        TextCompositionManager.AddPreviewTextInputStartHandler(Search,(_,_)=>composing=true);
        TextCompositionManager.AddPreviewTextInputHandler(Search,(_,_)=>composing=false);
        Search.LostKeyboardFocus+=(_,_)=>composing=false;
        Deactivated+=(_,_)=>{if(!transferring && target!=null)DropTarget();};
        StateChanged+=(_,_)=>{if(WindowState==WindowState.Minimized){WindowState=WindowState.Normal;CollapsePanel();}};
        IsVisibleChanged+=(_,_)=>{if(!IsVisible)foreach(var tile in tiles.Concat(recentTiles))tile.StopMotion();};
    }
    internal void ShowPanel()
    {
        var opening=state.PasteInQQ?Desktop.Capture():null;
        Show();Start(opening);
    }
    internal void Start(QQTarget? opening=null)
    {
        if(!testing)
        {
            desktop=new(new WindowInteropHelper(this).Handle);
            hotkeys=new(this,FromKey,ToggleQQScroll);
            AttachTray();Watch();
        }
        started=true;ConfigureActivation();
        if(opening!=null)UsePreviousFocus(opening);
        RegisterShortcut();Reflow();_ = Reload();
        InitializeQQImport();
        if(!testing){Activate();FocusQuery(true);}
    }
    void AttachTray()
    {
        using var input=Application.GetResourceStream(new Uri("icon.ico",UriKind.Relative))!.Stream;
        icon=new System.Drawing.Icon(input,32,32);
        tray=new Win.NotifyIcon{Icon=icon,Text="表情快发"};
        var menu=new Win.ContextMenuStrip();
        menu.Items.Add("打开表情快发",null,(_,_)=>Dispatcher.InvokeAsync(()=>OpenFrom(null)));
        menu.Items.Add("设置与文件夹",null,(_,_)=>Dispatcher.InvokeAsync(()=>{OpenFrom(null);OpenOptions();}));
        menu.Items.Add("退出",null,(_,_)=>Dispatcher.InvokeAsync(ExitApp));
        tray.ContextMenuStrip=menu;
        tray.MouseClick+=(_,e)=>{if(e.Button==Win.MouseButtons.Left)Dispatcher.InvokeAsync(()=>OpenFrom(null));};
        tray.Visible=true;
    }
    void RegisterShortcut()
    {
        boundShortcut=state.Hotkey;
        hotReady=hotkeys?.Set(boundShortcut)??true;
        if(!hotReady&&boundShortcut==0&&hotkeys!=null&&hotkeys.Set(1))
        {
            boundShortcut=1;hotReady=true;
        }
        var hot=hotReady?ActiveKeys:"快捷键已被占用";
        MoreBtn.ToolTip="新建系列、添加表情、导入导出和设置   ·   "+hot;
        if(tray!=null)tray.Text="表情快发  ·  "+hot;
        DefaultStatus();
    }
    void FocusQuery(bool selectAll)
    {
        Dispatcher.InvokeAsync(()=>{
            if(!IsVisible||inDialog)return;
            Search.Focus();Keyboard.Focus(Search);if(selectAll)Search.SelectAll();
        },DispatcherPriority.Input);
    }
    void ConfigureActivation()
    {
        if(testing||quitting)return;
        if(!state.PasteInQQ)
        {
            activation?.Dispose();activation=null;
            if(target!=null)DropTarget();
            return;
        }
        activation??=new QQActivation(new WindowInteropHelper(this).Handle,UsePreviousFocus,()=>{
            if(started&&IsVisible&&!inDialog&&!busy&&!quitting&&!loading&&!statusTimer.IsEnabled)DefaultStatus();
        });
    }
    void UsePreviousFocus(QQTarget previous)
    {
        if(!started||inDialog||busy||quitting||transferring||target!=null||
           !PasteGuard.Eligible(previous,state.PasteInQQ,Environment.TickCount64))return;
        session++;
        target=previous;
        expiryTimer.Start();
        DefaultStatus();
    }
    void FromKey(QQTarget? t)
    {
        if(inDialog||quitting||busy)return;
        if(IsVisible&&IsActive){CollapsePanel();return;}
        OpenFrom(t);
    }
    internal void OpenFrom(QQTarget? t)
    {
        if(inDialog||quitting||busy)return;
        var focus=state.PasteInQQ ? t??activation?.BeforeOpen() : null;
        session++;target=focus;cursor=-1;
        expiryTimer.Stop();if(target!=null)expiryTimer.Start();
        WindowState=WindowState.Normal;
        if(!IsVisible)Show();
        if(t!=null)Desktop.Place(this,t);
        Activate();FocusQuery(true);DefaultStatus();Paint();
    }
    void DropTarget(){session++;target=null;expiryTimer.Stop();DefaultStatus();}
    void CollapsePanel()
    {
        if(inDialog)return;
        DropTarget();
        if(tray!=null)Hide();else if(!testing)ExitApp();
    }
    void ExitApp()
    {
        if(quitting)return;
        if(qqWorking){exitAfterQQ=true;qqCancellation?.Cancel();return;}
        if(inDialog)return;
        quitting=true;session++;
        CloseQQImport();
        watcher?.Dispose();watcher=null;fileTimer.Stop();
        foreach(var t in recentTiles)t.Release();foreach(var icon in avatars.Concat(cards))icon.Release();
        loader?.Cancel();messageTimer.Stop();statusTimer.Stop();queryTimer.Stop();sizeTimer.Stop();expiryTimer.Stop();
        foreach(var tile in tiles)tile.Release();
        activation?.Dispose();activation=null;
        hotkeys?.Dispose();hotkeys=null;
        if(tray!=null){tray.Visible=false;tray.ContextMenuStrip?.Dispose();tray.Dispose();tray=null;}
        icon?.Dispose();if(!testing)Application.Current.Shutdown();
    }
    void Leaving(object? sender,CancelEventArgs e)
    {
        if(quitting||testing)return;
        e.Cancel=true;CollapsePanel();
    }
    void HideButton(object sender,RoutedEventArgs e)=>CollapsePanel();
    void HeaderDrag(object sender,MouseButtonEventArgs e)
    {
        if(QueryBox.IsMouseOver)return;
        if(e.ChangedButton!=MouseButton.Left||e.Handled)return;
        if(e.ClickCount==2)WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
        else if(Mouse.LeftButton==MouseButtonState.Pressed)DragMove();
    }
    Brush BrushOf(string name)=>(Brush)FindResource(name);
    void Notice(string s,bool warning=false,bool hold=false)
    {
        statusTimer.Stop();Status.Text=s;Status.ToolTip=s;
        Status.Foreground=BrushOf(warning?"Berry":"Muted");
        if(!hold)statusTimer.Start();
    }
    bool CanPutInQQ=>PasteGuard.Eligible(target,state.PasteInQQ,Environment.TickCount64)
        || (state.PasteInQQ&&activation?.ReturningFromQQ()==true);
    void HoverStatus(Sticker? item)
    {
        if(statusTimer.IsEnabled||loading||quitting||!started||!hotReady||issues.Count!=0||store.Warning!=null)return;
        if(CanPutInQQ){DefaultStatus();return;}
        if(item==null){DefaultStatus();return;}
        string extra=state.Notes.GetValueOrDefault(item.Id,"");
        string caption=(item.Gif?"GIF   ·   ":"")+(active==null?item.Source+"   ·   ":"")+item.Caption;
        Notice(caption+(string.IsNullOrWhiteSpace(extra)?"":"   ·   "+extra),false,true);
    }
    void DefaultStatus()
    {
        if(CanPutInQQ)
        {
            Notice("点图放入 QQ 输入框",false,true);
            Status.Foreground=BrushOf("Berry");
            Status.ToolTip="单击表情放入刚才的 QQ 输入框，由你确认发送。右键可选「只复制原文件」。";
            return;
        }
        if(!hotReady){Notice("快捷键被占用，请在设置中更换",true,true);return;}
        if(store.Warning!=null){Notice(store.Warning,true,true);return;}
        if(issues.Count>0){Notice(issues[0],true,true);return;}
        Notice((boundShortcut!=state.Hotkey?"临时使用 "+ActiveKeys+"   ·   ":"")+"点图复制",false,true);
        if(state.PasteInQQ)Status.ToolTip="先点击 QQ 聊天输入框，再点这里的表情即可自动放入。";
        if(boundShortcut!=state.Hotkey)Status.ToolTip="首选的 "+Hotkeys.Options[state.Hotkey].Text+" 已被占用，当前使用 "+ActiveKeys+"。可以在设置中更换。";
    }
    bool Save(){var ok=store.Write(state);if(!ok)DefaultStatus();return ok;}
    void Watch()
    {
        watcher?.Dispose();watcher=null;
        if(!Directory.Exists(data))return;
        try
        {
            var fs=new FileSystemWatcher(data){IncludeSubdirectories=true,NotifyFilter=NotifyFilters.DirectoryName|NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size,InternalBufferSize=32768};
            void Changed(object? _,FileSystemEventArgs ev)=>QueueRefresh();
            fs.Changed+=Changed;fs.Created+=Changed;fs.Deleted+=Changed;fs.Renamed+=(_,_)=>QueueRefresh();
            fs.Error+=(_,_)=>QueueRefresh();watcher=fs;fs.EnableRaisingEvents=true;
        }
        catch(Exception){watcher?.Dispose();watcher=null;}
    }
    int queued;
    void QueueRefresh()
    {
        if(quitting||Interlocked.Exchange(ref queued,1)!=0)return;
        Dispatcher.InvokeAsync(()=>{Interlocked.Exchange(ref queued,0);if(quitting)return;fileTimer.Stop();fileTimer.Start();});
    }
    async Task Reload(bool manual=true)
    {
        loader?.Cancel();loader?.Dispose();loader=new();var token=loader.Token;
        int id=++loadId;loading=true;
        if(manual)
        {
            fileTimer.Stop();Previews.Clear(true);
            if(!testing&&watcher==null)Watch();
        }
        if(initial){FilterNow();Notice("正在读取表情…",false,true);}
        try
        {
            var extras=state.Folders.ToArray();var pins=state.PinnedSeries.ToArray();var info=state.Info();
            var scan=await Task.Run(()=>Library.Scan(data,extras,pins,token,info),token);
            if(token.IsCancellationRequested||quitting||id!=loadId)return;
            var current=restoreId??(initial?state.LastSeries:active?.Id);
            restoreId=null;
            items=scan.Items;issues=scan.Issues;
            groups=Library.Ordered(scan.Sets,state.PinnedSeries);
            active=groups.FirstOrDefault(g=>Profile.Case.Equals(g.Id,current));
            if(initial&&string.IsNullOrEmpty(current)&&groups.Count>0)active=groups[0];
            if(active!=null)tab=Filter.All;
            if(!manual)Previews.Clear();
            foreach(var t in tiles.Concat(recentTiles))t.Release();
            foreach(var v in avatars.Concat(cards))v.Release();
        }
        catch(OperationCanceledException){return;}
        catch(Exception ex){issues=new(){"读取失败  "+ex.GetBaseException().Message};}
        finally
        {
            if(id==loadId&&!quitting)
            {
                loading=false;bool first=initial;initial=false;
                FilterNow(!first);LayoutStrip(true);
                if(manual||!statusTimer.IsEnabled)DefaultStatus();
            }
        }
    }
    void Refresh(object sender,RoutedEventArgs e)=>_=Reload();
    void SelectTab(object sender,RoutedEventArgs e)=>Select((Filter)int.Parse((string)((Button)sender).Tag));
    void Select(Filter value)
    {
        gallery=false;searching=false;SetQuery("");tab=value;active=null;
        if(state.LastSeries!=""&&state.LastSeries!="*"){state.LastSeries="*";Save();}
        FilterNow();DefaultStatus();FocusQuery(false);
    }
    void SetQuery(string value)
    {
        queryTimer.Stop();settingQuery=true;Search.Text=value;settingQuery=false;
    }
    void QueryChanged(object sender,TextChangedEventArgs e)
    {
        if(!started||settingQuery)return;
        if(!gallery && !searching && Search.Text.Length>0){searching=true;Header();}
        Prompt.Visibility=Search.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        cursor=-1;queryTimer.Stop();queryTimer.Start();
    }
    void EnterSearch(string text="")
    {
        gallery=false;searching=true;SetQuery(text);FilterNow();FocusQuery(true);
    }
    void ClickSearch(object sender,RoutedEventArgs e){if(searching)ExitSearch();else EnterSearch();}
    void ExitSearch()
    {
        gallery=false;searching=false;SetQuery("");FilterNow();DefaultStatus();LayoutStrip(true);FocusQuery(false);
    }
    void ClearQuery(object sender,RoutedEventArgs e)
    {
        if(Search.Text.Length==0)ExitSearch();
        else {SetQuery("");FilterNow();FocusQuery(true);}
    }
    void ClickIndex(object sender,RoutedEventArgs e)=>ToggleIndex();
    void ToggleIndex()
    {
        if(gallery){ExitSearch();return;}
        gallery=true;searching=false;SetQuery("");FilterNow();FocusQuery(true);
    }
    void FilterNow(bool preserve=false)
    {
        if(!started)return;
        queryTimer.Stop();
        if(gallery){groupResults=Library.FindSeries(groups,Search.Text);result=new();}
        else if(searching)result=Library.Find(items,state,Search.Text,Filter.All,null);
        else if(active!=null)result=active.Pictures;
        else result=Library.Find(items,state,"",tab,null);
        if(!preserve){firstRow=0;cursor=-1;}else cursor=Math.Min(cursor,VisibleCount-1);
        recents=Library.Find(items,state,"",Filter.Recent,null);
        Header();LayoutStrip(false);Reflow();
    }
    void Header()
    {
        bool prompt=searching||gallery;
        QueryBox.Opacity=prompt?1:0;QueryBox.IsHitTestVisible=prompt;
        MainTitle.Visibility=prompt?Visibility.Collapsed:Visibility.Visible;
        Prompt.Text=gallery?"搜索系列名、别名或关键词":"搜索所有表情、系列或关键词";
        Prompt.Visibility=Search.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        QueryCount.Text=gallery?groupResults.Count.ToString("N0")+" 个系列":result.Count.ToString("N0")+" 张";
        var isHome=!prompt&&active==null&&tab==Filter.All;
        showRecents=isHome&&recents.Count>0&&CanvasRoot.ActualHeight>=370;
        RecentArea.Visibility=showRecents?Visibility.Visible:Visibility.Collapsed;
        GalleryGrid.Visibility=gallery?Visibility.Visible:Visibility.Collapsed;
        ContentGrid.Opacity=gallery?0:1;ContentGrid.IsHitTestVisible=!gallery;
        Section.Text=active?.Name??(tab switch{Filter.Stars=>"收藏表情",Filter.Recent=>"最近表情",_=>showRecents?"最近表情":"全部表情"});
        Section.ToolTip=Section.Text;
        double w=CanvasRoot.ActualWidth;
        QQImportBtn.Visibility=w>=540?Visibility.Visible:Visibility.Collapsed;
        Section.MaxWidth=Math.Clamp(Math.Min(w*.36,w-(w>=540?390:358)),76,305);
        Count.Text=(showRecents?recents.Count:result.Count).ToString("N0");
        AllCount.Text=items.Count.ToString("N0");
        PinBtn.Visibility=EditBtn.Visibility=active!=null?Visibility.Visible:Visibility.Collapsed;
        EditBtn.IsEnabled=!loading;
        bool pinned=active!=null&&state.PinnedSeries.Contains(active.Id,Profile.Case);
        PinBtn.Foreground=pinned?Brushes.RoyalBlue:BrushOf("Muted");
        PinBtn.Content=pinned?"\uE840":"\uE718";PinBtn.ToolTip=pinned?"取消置顶":"置顶这个系列";
        FolderBtn.ToolTip=active!=null&&!prompt?"打开「"+active.Name+"」文件夹":"打开 data 文件夹";
        for(int i=0;i<tabs.Length;i++)Mark(tabs[i],!prompt&&active==null&&(int)tab==i);
        Mark(SearchBtn,searching);Mark(ShowIndex,gallery);
    }
    void Mark(Button key,bool on)
    {
        key.Background=on?BrushOf("Tint"):Brushes.Transparent;key.Foreground=on?BrushOf("Ink"):SeriesTile.ColorOf("#555C65");
    }
    void AreaChanged(object sender,SizeChangedEventArgs e)
    {
        if(!started)return;
        if(tiles.Count==0&&ContentGrid.ActualWidth>0)Reflow();
        else {sizeTimer.Stop();sizeTimer.Start();}
    }
    StickerTile CreateTile()
    {
        var tile=new StickerTile();
        tile.SelectItem+=s=>_ = Pick(s,false);
        tile.StarItem+=ToggleStar;tile.ShowMenu+=CardMenu;tile.Drag+=DragFile;tile.Hover+=HoverStatus;
        return tile;
    }
    static void ResizePool<T>(List<T> list,Panel host,int count,Func<T> create,Action<T> release) where T:UIElement
    {
        while(list.Count<count){var tile=create();list.Add(tile);host.Children.Add(tile);}
        while(list.Count>count){var old=list[^1];release(old);list.RemoveAt(list.Count-1);host.Children.Remove(old);}
    }
    void Reflow()
    {
        sizeTimer.Stop();Header();
        var width=ContentGrid.ActualWidth;var height=ContentGrid.ActualHeight;
        if(width<1||height<1){Paint();return;}
        bool atEnd=firstRow>0&&firstRow==MaxRow;
        int position=firstRow*cols;
        int size=state.Size;
        double cell=gallery?102:new[]{76.0,101.0,131.0}[size];
        cols=Math.Clamp((int)Math.Floor((width+2)/cell),2,22);
        double desired=gallery?104:width/cols*.875;
        rows=Math.Clamp((int)Math.Floor((height+6)/desired),1,16);
        if(!gallery&&height/rows>width/cols*1.21)rows++;
        firstRow=atEnd?MaxRow:position/cols;
        ContentGrid.Columns=GalleryGrid.Columns=cols;ContentGrid.Rows=GalleryGrid.Rows=rows;
        ResizePool(tiles,ContentGrid,gallery?0:cols*rows,CreateTile,t=>t.Release());
        ResizePool(cards,GalleryGrid,gallery?cols*rows:0,()=>NewIcon(true),t=>t.Release());
        int recentSlots=Math.Clamp((int)(width/77),4,22);
        RecentGrid.Columns=recentSlots;
        ResizePool(recentTiles,RecentGrid,showRecents?recentSlots:0,CreateTile,t=>t.Release());
        LayoutStrip(false);
        if(cursor>=0)ShowCursor();else Paint();
    }
    int MaxRow=>Math.Max(0,(VisibleCount+cols-1)/cols-rows);
    void Paint()
    {
        if(!started)return;
        int max=MaxRow;
        firstRow=Math.Clamp(firstRow,0,max);
        updating=true;Reader.Maximum=max;
        Reader.ViewportSize=Math.Max(rows,max*34.0/Math.Max(60,ContentGrid.ActualHeight-42));
        Reader.LargeChange=rows;Reader.Value=firstRow;
        Reader.Visibility=max>0?Visibility.Visible:Visibility.Hidden;updating=false;
        int begin=firstRow*cols;var favored=new HashSet<string>(state.Favorites,Profile.Case);
        void Bind(StickerTile tile,int at,List<Sticker> from,bool recent)
        {
            if(at>=from.Count){tile.Release();tile.Visibility=Visibility.Hidden;return;}
            var s=from[at];tile.Bind(s,favored.Contains(s.Id),!recent&&at==cursor,state.PreviewGifs,state.Notes.GetValueOrDefault(s.Id,""),state.Size);
        }
        for(int i=0;i<recentTiles.Count;i++)Bind(recentTiles[i],i,recents,true);
        for(int i=0;i<tiles.Count;i++)Bind(tiles[i],begin+i,result,false);
        for(int i=0;i<cards.Count;i++)
        {
            int index=i+begin;
            if(index>=groupResults.Count){cards[i].Release();continue;}
            var g=groupResults[index];cards[i].Bind(g,false,state.PinnedSeries.Contains(g.Id,Profile.Case),index==cursor);
        }
        EmptyPanel.Visibility=VisibleCount==0?Visibility.Visible:Visibility.Collapsed;
        if(VisibleCount>0)return;
        EmptyImport.Visibility=!loading&&items.Count==0&&!searching&&!gallery&&tab==Filter.All?Visibility.Visible:Visibility.Collapsed;
        EmptyButton.Visibility=loading?Visibility.Collapsed:Visibility.Visible;
        bool emptySeries=active!=null&&!searching&&!gallery;
        bool friends=emptySeries&&Profile.Case.Equals(active!.Id,state.InboxId);
        EmptyIcon.Text=gallery||searching?"\uE721":emptySeries?"\uE8B9":tab==Filter.Stars?"\uEB51":tab==Filter.Recent?"\uE81C":"\uE8B7";
        EmptyButton.Content=gallery||searching?"返回":friends?"保存剪贴板表情…":
            emptySeries?"添加表情图片…":tab!=Filter.All?"查看全部表情":groups.Count==0?"新建系列…":"添加表情图片…";
        (EmptyTitle.Text,EmptyNote.Text)=loading?("正在读取表情…",""):
            gallery&&groups.Count==0?("还没有系列","按 Ctrl + N 新建系列，或拖入一张图片开始。"):
            gallery?("没有匹配的系列","可以试试更短的系列名。"):
            searching?("没有匹配的表情","试试其他关键词，或按 Esc 返回。"):
            friends?("把表情拖到这里","也可以在 QQ 里复制表情，再回到面板按 Ctrl + V。"):
            emptySeries?("这个系列还没有表情","拖入表情并选择这个系列，或按 Ctrl + V 添加。\n点击标题旁的铅笔可更换封面。"):
            tab==Filter.Stars?("还没有收藏","右键点击表情，选择「加入收藏」。"):
            tab==Filter.Recent?("还没有使用记录","用过的表情会出现在这里。"):

            groups.Count==0?("添加第一个系列","拖入图片或按 Ctrl + V，可选择已有系列或新建。\n也可以拖入 ZIP 导入整个系列。"):
            ("还没有可用表情","拖入图片，选择要保存到的系列。");
    }
    void EmptyAction(object sender,RoutedEventArgs e)
    {
        if(gallery||searching)ExitSearch();
        else if(Profile.Case.Equals(active?.Id,state.InboxId))PasteFriend(true);
        else if(active!=null)AddImageFiles(active);
        else if(tab!=Filter.All)Select(Filter.All);
        else if(groups.Count==0)_=SeriesDialogFlow();
        else AddImageFiles();
    }
    void ScrollRows(int n){cursor=-1;firstRow=Math.Clamp(firstRow+n,0,MaxRow);Paint();}
    void ScrollWheel(object sender,MouseWheelEventArgs e)
    {
        if(DockArea.IsMouseOver)
        {
            stripWheel+=e.Delta;int lines=stripWheel/120;stripWheel%=120;
            if(lines!=0)ShiftStrip(-lines);e.Handled=true;return;
        }
        if(Keyboard.Modifiers==ModifierKeys.Control&&!gallery){int sz=Math.Clamp(state.Size+Math.Sign(e.Delta),0,2);if(sz!=state.Size){state.Size=sz;Save();Reflow();}}
        else{wheel+=e.Delta;int lines=wheel/120;wheel%=120;if(lines!=0)ScrollRows(-lines);}
        e.Handled=true;
    }
    void Scrolled(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(updating||!started)return;
        int next=(int)Math.Round(e.NewValue);if(next!=firstRow){firstRow=next;cursor=-1;Paint();}
    }
    void ShowCursor()
    {
        if(VisibleCount==0){cursor=-1;Paint();return;}
        cursor=Math.Clamp(cursor,0,VisibleCount-1);
        var row=cursor/cols;if(row<firstRow)firstRow=row;else if(row>=firstRow+rows)firstRow=row-rows+1;Paint();
    }
}
