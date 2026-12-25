using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using Microsoft.Win32;
namespace Kiku;
public partial class SettingsWindow:Window
{
    bool clear;
    public bool ExitRequested{get;private set;}
    readonly ObservableCollection<string> directories;
    readonly string data;
    internal SettingsWindow(Profile p,string folder,int? temporary=null)
    {
        InitializeComponent();
        Shortcut.ItemsSource=Hotkeys.Options.Select(x=>x.Text).ToArray();Shortcut.SelectedIndex=p.Hotkey;
        if(temporary.HasValue && temporary!=p.Hotkey){ShortcutLabel.Text="临时使用 "+Hotkeys.Options[temporary.Value].Text+"，首选为";}
        Scale.ItemsSource=new[]{"紧凑","标准","大图"};Scale.SelectedIndex=p.Size;
        AutoPaste.IsChecked=p.PasteInQQ;Motion.IsChecked=p.PreviewGifs;
        data=folder;PackPath.Text=folder;PackPath.ToolTip=folder;
        if(SystemParameters.WorkArea.Height>0)Height=Math.Max(MinHeight,Math.Min(Height,SystemParameters.WorkArea.Height-16));
        ClearBtn.IsEnabled=p.Recent.Count>0;
        directories=new(p.Folders);Folders.ItemsSource=directories;Folders.SelectionChanged+=(_,_)=>UpdateState();
        UpdateState();
    }
    void OpenData(object sender,RoutedEventArgs e)
    {
        try{if(Directory.Exists(data))System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(data){UseShellExecute=true});}
        catch(Exception){PackPath.Text="无法打开表情目录";}
    }
    void UpdateState()
    {
        NoExtra.Visibility=directories.Count>0?Visibility.Collapsed:Visibility.Visible;
        RemoveBtn.IsEnabled=Folders.SelectedItems.Count>0;
    }
    void Add(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFolderDialog{Title="添加本地表情文件夹",Multiselect=true};
        if(dialog.ShowDialog(this)!=true)return;
        foreach(var f in dialog.FolderNames)
            if(!Library.ContainsFolder(data,f)&&!Library.ContainsFolder(f,data)&&Directory.Exists(f)&&!directories.Contains(f,Profile.Case)&&directories.Count<250)directories.Add(f);
        UpdateState();
    }
    void Remove(object sender,RoutedEventArgs e)
    {
        foreach(var file in Folders.SelectedItems.Cast<string>().ToArray())directories.Remove(file);UpdateState();
    }
    void ClearRecent(object sender,RoutedEventArgs e){clear=true;ClearBtn.Content="保存后清空";ClearBtn.IsEnabled=false;}
    void OK(object sender,RoutedEventArgs e){DialogResult=true;}
    void Leave(object sender,RoutedEventArgs e){ExitRequested=true;DialogResult=true;}
    internal void Apply(Profile p)
    {
        p.Hotkey=Shortcut.SelectedIndex;p.Size=Scale.SelectedIndex;
        p.PasteInQQ=AutoPaste.IsChecked==true;p.PreviewGifs=Motion.IsChecked==true;
        p.Folders=directories.ToList();
        if(clear)p.Recent.Clear();p.Clean();
    }
}
