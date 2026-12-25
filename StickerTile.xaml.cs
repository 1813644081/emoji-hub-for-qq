using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace Kiku;
public partial class StickerTile:UserControl
{
    internal Sticker? Item {get;private set;}
    internal event Action<Sticker>? SelectItem,StarItem,Drag;
    internal event Action<Sticker?>? Hover;
    internal event Action<Sticker,FrameworkElement>? ShowMenu;
    bool favorite,highlight,preview,held;
    Point down;
    BitmapSource? still;
    CancellationTokenSource? imageToken,hoverToken;
    Previews.Motion? animation;
    readonly DispatcherTimer play=new(){Interval=TimeSpan.FromMilliseconds(80)};
    int index;
    static SolidColorBrush ColorOf(string hex){var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));b.Freeze();return b;}
    static readonly Brush Plain=Brushes.Transparent,FocusEdge=ColorOf("#6BA1ED"),HoverEdge=Brushes.Transparent,HoverFill=ColorOf("#F1F3F6"),ActiveFill=ColorOf("#EAF2FE"),StarOn=ColorOf("#DD8F24"),StarOff=ColorOf("#687180");
    public StickerTile()
    {
        InitializeComponent();
        MouseEnter+=(_,_)=>{held=false;Paint();StartMotion();Hover?.Invoke(Item);};MouseLeave+=(_,_)=>{held=false;Paint();StopMotion();Hover?.Invoke(null);};
        Unloaded+=(_,_)=>StopMotion();
        play.Tick+=(_,_)=>{
            if(animation==null||!IsMouseOver){StopMotion();return;}
            index=(index+1)%animation.Images.Count;Photo.Source=animation.Images[index];play.Interval=TimeSpan.FromMilliseconds(animation.Intervals[index]);
        };
    }
    internal void State(bool starred,bool selected){favorite=starred;highlight=selected;Paint();}
    void Paint()
    {
        Frame.BorderBrush=highlight?FocusEdge:IsMouseOver?HoverEdge:Plain;
        Frame.Background=highlight?ActiveFill:IsMouseOver?HoverFill:Plain;
        Star.Content=favorite?"\uE735":"\uE734";Star.Foreground=favorite?StarOn:StarOff;
        Star.ToolTip=favorite?"取消收藏":"加入收藏";
        var show=IsMouseOver;
        Star.Visibility=show?Visibility.Visible:Visibility.Collapsed;
    }
    internal void Release()
    {
        if(Item!=null&&IsMouseOver)Hover?.Invoke(null);
        held=false;StopMotion();imageToken?.Cancel();imageToken?.Dispose();imageToken=null;Photo.Source=null;still=null;Item=null;
    }
    internal void StopMotion()
    {
        play.Stop();hoverToken?.Cancel();hoverToken?.Dispose();hoverToken=null;animation=null;Photo.Source=still;
    }
    async void StartMotion()
    {
        if(!preview||Item?.Gif!=true||!IsMouseOver||animation!=null||hoverToken!=null||still==null)return;
        hoverToken=new();var token=hoverToken.Token;var path=Item.Path;
        try
        {
            await Task.Delay(130,token);
            var frames=await Task.Run(()=>Previews.MotionFor(path,token),token);
            if(token.IsCancellationRequested||!IsMouseOver||Item?.Path!=path||frames==null)return;
            animation=frames;index=0;Photo.Source=frames.Images[0];play.Interval=TimeSpan.FromMilliseconds(frames.Intervals[0]);play.Start();
        }
        catch(OperationCanceledException){}
    }
    internal async void Bind(Sticker s,bool starred,bool selected,bool gifs,string note,int size)
    {
        bool same=Item==s&&gifs==preview;
        if(!same)Release();
        Visibility=Visibility.Visible;Item=s;preview=gifs;State(starred,selected);
        Photo.Margin=new Thickness(size==0?2:3);
        if(!same&&IsMouseOver)Hover?.Invoke(s);
        System.Windows.Automation.AutomationProperties.SetHelpText(this,s.Tooltip+(string.IsNullOrWhiteSpace(note)?"":"\n关键词  "+note));
        System.Windows.Automation.AutomationProperties.SetName(this,s.Name+" "+s.Caption);
        if(same)return;
        imageToken=new();var token=imageToken.Token;Unavailable.Visibility=Visibility.Collapsed;
        try
        {
            var img=await Previews.Load(s.Path,token);
            if(token.IsCancellationRequested || s!=Item)return;
            still=img;Photo.Source=img;
            if(img==null) Unavailable.Visibility=Visibility.Visible;
            else if(IsMouseOver) StartMotion();
        }
        catch(OperationCanceledException){}
    }
    internal bool HasPreview=>still!=null;
    void Down(object sender,MouseButtonEventArgs e){if(e.ClickCount==1){held=true;down=e.GetPosition(this);}e.Handled=true;}
    void MovePointer(object sender,MouseEventArgs e)
    {
        if(!held||e.LeftButton!=MouseButtonState.Pressed||Item==null)return;
        var delta=e.GetPosition(this)-down;
        if(Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance)return;
        held=false;Drag?.Invoke(Item);
    }
    void Up(object sender,MouseButtonEventArgs e)
    {
        if(held&&Item!=null){held=false;SelectItem?.Invoke(Item);}e.Handled=true;
    }
    void StarClick(object sender,RoutedEventArgs e){if(Item!=null)StarItem?.Invoke(Item);e.Handled=true;}
    void MenuClick(object sender,MouseButtonEventArgs e){if(Item!=null)ShowMenu?.Invoke(Item,this);e.Handled=true;}
}
