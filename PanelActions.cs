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
        if(qqWorking && QQProgress.IsVisible && e.Key==Key.Escape){CancelQQImport(sender,e);e.Handled=true;return;}
        if(!started||inDialog||busy||e.Key is Key.ImeProcessed or Key.DeadCharProcessed or Key.System)return;
        var mod=Keyboard.Modifiers;
        if(mod==(ModifierKeys.Control|ModifierKeys.Shift)&&e.Key==Key.I)
        {
            e.Handled=true;
            if(!e.IsRepeat)_=ImportQQ();
            return;
        }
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
            if(e.Key==Key.N){e.Handled=true;if(!e.IsRepeat)_=SeriesDialogFlow();return;}
            if(e.Key==Key.J){e.Handled=true;if(!e.IsRepeat)_=ShowFriends();return;}
            if(e.Key==Key.F){if(!searching)EnterSearch();else FocusQuery(true);e.Handled=true;return;}
            if(e.Key==Key.G){ToggleIndex();e.Handled=true;return;}
            if(e.Key is Key.I or Key.E){e.Handled=true;if(!e.IsRepeat)_=Share(e.Key==Key.I);return;}
            if(e.Key==Key.OemComma){OpenOptions();e.Handled=true;return;}
            if(e.Key is >=Key.D1 and <=Key.D3){Select((Filter)(e.Key-Key.D1));e.Handled=true;return;}
            if(e.Key==Key.D&&cursor>=0&&cursor<VisibleCount){if(gallery)Pin(groupResults[cursor]);else ToggleStar(result[cursor]);e.Handled=true;return;}
            if(e.Key==Key.O){AddFolder(this,e);e.Handled=true;return;}
            if(e.Key==Key.Home||e.Key==Key.End){cursor=e.Key==Key.Home?0:VisibleCount-1;ShowCursor();e.Handled=true;return;}
        }
        if(mod!=ModifierKeys.None)return;
        if(e.Key==Key.F2&&active!=null&&!gallery&&!searching){e.Handled=true;if(!e.IsRepeat)_=SeriesDialogFlow(edit:active);return;}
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
            localDrop=false;draggingSticker=true;
            var effect=DragDrop.DoDragDrop(this,Desktop.ForFile(s.Path),DragDropEffects.Copy);
            if(!localDrop&&effect.HasFlag(DragDropEffects.Copy)){state.Remember(s.Id);Save();if(tab==Filter.Recent||(active==null&&tab==Filter.All&&!gallery&&!searching))FilterNow(true);}
        }
        catch(Exception){Notice("无法拖动，可点图复制",true);}
        finally{draggingSticker=false;localDrop=false;DropBanner.Visibility=Visibility.Collapsed;}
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
        menu.Items.Add(Entry("设置自定义关键词…",()=>EditNote(s)));
        menu.Items.Add(Entry("只复制原文件",()=>_=Pick(s,true)));
        menu.Items.Add(Entry("复制到其他系列…",()=>{if(!AcceptPictures(Desktop.ForFile(s.Path)))FriendMessage("无法读取这张图，请刷新后重试",true);}));
        var group=groups.FirstOrDefault(g=>g.Pictures.Contains(s));
        if(group!=null)menu.Items.Add(Entry("设为系列封面…",()=>_=SeriesDialogFlow(edit:group,suggested:s.Path)));
        if(group!=null&&(group!=active||searching))menu.Items.Add(Entry("查看系列「"+group.Name+"」",()=>ChooseSeries(group)));
        if(group!=null)menu.Items.Add(Entry(state.PinnedSeries.Contains(group.Id,Profile.Case)?"取消置顶系列":"置顶这个系列",()=>Pin(group)));
        if(group!=null)menu.Items.Add(Entry("导出所在系列为 ZIP…",()=>_=Share(false,preferred:group)));
        menu.Items.Add(Entry("搜索「"+s.Name+"」",()=>EnterSearch(s.Name)));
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
    bool SaveStickerKeywords(Sticker sticker,string words)
    {
        var updated=state.Copy();
        updated.SetKeywords(sticker.Id,words);
        if(!store.Write(updated))return false;
        state=updated;
        return true;
    }
    void EditNote(Sticker s)
    {
        if(!CanShare)return;
        DropTarget();inDialog=true;
        try
        {
            var dialog=new KeywordWindow(s,state.Notes.GetValueOrDefault(s.Id,""),words=>SaveStickerKeywords(s,words)){Owner=this};
            if(dialog.ShowDialog()!=true)return;
            FilterNow(true);
            FriendMessage(state.Notes.ContainsKey(s.Id)?"已保存自定义关键词   ·   Ctrl + F 搜索":"已清空这张表情的关键词");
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
    string? SaveSettings(SettingsWindow dialog)
    {
        // Update the latest profile, including any background import that completed
        // while the settings dialog was open.
        var next=state.Copy();
        dialog.Apply(next);
        bool Write()=>store.Write(next);
        if(hotkeys!=null && (next.PreferredShortcut!=state.PreferredShortcut || dialog.ShortcutEdited))
        {
            var error=hotkeys.Change(next.PreferredShortcut,Write);
            if(error!=null)return error;
        }
        else if(!Write())return "无法保存设置，请检查程序目录的写入权限。";
        state=next;
        return null;
    }
    void OpenOptions()
    {
        if(inDialog||busy)return;
        DropTarget();inDialog=true;bool close=false;
        try
        {
            var dialog=new SettingsWindow(state,data,hotkeys,SaveSettings){Owner=this};
            if(dialog.ShowDialog()==true)
            {
                if(dialog.ExitRequested)close=true;
                else
                {
                    ConfigureActivation();RefreshShortcut();Reflow();_=Reload();
                }
            }
        }
        finally{inDialog=false;if(close)ExitApp();else FocusQuery(false);}
    }
}
