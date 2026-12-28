using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace Kiku;

public partial class PanelWindow
{
    readonly DispatcherTimer qqTimer = new(DispatcherPriority.Background);
    readonly DispatcherTimer qqScrollTimer = new() { Interval = TimeSpan.FromMilliseconds(75) };
    readonly DispatcherTimer qqReconnect = new() { Interval = TimeSpan.FromSeconds(30) };
    // QQ may finish writing a large GIF long after the visible row has loaded.
    // This bounded watch is independent of the saved automatic-import setting.
    readonly DispatcherTimer qqSettle = new() { Interval = TimeSpan.FromSeconds(90) };
    readonly DispatcherTimer qqLateNotice = new() { Interval = TimeSpan.FromSeconds(6) };
    FileSystemWatcher? qqWatcher;
    CancellationTokenSource? qqCancellation;
    QQScroll? qqScroll;
    bool qqWorking, exitAfterQQ, notifyAfterScroll, qqRetry;
    bool qqUnfinished;
    bool WatchQQ => state.AutoImportQQ || qqSettle.IsEnabled;
    int qqPending, qqLateAdded;
    string? ScrollShortcut => testing ? "Ctrl + Alt + I" : hotkeys?.ScrollShortcut;

    void InitializeQQImport()
    {
        QQImportBtn.ToolTip = "导入 QQ 收藏   Ctrl+Shift+I\n右键设置来源和自动导入" +
            (ScrollShortcut == null ? "" : "\n在 QQ 收藏面板上按 " + ScrollShortcut + " 辅助滚动");
        qqTimer.Tick += QQTimerTick;
        qqScrollTimer.Tick += ScrollTick;
        qqSettle.Tick += (_, _) => EndQQSettle(true);
        qqLateNotice.Tick += (_, _) =>
        {
            if (!qqWorking && !qqTimer.IsEnabled && qqScroll == null) FinishLateNotice(true);
        };
        qqReconnect.Tick += (_, _) =>
        {
            if (!CanShare || !WatchQQ || state.QQImports.Count == 0) return;
            if (qqWatcher == null || !Directory.Exists(qqWatcher.Path)) ConfigureQQWatcher(true);
        };
        if (!testing) ConfigureQQWatcher(true);
    }

    void CloseQQImport()
    {
        qqScrollTimer.Stop();
        qqScroll = null;
        qqTimer.Stop();
        qqSettle.Stop();
        FinishLateNotice(false);
        qqReconnect.Stop();
        qqWatcher?.Dispose();
        qqWatcher = null;
    }

    void FinishLateNotice(bool show)
    {
        qqLateNotice.Stop();
        if (show && qqLateAdded > 0) ReportQQ($"已补入 {qqLateAdded} 张稍后下载完成的 QQ 收藏", true);
        qqLateAdded = 0;
    }

    void EndQQSettle(bool finalCheck)
    {
        if (!qqSettle.IsEnabled) return;
        qqSettle.Stop();
        FinishLateNotice(finalCheck);
        bool pending = qqUnfinished || qqWatcher == null || qqTimer.IsEnabled;
        if (!state.AutoImportQQ) ConfigureQQWatcher(false);
        if (finalCheck && pending && !notifyAfterScroll && qqScroll == null)
            ScheduleQQ(retry: true);
    }

    void ConfigureQQWatcher(bool scan)
    {
        qqWatcher?.Dispose();
        qqWatcher = null;
        qqReconnect.Stop();
        if (quitting || !WatchQQ || state.QQImports.Count == 0) return;
        qqReconnect.Start();
        string path = state.QQImports[0].Folder;
        if (!QQFavorites.Accessible(path)) return;
        try
        {
            var watcher = new FileSystemWatcher(path)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                IncludeSubdirectories = false
            };
            qqWatcher = watcher;
            void Changed(object? sender, FileSystemEventArgs e)
            {
                if (Interlocked.Exchange(ref qqPending, 1) != 0) return;
                Dispatcher.InvokeAsync(() =>
                {
                    Interlocked.Exchange(ref qqPending, 0);
                    if (watcher == qqWatcher && !quitting) ScheduleQQ();
                });
            }
            watcher.Created += Changed;
            watcher.Changed += Changed;
            watcher.Renamed += Changed;
            watcher.Error += (_, _) => Dispatcher.InvokeAsync(() =>
            {
                if (watcher != qqWatcher || quitting) return;
                watcher.Dispose();
                qqWatcher = null; // The reconnect timer also handles an Ori folder recreated by QQ.
                ScheduleQQ();
            });
            watcher.EnableRaisingEvents = true;
            if (scan) ScheduleQQ();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            qqWatcher?.Dispose();
            qqWatcher = null;
        }
    }

    void ScheduleQQ(bool notify = false, bool retry = false)
    {
        if (quitting) return;
        notifyAfterScroll |= notify;
        qqRetry = retry;
        qqTimer.Stop();
        qqTimer.Interval = TimeSpan.FromMilliseconds(retry ? 3500 : 1250);
        qqTimer.Start();
    }

    void QQTimerTick(object? sender, EventArgs args)
    {
        if (!CanShare || loading || transferring || qqScroll != null) return;
        qqTimer.Stop();
        bool notify = notifyAfterScroll, retry = qqRetry;
        notifyAfterScroll = qqRetry = false;
        if (WatchQQ || notify || retry)
            _ = ImportQQ(background: true, notify: notify, retry: retry);
    }

    void ReportQQ(string text, bool balloon, bool warning = false)
    {
        if (quitting) return;
        if (IsVisible || testing) FriendMessage(text, warning);
        if (balloon && tray != null)
        {
            try
            {
                tray.ShowBalloonTip(3200, "表情快发 · QQ 收藏", text, warning
                    ? System.Windows.Forms.ToolTipIcon.Warning : System.Windows.Forms.ToolTipIcon.Info);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    void ToggleQQScroll()
    {
        if (qqScroll != null) { StopScroll(); return; }
        if (!CanShare || transferring || testing) return;
        var target = Desktop.ScrollPosition();
        if (target == null)
        {
            ReportQQ("请先打开 QQ 的收藏面板，把鼠标停在表情上，再按 " + ScrollShortcut, true, true);
            return;
        }
        qqScroll = new QQScroll(target.Value, Environment.TickCount64);
        qqScrollTimer.Start();
        ReportQQ("正在向下滚动。移动鼠标或再按 " + ScrollShortcut + " 即停止并导入。", true);
    }

    void ScrollTick(object? sender, EventArgs args)
    {
        var run = qqScroll;
        if (run == null) { qqScrollTimer.Stop(); return; }
        var step = run.Tick(Environment.TickCount64, Desktop.ScrollPosition(run.Target), Desktop.ScrollKeys, Desktop.Interrupted);
        if (step == ScrollStep.Wait) return;
        if (step == ScrollStep.Wheel && Desktop.Wheel(run.Target)) return;
        StopScroll(step == ScrollStep.TimeLimit);
    }

    void StopScroll(bool limited = false)
    {
        qqScrollTimer.Stop();
        qqScroll = null;
        // Allow outstanding QQ downloads to settle even if continuous import is off.
        if (limited) ReportQQ("已达到单次滚动上限。若还没到底，可以再按一次快捷键。", true);
        ScheduleQQ(notify: true);
    }

    void ImportQQClick(object sender, RoutedEventArgs e) => _ = ImportQQ();
    void QQSettingsClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _ = ImportQQ(configure: true);
    }

    void CancelQQImport(object sender, RoutedEventArgs e)
    {
        QQCancel.IsEnabled = false;
        QQProgressText.Text = "正在取消…";
        qqCancellation?.Cancel();
    }

#if VERIFY
    internal string[]? TestQQRoots { get; set; }
    internal bool? TestQQAutomatic { get; set; }
#endif

    async Task ImportQQ(bool configure = false, bool background = false, bool notify = false, bool retry = false)
    {
        if (!CanShare) return;
        qqWorking = true;
        using var cancel = new CancellationTokenSource();
        qqCancellation = cancel;
        if (!background)
        {
            // A manual import supersedes the pending pass for the old account.
            if (qqScroll != null) StopScroll();
            EndQQSettle(false);
            notifyAfterScroll = qqRetry = false;
            if (!state.AutoImportQQ) qqTimer.Stop();
            inDialog = busy = true;
            DropTarget();
            messageTimer.Stop();
            MessageBar.Visibility = Visibility.Collapsed;
        }
        try
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            var snapshot = state.Copy();
            string[] roots = QQFavorites.DefaultRoots();
#if VERIFY
            if (testing) roots = TestQQRoots ?? [];
#endif
            var saved = snapshot.QQImports.Select(x => x.Folder).ToArray();
            var paths = await Task.Run(() => QQFavorites.Discover(
                !configure && saved.Length > 0 ? saved.Take(1) : roots.Concat(saved)), cancel.Token);
            string? folder = QQFavorites.DefaultFolder(snapshot, paths);
            bool auto = snapshot.AutoImportQQ;
            if (folder == null || configure)
            {
                if (background || testing)
                {
                    if (notify && !retry && paths.Count == 0)
                    {
                        ScheduleQQ(notify: true, retry: true);
                        return;
                    }
                    if (notify || testing) ReportQQ(paths.Count > 1 ? "检测到多个 QQ 账号，请在「QQ 收藏设置」里选择来源。" :
                        "未找到当前账号的收藏原图，请打开「QQ 收藏设置」选择来源。", notify, true);
                    return;
                }
                if (!configure && saved.Length > 0)
                    paths = await Task.Run(() => QQFavorites.Discover(roots.Concat(saved)), cancel.Token);
                var options = new QQFavoritesWindow(snapshot, data, paths, ScrollShortcut) { Owner = this };
                if (options.ShowDialog() != true) return;
                folder = options.Folder;
                auto = options.Automatic;
                if (folder == null)
                {
                    if (!auto && state.AutoImportQQ)
                    {
                        var disabled = state.Copy();
                        disabled.AutoImportQQ = false;
                        if (!store.Write(disabled)) throw new IOException();
                        state = disabled;
                        ConfigureQQWatcher(false);
                        FriendMessage("已关闭 QQ 收藏自动导入");
                    }
                    return;
                }
            }
#if VERIFY
            if (testing && TestQQAutomatic.HasValue) auto = TestQQAutomatic.Value;
#endif
            cancel.Token.ThrowIfCancellationRequested();
            if (!background)
            {
                QQProgressText.Text = "正在读取本机收藏原图…";
                QQProgressBar.IsIndeterminate = true;
                QQProgressBar.Value = 0;
                QQCancel.IsEnabled = true;
                QQProgress.Visibility = Visibility.Visible;
                QQProgress.Focus();
            }
            void Progress(PackProgress step)
            {
                if (background) return;
                Dispatcher.InvokeAsync(() =>
                {
                    if (qqCancellation != cancel || cancel.IsCancellationRequested) return;
                    QQProgressBar.IsIndeterminate = false;
                    QQProgressBar.Maximum = step.Total;
                    QQProgressBar.Value = step.Done;
                    QQProgressText.Text = $"{step.Text}   {step.Done} / {step.Total}";
                }, DispatcherPriority.Background);
            }

            using var batch = await Task.Run(() => QQFavorites.Prepare(data, snapshot, folder, cancel.Token, Progress), cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            state = batch.Commit(state, store, auto);
            qqUnfinished = batch.Skipped > 0;
            bool followUp = notify || (!background && !configure && qqUnfinished && !auto);
            if (followUp)
            {
                qqSettle.Stop();
                qqSettle.Start();
            }
            if ((followUp || (!background && !testing)) &&
                (WatchQQ != (qqWatcher != null) || (WatchQQ && !Profile.Case.Equals(qqWatcher?.Path, folder))))
                ConfigureQQWatcher(auto && !background);
            if (batch.Added > 0 || (!background && loading))
            {
                QQCancel.IsEnabled = false;
                QQProgressText.Text = "正在更新表情面板…";
                fileTimer.Stop();
                await Reload(false);
            }
            if (!background && !quitting && (batch.Added + batch.Known) > 0)
                ShowSaved("data/" + batch.Link.Name, batch.Focus);
            if (background && !notify && qqSettle.IsEnabled && batch.Added > 0)
            {
                // Many GIFs can finish in small bursts. Give one combined tray notification.
                qqLateAdded += batch.Added;
                qqLateNotice.Stop();
                qqLateNotice.Start();
            }
            else if (!background || notify || batch.Added > 0)
                ReportQQ(batch.Message(), notify, qqUnfinished);
            // A second pass covers files closed between reading Ori and starting the watcher.
            if (!retry && (followUp || (WatchQQ && qqUnfinished))) ScheduleQQ(retry: true);
        }
        catch (OperationCanceledException) { if (!background) FriendMessage("已取消导入，原有表情未更改"); }
        catch (InvalidDataException e) { ReportQQ(e.Message, notify, true); }
        catch (Exception) { ReportQQ("无法导入 QQ 收藏，请检查原图目录和表情快发的写入权限", notify, true); }
        finally
        {
            qqCancellation = null;
            qqWorking = false;
            if (!background)
            {
                QQProgress.Visibility = Visibility.Collapsed;
                inDialog = busy = false;
                FocusQuery(false);
            }
            if (exitAfterQQ) ExitApp();
        }
    }
}
