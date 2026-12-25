using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
namespace Kiku;
public partial class App : Application
{
    Mutex? single; EventWaitHandle? wake; RegisteredWaitHandle? wait;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
#if VERIFY
        if(e.Args.Length>=2&&e.Args[0]=="--verify"){Verification.Run(e.Args[1]);return;}
#endif
        string key=@"Local\Kiku.Series."+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(AppContext.BaseDirectory.ToUpperInvariant())))[..16];
        single=new Mutex(true,key,out var initial);
        wake=new EventWaitHandle(false,EventResetMode.AutoReset,key+".Show");
        if(!initial){wake.Set();single.Dispose();single=null;Shutdown();return;}
        try
        {
            var home=AppContext.BaseDirectory;
            var state=new Storage(Path.Combine(home,"数据"));
            var data=Path.Combine(home,"data");
            if(!Directory.Exists(data))Directory.CreateDirectory(data);
            var window=new PanelWindow(state,data,false);
            MainWindow=window;
            wait=ThreadPool.RegisterWaitForSingleObject(wake,(_,_)=>Dispatcher.BeginInvoke(()=>window.OpenFrom(null)),null,Timeout.Infinite,false);
            window.Show();window.Start();
        }
        catch(Exception ex){MessageBox.Show("无法启动表情快发。\n"+ex.GetBaseException().Message,"表情快发",MessageBoxButton.OK,MessageBoxImage.Warning);Shutdown(1);}
    }
    protected override void OnExit(ExitEventArgs e)
    {
        wait?.Unregister(null);wake?.Dispose();
        single?.ReleaseMutex();single?.Dispose();base.OnExit(e);
    }
}
