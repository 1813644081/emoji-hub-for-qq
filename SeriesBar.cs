using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
namespace Kiku;

public partial class PanelWindow
{
    SeriesTile NewIcon(bool large)
    {
        var tile=new SeriesTile((Style)FindResource(large?"Plain":"DockKey"),large);
        tile.Chosen+=ChooseSeries;tile.Actions+=SeriesMenu;
        return tile;
    }
    int LastStrip=>Math.Max(0,groups.Count-stripSlots);
    void DockSizeChanged(object sender,SizeChangedEventArgs e)
    {
        if(started)LayoutStrip(true);
    }
    void LayoutStrip(bool ensureActive)
    {
        if(!started)return;
        double w=Math.Max(MinWidth-2,CanvasRoot.ActualWidth);
        double space=w-2-12-45;
        double utility=Math.Clamp(space*.36,160,246);
        Tools.Width=Math.Floor(utility);
        double available=space-Tools.Width;
        double pitch=w>=610?66:55;
        int max=Math.Max(1,(int)(available/pitch));
        bool overflow=groups.Count>max;
        stripSlots=overflow?Math.Max(1,(int)((available-48)/pitch)):max;
        BackStrip.Visibility=ForwardStrip.Visibility=overflow?Visibility.Visible:Visibility.Collapsed;
        SeriesDock.Columns=stripSlots;
        stripOffset=Math.Clamp(stripOffset,0,LastStrip);
        if(ensureActive&&active!=null)
        {
            int index=groups.IndexOf(active);
            if(index>=0&&index<stripOffset)stripOffset=index;
            if(index>=stripOffset+stripSlots)stripOffset=Math.Clamp(index-stripSlots+1,0,LastStrip);
        }
        BackStrip.IsEnabled=stripOffset>0;
        ForwardStrip.IsEnabled=stripOffset<LastStrip;
        ResizePool(avatars,SeriesDock,Math.Min(stripSlots,groups.Count),()=>NewIcon(false),tile=>tile.Release());
        for(int j=0;j<avatars.Count;j++)
        {
            var g=groups[stripOffset+j];
            avatars[j].Bind(g,!gallery&&!searching&&ReferenceEquals(g,active),state.PinnedSeries.Contains(g.Id,Profile.Case));
        }
        ShowIndex.ToolTip="全部系列   ·   "+groups.Count.ToString("N0")+" 个    Ctrl+G";
    }
    void ShiftStrip(int n){stripOffset=Math.Clamp(stripOffset+n,0,LastStrip);LayoutStrip(false);}
    void PreviousStrip(object sender,RoutedEventArgs e)=>ShiftStrip(-stripSlots);
    void NextStrip(object sender,RoutedEventArgs e)=>ShiftStrip(stripSlots);
    void NextSeries(int delta)
    {
        if(groups.Count==0)return;
        int start=active==null?(delta>0?-1:0):groups.IndexOf(active);
        ChooseSeries(groups[(start+groups.Count+delta)%groups.Count]);
    }
    void ChooseSeries(Series value)
    {
        var group=groups.FirstOrDefault(g=>Profile.Case.Equals(g.Id,value.Id));if(group==null)return;
        gallery=false;searching=false;SetQuery("");tab=Filter.All;active=group;
        if(!Profile.Case.Equals(state.LastSeries,group.Id)){state.LastSeries=group.Id;Save();}
        FilterNow();LayoutStrip(true);DefaultStatus();FocusQuery(false);
    }
    void PinCurrent(object sender,RoutedEventArgs e){if(active!=null)Pin(active);}
    void Pin(Series group)
    {
        bool on=state.Pin(group.Id);
        groups=Library.Ordered(groups,state.PinnedSeries);items=groups.SelectMany(g=>g.Pictures).ToList();
        if(on)stripOffset=0;
        FilterNow(true);LayoutStrip(!on);if(Save())Notice(on?"已置顶「"+group.Name+"」":"已取消置顶");
    }
    void SeriesMenu(Series g,FrameworkElement owner)
    {
        var menu=Pop(owner,true);
        menu.Items.Add(Entry("打开「"+g.Name+"」",()=>ChooseSeries(g)));
        menu.Items.Add(Entry("编辑系列…",()=>_=SeriesDialogFlow(edit:g)));
        menu.Items.Add(Entry("新建系列…     Ctrl+N",()=>_=SeriesDialogFlow()));
        menu.Items.Add(Entry(state.PinnedSeries.Contains(g.Id,Profile.Case)?"取消置顶":"置顶系列",()=>Pin(g)));
        menu.Items.Add(new Separator());
        if(g.Pictures.Count>0)menu.Items.Add(Entry("导出此系列为 ZIP…",()=>_=Share(false,preferred:g)));
        menu.Items.Add(Entry("打开系列文件夹",()=>OpenFolder(g.Folder)));
        if(!Profile.Case.Equals(g.ContentPath,g.Folder)&&Directory.Exists(g.ContentPath))
            menu.Items.Add(Entry("打开 emotion 文件夹",()=>OpenFolder(g.ContentPath)));
        menu.IsOpen=true;
    }
    void OpenFolder(string path)
    {
        if(testing)return;DropTarget();
        try
        {
            if(!Directory.Exists(path)){Notice("文件夹已移动，请按 F5 刷新",true);return;}
            Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
        }
        catch(Exception){Notice("无法打开该文件夹",true);}
    }
    void OpenLocation(object sender,RoutedEventArgs e)=>OpenFolder(active!=null&&!gallery&&!searching?active.Folder:data);
    void MoreActions(object sender,RoutedEventArgs e)
    {
        var menu=Pop(MoreBtn,false);
        menu.Items.Add(Entry("添加表情图片…",()=>AddImageFiles()));
        menu.Items.Add(Entry("保存剪贴板表情…     Ctrl+V",()=>PasteFriend(true)));
        menu.Items.Add(Entry(state.InboxName+"     Ctrl+J",()=>_=ShowFriends()));
        menu.Items.Add(new Separator());
        menu.Items.Add(Entry("导入 QQ 收藏     Ctrl+Shift+I",()=>_=ImportQQ()));
        menu.Items.Add(Entry("QQ 收藏设置…",()=>_=ImportQQ(configure:true)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Entry("新建系列…     Ctrl+N",()=>_=SeriesDialogFlow()));
        if(active!=null&&!gallery&&!searching)menu.Items.Add(Entry("编辑当前系列…     F2",()=>_=SeriesDialogFlow(edit:active)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Entry("导入 ZIP 表情包…     Ctrl+I",()=>_=Share(true)));
        menu.Items.Add(Entry("导出 ZIP 表情包…     Ctrl+E",()=>_=Share(false)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Entry("全部系列     Ctrl+G",ToggleIndex));
        menu.Items.Add(Entry("打开 data 文件夹",()=>OpenFolder(data)));
        menu.Items.Add(Entry("添加其他文件夹…     Ctrl+O",()=>AddFolder(this,e)));
        menu.Items.Add(Entry("刷新表情     F5",()=>_=Reload()));
        menu.Items.Add(new Separator());
        menu.Items.Add(Entry("设置     "+(hotReady?ActiveKeys:"快捷键占用"),OpenOptions));
        menu.Items.Add(Entry("退出表情快发",ExitApp));
        menu.IsOpen=true;
    }
}
