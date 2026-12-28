using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

namespace Kiku;

internal sealed class Hotkeys : IDisposable
{
    public static readonly (string Text,uint Flags,uint Key)[] Options=
    {
        ("Ctrl + Alt + E",3,0x45), ("Ctrl + Alt + Q",3,0x51), ("Ctrl + Shift + E",6,0x45),
        ("Ctrl + Alt + Space",3,0x20), ("Alt + F2",1,0x71), ("Ctrl + Shift + F8",6,0x77),
        ("只用托盘图标",0,0)
    };
    const int HotId=0x4347;
    const int ScrollId=0x4348;
    readonly Action? scroll;
    internal string? ScrollShortcut {get;}
    readonly nint handle; readonly HwndSource source; readonly Action<QQTarget?> pressed;
    bool active;
    public Hotkeys(Window w,Action<QQTarget?> action,Action? scroll = null)
    {
        pressed=action;handle=new WindowInteropHelper(w).EnsureHandle();
        source=HwndSource.FromHwnd(handle)!;source.AddHook(Hook);
        this.scroll=scroll;
        if(scroll!=null)
        {
            if(RegisterHotKey(handle,ScrollId,0x4003,0x49))ScrollShortcut="Ctrl + Alt + I";
            else if(RegisterHotKey(handle,ScrollId,0x4003,0x77))ScrollShortcut="Ctrl + Alt + F8";
        }
    }
    public bool Set(int choice)
    {
        if(active)UnregisterHotKey(handle,HotId);active=false;
        var k=Options[choice];if(k.Key==0)return true;
        active=RegisterHotKey(handle,HotId,0x4000u|k.Flags,k.Key);
        return active;
    }
    public void Dispose()
    {
        if(active)UnregisterHotKey(handle,HotId);
        if(ScrollShortcut!=null)UnregisterHotKey(handle,ScrollId);
        active=false;source.RemoveHook(Hook);
    }
    nint Hook(nint hwnd,int msg,nint wp,nint lp,ref bool handled)
    {
        if(msg==0x0312 && wp==HotId){var t=Desktop.Capture();pressed(t);handled=true;}
        if(msg==0x0312 && wp==ScrollId && ScrollShortcut!=null){scroll?.Invoke();handled=true;}
        return 0;
    }
    [DllImport("user32.dll",SetLastError=true)]static extern bool RegisterHotKey(nint h,int id,uint flags,uint key);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(nint h,int id);
}
internal record QQTarget(nint Hwnd,uint Pid,nint Focus,long When);
internal enum PasteOutcome {Copied,HandedOff,FocusLost,ClipboardChanged,ModifierDown,Failed}
internal interface IPasteHost
{
    bool IsTarget(QQTarget original);
    bool ReturnTo(QQTarget original);
    bool Ready(QQTarget original);
    bool ModifiersClear();
    uint Sequence();
    bool Paste();
}
internal static class PasteGuard
{
    public static bool Eligible(QQTarget? t,bool enabled,long now)
        =>enabled && t!=null && t.Hwnd!=0 && t.Pid!=0 && t.Focus!=0 && now>=t.When && now-t.When<150_000;

    public static async Task<PasteOutcome> Apply(IPasteHost host,QQTarget? t,bool enabled,uint seq,
                                                Func<bool> sameSession,Action dismiss,Func<int,Task>? delay=null)
    {
        if(t==null || !Eligible(t,enabled,Environment.TickCount64))return PasteOutcome.Copied;
        bool Current()=>sameSession() && Eligible(t,enabled,Environment.TickCount64) && host.IsTarget(t);
        if(!Current())return PasteOutcome.FocusLost;
        if(seq==0||host.Sequence()!=seq)return PasteOutcome.ClipboardChanged;
        delay??=Task.Delay;
        for(int i=0;!host.ModifiersClear()&&i<15;i++)await delay(20);
        if(!host.ModifiersClear())return PasteOutcome.ModifierDown;
        if(!Current())return PasteOutcome.FocusLost;
        if(host.Sequence()!=seq)return PasteOutcome.ClipboardChanged;
        if(!host.ReturnTo(t))return PasteOutcome.FocusLost;

        // Let QQ regain the original keyboard focus before hiding the panel.
        // Never retry a keystroke, and never switch back from another foreground app.
        for(int i=0;i<24 && !host.Ready(t);i++)
        {
            if(!Current())return PasteOutcome.FocusLost;
            await delay(20);
        }
        if(!Current()||!host.Ready(t))return PasteOutcome.FocusLost;
        dismiss();
        await delay(25);
        if(!Current()||!host.Ready(t))return PasteOutcome.FocusLost;
        if(!host.ModifiersClear())return PasteOutcome.ModifierDown;
        if(host.Sequence()!=seq)return PasteOutcome.ClipboardChanged;
        if(!sameSession()||!host.Ready(t))return PasteOutcome.FocusLost;
        return host.Paste()?PasteOutcome.HandedOff:PasteOutcome.Failed;
    }
}
internal sealed partial class Desktop(nint panel) : IPasteHost
{
    [StructLayout(LayoutKind.Sequential)]struct Rect{public int L,T,R,B;}
    [StructLayout(LayoutKind.Sequential)]struct MonitorInfo{public int size;public Rect monitor,work;public int flags;}
    [StructLayout(LayoutKind.Sequential)]struct GuiInfo
    {
        public int size,flags;public nint active,focus,capture,menuOwner,moveSize,caret;public Rect caretRect;
    }
    [StructLayout(LayoutKind.Sequential)]internal struct Input{public uint kind;public Data data;}
    [StructLayout(LayoutKind.Explicit)]internal struct Data{[FieldOffset(0)]public KeyInput key;[FieldOffset(0)]public MouseInput mouse;}
    [StructLayout(LayoutKind.Sequential)]internal struct KeyInput{public ushort vk,scan;public uint flags,time;public nuint extra;}
    [StructLayout(LayoutKind.Sequential)]internal struct MouseInput{public int x,y;public uint data,flags,time;public nuint extra;}
    [DllImport("user32.dll")]internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(nint hwnd,out uint pid);
    [DllImport("user32.dll")]static extern bool GetGUIThreadInfo(uint thread,ref GuiInfo info);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")]static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")]static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32.dll")]static extern bool IsChild(nint parent,nint child);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")]static extern bool GetWindowRect(nint h,out Rect r);
    [DllImport("user32.dll")]static extern nint MonitorFromWindow(nint hwnd,int flags);
    [DllImport("user32.dll")]static extern bool GetMonitorInfoW(nint mon,ref MonitorInfo info);
    [DllImport("user32.dll")]static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")]static extern bool SetWindowPos(nint h,nint after,int x,int y,int cx,int cy,uint flags);
    [DllImport("user32.dll")]static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll",SetLastError=true)]static extern uint SendInput(uint count,Input[] inputs,int size);
    static bool QQ(uint pid)
    {
        try{using var p=Process.GetProcessById((int)pid);return string.Equals(p.ProcessName,"QQ",StringComparison.OrdinalIgnoreCase);}
        catch{return false;}
    }
    static nint Focus(uint thread,nint top)
    {
        GuiInfo info=new(){size=Marshal.SizeOf<GuiInfo>()};
        if(thread==0 || !GetGUIThreadInfo(thread,ref info) || info.focus==0 ||
           info.menuOwner!=0 || info.active!=top)return 0;
        return top==info.focus||IsChild(top,info.focus)?info.focus:0;
    }
    static bool Available(nint h)=>h!=0 && IsWindowVisible(h) && IsWindowEnabled(h) && !IsIconic(h);
    internal static QQTarget? CaptureWindow(nint h)=>CaptureWindow(h,out _);
    internal static QQTarget? CaptureWindow(nint h,out bool qq)
    {
        qq=false;
        if(!Available(h))return null;
        var thread=GetWindowThreadProcessId(h,out var pid);
        if(pid==0||!QQ(pid))return null;
        qq=true;
        var focus=Focus(thread,h);
        return focus==0?null:new(h,pid,focus,Environment.TickCount64);
    }
    internal static QQTarget? Capture()
    {
        var h=GetForegroundWindow();
        var current=CaptureWindow(h);
        return h==GetForegroundWindow()?current:null;
    }
    public bool IsTarget(QQTarget t)
    {
        var fg=GetForegroundWindow();
        if(fg!=panel && fg!=t.Hwnd)return false;
        return Available(t.Hwnd)&&GetWindowThreadProcessId(t.Hwnd,out var pid)!=0&&pid==t.Pid&&QQ(pid);
    }
    public bool ReturnTo(QQTarget t)=>IsTarget(t)&&(GetForegroundWindow()==t.Hwnd || SetForegroundWindow(t.Hwnd));
    public bool Ready(QQTarget t)
    {
        if(t.Focus==0||GetForegroundWindow()!=t.Hwnd||!Available(t.Hwnd))return false;
        var tid=GetWindowThreadProcessId(t.Hwnd,out uint pid);
        return tid!=0 && pid==t.Pid && Focus(tid,t.Hwnd)==t.Focus && GetForegroundWindow()==t.Hwnd;
    }
    public bool ModifiersClear()
    {
        foreach(int vk in new[]{0x10,0x11,0x12,0x5B,0x5C,0x56,0x0D})if((GetAsyncKeyState(vk)&0x8000)!=0)return false;
        return true;
    }
    public uint Sequence()=>GetClipboardSequenceNumber();
    static Input Key(ushort code,bool up=false)=>new(){kind=1,data=new(){key=new(){vk=code,flags=up?2u:0u}}};
    internal static Input[] PasteKeys()=>new[]{Key(0x11),Key(0x56),Key(0x56,true),Key(0x11,true)};
    public bool Paste()
    {
        var input=PasteKeys();
        uint n=SendInput(4,input,Marshal.SizeOf<Input>());
        if(n is >0 and <4){var release=new[]{Key(0x56,true),Key(0x11,true)};SendInput(2,release,Marshal.SizeOf<Input>());}
        return n==4;
    }
    internal static StringCollection Files(string path)=>new(){Path.GetFullPath(path)};
    internal static DataObject ForFile(string path)
    {
        var data=new DataObject();data.SetFileDropList(Files(path));return data;
    }
    internal static async Task<uint?> Put(string path,Func<bool> valid)
    {
        if(!Path.IsPathFullyQualified(path)||!File.Exists(path))return null;
        var data=ForFile(path);
        for(int attempt=0;attempt<4;attempt++)
        {
            if(!valid())return null;
            try
            {
                Clipboard.SetDataObject(data,true);
                var seq=GetClipboardSequenceNumber();
                var list=Clipboard.GetFileDropList();
                if(list.Count!=1||!Profile.Case.Equals(list[0],path)||seq!=GetClipboardSequenceNumber())return null;
                return seq;
            }
            catch(ExternalException){await Task.Delay(35);}
            catch(Exception){return null;}
        }
        return null;
    }
    internal static void Place(Window w,QQTarget t)
    {
        nint h=new WindowInteropHelper(w).Handle;
        var mi=new MonitorInfo{size=Marshal.SizeOf<MonitorInfo>()};
        if(!GetWindowRect(t.Hwnd,out var qq)||!GetMonitorInfoW(MonitorFromWindow(t.Hwnd,2),ref mi))return;
        var area=mi.work;
        double scale=Math.Max(96u,GetDpiForWindow(t.Hwnd))/96.0;
        int width=Math.Min((int)Math.Round(w.Width*scale),area.R-area.L-12);
        int height=Math.Min((int)Math.Round(w.Height*scale),area.B-area.T-12);
        if(width<100||height<100)return;
        int x=Math.Clamp(qq.R-width-(int)(18*scale),area.L+6,area.R-width-6);
        int y=Math.Clamp(qq.B-height-(int)(122*scale),area.T+6,area.B-height-6);
        SetWindowPos(h,0,x,y,width,height,0x0014);
    }
}
