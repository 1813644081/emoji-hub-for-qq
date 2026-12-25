using System;
using System.Linq;
using System.Threading;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Kiku;
internal sealed class SeriesTile : Button
{
    internal Series? Group {get;private set;}
    internal bool Ready {get;private set;}
    internal string? ImagePath {get;private set;}
    internal event Action<Series>? Chosen;
    internal event Action<Series,FrameworkElement>? Actions;
    readonly Image face=new(){Stretch=Stretch.Uniform};
    readonly TextBlock glyph=new(){HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,FontWeight=FontWeights.DemiBold};
    readonly TextBlock label=new(){TextTrimming=TextTrimming.CharacterEllipsis,TextAlignment=TextAlignment.Center,FontSize=12.5,Margin=new Thickness(2,5,2,0)};
    readonly Border fallback=new(){CornerRadius=new CornerRadius(9),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock pin=new(){Text="\uE840",FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),FontSize=11,Foreground=Brushes.SteelBlue,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,1,2,0)};
    static readonly string[] Fore={"#4066A2","#8A5272","#247666","#96632B","#70579E","#37758D"};
    static readonly string[] Back={"#E1ECFF","#FBE3ED","#DCF4ED","#FFEFD5","#EDE6FF","#DCF1F8"};
    static readonly SolidColorBrush Active=ColorOf("#E1E5EA"),ActiveIndex=ColorOf("#EAF1FD");
    internal static SolidColorBrush ColorOf(string value)
    {
        var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));b.Freeze();return b;
    }
    readonly bool large;
    CancellationTokenSource? source;
    public SeriesTile(Style style,bool gallery)
    {
        large=gallery;Style=style;Focusable=false;Cursor=Cursors.Hand;
        var inside=new Grid();
        int side=gallery?58:38;
        face.Width=face.Height=side;RenderOptions.SetBitmapScalingMode(face,BitmapScalingMode.HighQuality);
        glyph.FontSize=gallery?24:18;
        fallback.Width=fallback.Height=gallery?52:35;fallback.Child=glyph;
        inside.Children.Add(fallback);inside.Children.Add(face);
        if(gallery)
        {
            inside.Children.Add(pin);Width=double.NaN;Height=double.NaN;
            HorizontalAlignment=HorizontalAlignment.Stretch;VerticalAlignment=VerticalAlignment.Stretch;Padding=new Thickness(2);
            Margin=new Thickness(3,2,3,2);HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var main=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            main.Children.Add(inside);main.Children.Add(label);Content=main;
        }
        else
        {
            HorizontalAlignment=HorizontalAlignment.Center;VerticalAlignment=VerticalAlignment.Center;Content=inside;
        }
        Click+=(_,_)=>{if(Group!=null)Chosen?.Invoke(Group);};
        MouseRightButtonUp+=(_,e)=>{if(Group!=null)Actions?.Invoke(Group,this);e.Handled=true;};
        ToolTipService.SetInitialShowDelay(this,410);
        ToolTipService.SetPlacement(this,System.Windows.Controls.Primitives.PlacementMode.Top);
    }
    internal void Release()
    {
        source?.Cancel();source?.Dispose();source=null;Group=null;Ready=false;face.Source=null;ImagePath=null;
        ToolTip=null;Visibility=Visibility.Hidden;
    }
    internal async void Bind(Series group,bool selected,bool pinned,bool keyboard=false)
    {
        Background=keyboard?ActiveIndex:selected?Active:Brushes.Transparent;
        pin.Visibility=pinned?Visibility.Visible:Visibility.Collapsed;
        if(large)label.Foreground=keyboard?Brushes.RoyalBlue:ColorOf("#3A4049");
        var tip=group.Label+(pinned?"   ·   已置顶":"");
        ToolTip=tip;AutomationProperties.SetName(this,group.Name+" 系列");
        AutomationProperties.SetHelpText(this,tip);
        if(ReferenceEquals(group,Group))return;
        Release();Group=group;Visibility=Visibility.Visible;ToolTip=tip;
        label.Text=group.Name;glyph.Text=group.Initial;
        int hue=group.Name.Aggregate(0,(sum,ch)=>(sum*13+ch)%Fore.Length);
        glyph.Foreground=ColorOf(Fore[hue]);fallback.Background=ColorOf(Back[hue]);
        fallback.Visibility=Visibility.Visible;
        source=new();var token=source.Token;
        try
        {
            foreach(var file in group.Icons)
            {
                var img=await Previews.Load(file,token);
                if(token.IsCancellationRequested||!ReferenceEquals(Group,group))return;
                if(img==null)continue;
                face.Source=img;ImagePath=file;fallback.Visibility=Visibility.Collapsed;break;
            }
            Ready=true;
        }
        catch(OperationCanceledException){}
    }
}
