#if VERIFY
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using static Kiku.Verification;

namespace Kiku;

public partial class PanelWindow
{
    internal static async Task CheckQQFlow(string root, string png, string gif)
    {
        string home = Path.Combine(root,"panel","Tencent Files");
        string src = QQImportChecks.Originals(home,"34567891");
        File.Copy(gif,Path.Combine(src,"01.jpg"));
        var data = Directory.CreateDirectory(Path.Combine(root,"panel","data")).FullName;
        var unrelated = FriendCollection.Ensure(data,"原来正在用");
        File.Copy(png,Path.Combine(unrelated,"old.png"));
        var window = new PanelWindow(new Storage(Path.Combine(root,"panel","settings")),data,true);
        window.TestQQRoots=[home];
        var body=(FrameworkElement)window.Content;
        window.Content=null;
        window.started=true;
        window.InitializeQQImport();
        try
        {
            await window.Reload();
            window.UsePreviousFocus(new QQTarget(12,100,36,Environment.TickCount64));
            await window.ImportQQ();
            Check(window.active?.Name=="QQ 收藏" && window.active.Pictures.Count==1 && window.target==null &&
                  window.MessageText.Text.Contains("新增 1") && !window.busy && !window.inDialog &&
                  window.QQProgress.Visibility==Visibility.Collapsed, "manual click opens the imported series and clears stale paste intent");
            await PackChecks.Render(body,670,425,Path.Combine(root,"QQ-import.png"));
            Check(window.QQImportBtn.IsVisible || window.QQImportBtn.Visibility==Visibility.Visible, "one-click import on normal panel");
            await PackChecks.Render(body,436,318,Path.Combine(root,"QQ-import-narrow.png"));
            Check(window.QQImportBtn.Visibility==Visibility.Collapsed, "narrow layout keeps status room");
            await window.ImportQQ();
            Check(window.MessageText.Text.Contains("没有新增") && window.state.QQImports.Single().Imported.Count==1,
                "repeat click tells the user nothing was added");
            window.TestQQAutomatic=true;
            await window.ImportQQ();
            window.TestQQAutomatic=null;
            var settings=new QQFavoritesWindow(window.state,data,[src],"Ctrl + Alt + I");
            var dialog=settings.Sheet;
            settings.Content=null;
            await PackChecks.Render(dialog,470,465,Path.Combine(root,"QQ-settings.png"));
            Check(settings.Automatic && settings.Folder==src && settings.Confirm.IsEnabled && settings.Destination.Text.Contains("已记录 1"),
                "QQ preferences display current source, series and auto switch");
            var choices=new QQFavoritesWindow(new(),data,[src,QQImportChecks.Originals(home,"98765432")],null);
            Check(!choices.Confirm.IsEnabled && choices.Folder==null &&
                choices.Instructions.Text.Contains("占用"),"multiple account chooser and unavailable hotkey");
            var missing=new QQFavoritesWindow(window.state,data,[],null);
            Check(!missing.Confirm.IsEnabled && missing.Folder==null, "missing source cannot import");
            missing.Auto.IsChecked=false;
            Check(missing.Confirm.IsEnabled, "can switch off automatic import even with missing source");

            window.ChooseSeries(window.groups.First(x=>x.Name=="原来正在用"));
            window.ConfigureQQWatcher(true);
            var until = DateTime.UtcNow.AddSeconds(10);
            async Task Wait(int n)
            {
                while ((window.state.QQImports[0].Imported.Count!=n || window.qqWorking) && DateTime.UtcNow<until)
                    await Task.Delay(60);
                Check(window.state.QQImports[0].Imported.Count==n && !window.qqWorking,"background import reached " + n);
            }
            await Task.Delay(1600);
            File.Copy(png,Path.Combine(src,"02.jpg"));
            await Wait(2);
            Check(window.active?.Name=="原来正在用" && window.groups.Single(x=>x.Name=="QQ 收藏").Pictures.Count==2,
                "live watcher imports a fresh image without switching away");
            window.TestQQAutomatic=false;
            await window.ImportQQ();
            window.TestQQAutomatic=null;
            window.ConfigureQQWatcher(false);
            Check(window.qqWatcher==null && !window.state.AutoImportQQ, "switch off watcher");
            QQImportChecks.DistinctPNG(Path.Combine(src,"03.jpg"),12);
            window.StopScroll();
            await Wait(3);
            Check(window.state.QQImports.Single().Imported.Count==3 && !window.state.AutoImportQQ &&
                  window.qqSettle.IsEnabled && window.qqWatcher!=null,
                "scroll stop imports even when continuous watcher is off");
            until = DateTime.UtcNow.AddSeconds(13);
            while ((window.qqWorking || window.qqTimer.IsEnabled) && DateTime.UtcNow<until)
                await Task.Delay(70);
            Check(!window.qqTimer.IsEnabled && !window.qqWorking, "first delayed pass finished");
            // Simulate a file that finishes after the initial pass and its retry.
            QQImportChecks.DistinctPNG(Path.Combine(src,"04.jpg"),13);
            await Wait(4);
            QQImportChecks.DistinctPNG(Path.Combine(src,"05.jpg"),14);
            await Wait(5);
            Check(window.qqLateAdded==2 && window.qqLateNotice.IsEnabled, "late download notifications coalesce");
            window.EndQQSettle(true);
            Check(window.MessageText.Text.Contains("已补入 2 张") && !window.qqLateNotice.IsEnabled &&
                  window.qqLateAdded==0, "single late download summary");
            Check(window.qqWatcher==null && !window.qqSettle.IsEnabled && !window.qqReconnect.IsEnabled &&
                  !window.state.AutoImportQQ, "late file collected, temporary watch stopped, preference unchanged");
            window.TestQQRoots=[];
            window.busy=true;
            await window.ImportQQ();
            Check(!window.qqWorking,"manual reentry guard");
            window.busy=false;
        }
        finally {window.ExitApp();}
    }
}
#endif
