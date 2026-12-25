using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
namespace Kiku;
public partial class PanelWindow
{
    void KeyDownPreview(object sender,KeyEventArgs e)
    {
        if(!started||inDialog||busy||e.Key is Key.ImeProcessed or Key.DeadCharProcessed or Key.System)return;
        var mod=Keyboard.Modifiers;
        if(composing){if(e.Key==Key.Escape)composing=false;return;}
        if(e.Key==Key.Escape)
        {
            if(gallery||searching)ClearQuery(this,e);else CollapsePanel();
            e.Handled=true;return;
        }
        if(e.Key==Key.Tab && (mod==ModifierKeys.Control||mod==(ModifierKeys.Control|ModifierKeys.Shift)))
        {
            NextSeries(mod==ModifierKeys.Control?1:-1);e.Handled=true;return;
        }
        if(mod==ModifierKeys.Control)
        {
            if(e.Key==Key.V){e.Handled=e.IsRepeat||PasteFriend();return;}
            if(e.Key==Key.J){e.Handled=true;if(!e.IsRepeat)_=ShowFriends();return;}
            if(e.Key==Key.F){if(!gallery&&!searching)EnterSearch();else FocusQuery(true);e.Handled=true;return;}
            if(e.Key==Key.G){ToggleIndex();e.Handled=true;return;}
            if(e.Key is Key.I or Key.E){e.Handled=true;if(!e.IsRepeat)_=Share(e.Key==Key.I);return;}
            if(e.Key==Key.OemComma){OpenOptions();e.Handled=true;return;}
            if(e.Key is >=Key.D1 and <=Key.D3){Select((Filter)(e.Key-Key.D1));e.Handled=true;return;}
            if(e.Key==Key.D&&cursor>=0&&cursor<VisibleCount){if(gallery)Pin(groupResults[cursor]);else ToggleStar(result[cursor]);e.Handled=true;return;}
            if(e.Key==Key.O){AddFolder(this,e);e.Handled=true;return;}
            if(e.Key==Key.Home||e.Key==Key.End){cursor=e.Key==Key.Home?0:VisibleCount-1;ShowCursor();e.Handled=true;return;}
        }
        if(mod!=ModifierKeys.None)return;
        if(e.Key==Key.F5){_=Reload();e.Handled=true;return;}
        if(e.Key is Key.PageUp or Key.PageDown){ScrollRows(e.Key==Key.PageUp?-rows:rows);e.Handled=true;return;}
        if(queryTimer.IsEnabled)FilterNow();
        if(VisibleCount==0)return;
        if(e.Key==Key.Return)
        {
            e.Handled=true;
            if(!e.IsRepeat)
            {
                int n=cursor<0?firstRow*cols:cursor;
                if(gallery)ChooseSeries(groupResults[n]);else _=Pick(result[n],false);
            }
            return;
        }
        if(e.Key==Key.Down || e.Key==Key.Up || (cursor>=0&&e.Key is Key.Left or Key.Right))
        {
            if(cursor<0)cursor=firstRow*cols;
            else cursor+=e.Key switch{Key.Left=>-1,Key.Right=>1,Key.Up=>-cols,_=>cols};
            ShowCursor();e.Handled=true;return;
        }
        if(e.Key is Key.Home or Key.End){cursor=-1;Paint();}
    }
    void ToggleStar(Sticker s)
    {
        var set=state.Star(s.Id);
        if(Save())Notice(set?"已收藏   ·   "+s.Caption:"已取消收藏   ·   "+s.Caption);
        if(tab==Filter.Stars)FilterNow(true);else Paint();
    }
    async Task Pick(Sticker s,bool copyOnly)
    {
        if(busy||testing||quitting)return;
        if(!File.Exists(s.Path)){Notice("找不到原图，请按 F5 刷新",true);return;}
        busy=true;var token=session;var original=target;
        try
        {
            bool Same()=>!quitting&&token==session;
            var seq=await Desktop.Put(s.Path,Same);
            if(!Same())return;
            if(seq==null){Notice("复制失败，剪贴板可能正被占用，可拖动原图到 QQ",true);return;}
            state.Remember(s.Id);Save();
            if(tab==Filter.Recent||(active==null&&tab==Filter.All&&!gallery&&!searching))FilterNow(true);
            transferring=true;
            var outcome=await PasteGuard.Apply(desktop!,original,!copyOnly&&state.PasteInQQ,seq.Value,Same,Hide);
            if(!Same())return;
            if(outcome==PasteOutcome.HandedOff){DropTarget();return;}
            if(!IsVisible && tray!=null)
            {
                DropTarget();
                tray.ShowBalloonTip(2500,"表情快发",outcome==PasteOutcome.ClipboardChanged?"剪贴板有变化，已取消粘贴。":"未能确认 QQ 输入焦点。原图已复制，请在聊天框按 Ctrl+V。",System.Windows.Forms.ToolTipIcon.Info);
                return;
            }
            if(outcome!=PasteOutcome.Copied)DropTarget();
            Notice(outcome switch{
                PasteOutcome.ClipboardChanged=>"剪贴板有变化，已取消粘贴",
                PasteOutcome.ModifierDown=>"已复制，松开组合键后在 QQ 按 Ctrl+V",
                PasteOutcome.FocusLost or PasteOutcome.Failed=>"没有确认原 QQ 窗口，已改为复制，请在 QQ 按 Ctrl+V",
                _ when !copyOnly&&state.PasteInQQ=>"已复制 · 先点 QQ 输入框再选图可自动放入",
                _=>"已复制「"+s.Caption+"」原文件   ·   在聊天框按 Ctrl+V"
            },outcome!=PasteOutcome.Copied);
        }
        catch(Exception){DropTarget();Notice("操作未完成，可直接把表情拖进 QQ",true);}
        finally{transferring=false;busy=false;}
    }
    void DragFile(Sticker s)
    {
        if(testing||busy||!File.Exists(s.Path))return;
        DropTarget();
        try
        {
            draggingSticker=true;
            var effect=DragDrop.DoDragDrop(this,Desktop.ForFile(s.Path),DragDropEffects.Copy);
            if(effect.HasFlag(DragDropEffects.Copy)){state.Remember(s.Id);Save();if(tab==Filter.Recent||(active==null&&tab==Filter.All&&!gallery&&!searching))FilterNow(true);}
        }
        catch(Exception){Notice("无法拖动，可点图复制",true);}
        finally{draggingSticker=false;}
    }
    static MenuItem Entry(string title,Action action,bool selected=false)
    {
        var item=new MenuItem{Header=new TextBlock{Text=title,TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=360},IsChecked=selected,Padding=new Thickness(6,6,18,6)};
        item.Click+=(_,_)=>action();return item;
    }
    static ContextMenu Pop(FrameworkElement owner,bool byMouse)
        =>new(){PlacementTarget=owner,Placement=byMouse?PlacementMode.MousePoint:PlacementMode.Bottom,StaysOpen=false};
    void CardMenu(Sticker s,FrameworkElement sender)
    {
        var menu=Pop(sender,true);
        menu.Items.Add(Entry(state.Favorites.Contains(s.Id,Profile.Case)?"取消收藏":"加入收藏",()=>ToggleStar(s)));
        menu.Items.Add(Entry("只复制原文件",()=>_=Pick(s,true)));
        var group=groups.FirstOrDefault(g=>g.Pictures.Contains(s));
        if(group!=null&&(group!=active||searching))menu.Items.Add(Entry("查看系列「"+group.Name+"」",()=>ChooseSeries(group)));
        if(group!=null)menu.Items.Add(Entry(state.PinnedSeries.Contains(group.Id,Profile.Case)?"取消置顶系列":"置顶这个系列",()=>Pin(group)));
        if(group!=null)menu.Items.Add(Entry("导出所在系列为 ZIP…",()=>_=Share(false,preferred:group)));
        menu.Items.Add(Entry("搜索「"+s.Name+"」",()=>EnterSearch(s.Name)));
        menu.Items.Add(Entry("编辑搜索关键词…",()=>EditNote(s)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Entry("打开所在文件夹",()=>Reveal(s.Path)));
        menu.IsOpen=true;
    }
    void Reveal(string path)
    {
        DropTarget();
        try
        {
            var folder=Path.GetDirectoryName(path)!;
            if(Directory.Exists(folder))Process.Start(new ProcessStartInfo(folder){UseShellExecute=true});
        }
        catch{Notice("无法打开表情所在文件夹",true);}
    }
    void EditNote(Sticker s)
    {
        DropTarget();inDialog=true;
        try
        {
            var input=new TextBox{Text=state.Notes.GetValueOrDefault(s.Id,""),Padding=new Thickness(10,7,10,7),FontSize=14,MaxLength=180};
            var frame=new Border{Child=input,Background=Brushes.White,BorderBrush=BrushOf("Line"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(7),Margin=new Thickness(0,9,0,8)};
            var root=new StackPanel{Margin=new Thickness(20)};
            var dialog=new Window{Title="编辑搜索关键词",WindowStartupLocation=WindowStartupLocation.CenterOwner,Owner=this,Width=420,SizeToContent=SizeToContent.Height,Background=BrushOf("Paper"),FontFamily=FontFamily,FontSize=13,ShowInTaskbar=false,Content=root,ResizeMode=ResizeMode.NoResize};
            root.Children.Add(new TextBlock{Text=s.Name+"   ·   "+s.Caption,Style=(Style)FindResource("Title"),TextTrimming=TextTrimming.CharacterEllipsis});
            root.Children.Add(frame);
            root.Children.Add(new TextBlock{Text="多个关键词用空格分隔，原文件名保持不变",Style=(Style)FindResource("Note")});
            var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
            var cancel=new Button{Content="取消",IsCancel=true,Margin=new Thickness(0,0,8,0)};
            var confirm=new Button{Content="保存",IsDefault=true,Style=(Style)FindResource("Accent")};
            confirm.Click+=(_,_)=>dialog.DialogResult=true;
            row.Children.Add(cancel);row.Children.Add(confirm);root.Children.Add(row);
            dialog.ContentRendered+=(_,_)=>{input.Focus();input.SelectAll();};
            if(dialog.ShowDialog()!=true)return;
            if(string.IsNullOrWhiteSpace(input.Text))state.Notes.Remove(s.Id);else state.Notes[s.Id]=input.Text.Trim();
            if(Save())Notice("已保存搜索关键词");FilterNow(true);
        }
        finally{inDialog=false;FocusQuery(false);}
    }
    void AddFolder(object sender,RoutedEventArgs e)
    {
        if(inDialog||busy)return;
        DropTarget();inDialog=true;
        try
        {
            var picker=new OpenFolderDialog{Title="选择本地表情文件夹",Multiselect=true};
            if(picker.ShowDialog(this)!=true)return;
            int before=state.Folders.Count;
            foreach(var path in picker.FolderNames)
            {
                if(Library.ContainsFolder(data,path)||Library.ContainsFolder(path,data))continue;
                if(!state.Folders.Contains(path,Profile.Case)&&Directory.Exists(path)&&state.Folders.Count<250)state.Folders.Add(path);
            }
            if(before==state.Folders.Count){Notice("目录已包含在表情库中，请通过底栏选择系列");return;}
            restoreId="extra/"+Path.TrimEndingDirectorySeparator(state.Folders[^1]);state.LastSeries=restoreId;Save();gallery=false;searching=false;tab=Filter.All;SetQuery("");_=Reload();
        }
        finally{inDialog=false;FocusQuery(false);}
    }
    void Options(object sender,RoutedEventArgs e)=>OpenOptions();
    void OpenOptions()
    {
        if(inDialog||busy)return;
        DropTarget();inDialog=true;bool close=false;
        try
        {
            var dialog=new SettingsWindow(state,data,boundShortcut){Owner=this};
            if(dialog.ShowDialog()==true)
            {
                if(dialog.ExitRequested)close=true;
                else
                {
                    dialog.Apply(state);Save();ConfigureActivation();RegisterShortcut();Reflow();_=Reload();
                }
            }
        }
        finally{inDialog=false;if(close)ExitApp();else FocusQuery(false);}
    }
}
