using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using D = System.Drawing;
using DI = System.Drawing.Imaging;

namespace Kiku;

internal static class Previews
{
    static readonly object Gate=new();
    static readonly SemaphoreSlim Workers=new(4);
    static readonly LinkedList<string> Lru=new();
    static readonly Dictionary<string,(LinkedListNode<string> Node,BitmapSource Image)> Cache=new(Profile.Case);
    const int CacheSize=192;
    record Probe(long Length,long Ticks,string? Format);
    static readonly ConcurrentDictionary<string,Probe> Probes=new(Profile.Case);
    public static void Clear(bool full=false)
    {
        lock(Gate){Cache.Clear();Lru.Clear();}
        if(full||Probes.Count>18000)Probes.Clear();
    }
    static FileStream OpenShared(string path)=>new(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
    static string? Identify(Stream s, out int w, out int h)
    {
        w=h=0;
        if(s.Length is <4 or >100_000_000)return null;
        var dec=BitmapDecoder.Create(s,BitmapCreateOptions.DelayCreation|BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
        if(dec.Frames.Count==0)return null;
        w=dec.Frames[0].PixelWidth;h=dec.Frames[0].PixelHeight;
        if(w<=0||h<=0||(long)w*h>80_000_000)return null;
        return dec switch
        {
            GifBitmapDecoder=>"GIF",PngBitmapDecoder=>"PNG",JpegBitmapDecoder=>"JPEG",BmpBitmapDecoder=>"BMP",
            IconBitmapDecoder=>"ICO",TiffBitmapDecoder=>"TIFF",_=>dec.CodecInfo?.FileExtensions.Split(',')[0].TrimStart('.').ToUpperInvariant()??"IMAGE"
        };
    }
    internal static string? Inspect(string path)
    {
        try
        {
            var info=new FileInfo(path);long length=info.Length,ticks=info.LastWriteTimeUtc.Ticks;
            if(Probes.TryGetValue(path,out var prior)&&prior.Length==length&&prior.Ticks==ticks)return prior.Format;
            using var s=OpenShared(path);
            var format=Identify(s,out _,out _);
            Probes[path]=new(length,ticks,format);return format;
        }
        catch(Exception){return null;}
    }
    static BitmapSource? Get(string path)
    {
        lock(Gate)
        {
            if(!Cache.TryGetValue(path,out var val))return null;
            Lru.Remove(val.Node);Lru.AddFirst(val.Node);return val.Image;
        }
    }
    public static async Task<BitmapSource?> Load(string path,CancellationToken token)
    {
        var cached=Get(path);if(cached!=null)return cached;
        await Workers.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(()=>{
                token.ThrowIfCancellationRequested();
                var hit=Get(path); if(hit!=null)return hit;
                var source=Read(path);
                if(source==null||token.IsCancellationRequested)return null;
                lock(Gate)
                {
                    var current=Get(path);if(current!=null)return current;
                    Cache.Add(path,(Lru.AddFirst(path),source));
                    if(Cache.Count>CacheSize){Cache.Remove(Lru.Last!.Value);Lru.RemoveLast();}
                }
                return source;
            },token).ConfigureAwait(false);
        }
        finally{Workers.Release();}
    }
    internal static BitmapSource? Decode(Stream stream, out string? format)
    {
        format=null;
        try
        {
            stream.Position=0;
            var detected=Identify(stream,out int w,out int h);
            if(detected==null)return null;
            stream.Position=0;
            var img=new BitmapImage();
            img.BeginInit(); img.CacheOption=BitmapCacheOption.OnLoad;
            img.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
            if(w>=h)img.DecodePixelWidth=Math.Min(240,w);else img.DecodePixelHeight=Math.Min(240,h);
            img.StreamSource=stream; img.EndInit(); img.Freeze();
            format=detected;
            return img;
        }
        catch(Exception){return null;}
    }

    public static BitmapSource? Read(string path)
    {
        try
        {
            using var stream=OpenShared(path);
            return Decode(stream,out _);
        }
        catch(Exception){return null;}
    }

    // Validate compressed images in memory before writing any files to staging.
    internal static string? Validate(Stream stream)
    {
        var image=Decode(stream,out string? format);
        return image==null?null:format;
    }

    internal record Motion(List<BitmapSource> Images,List<int> Intervals);
    public static Motion? MotionFor(string path,CancellationToken token)
    {
        try
        {
            using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            if(stream.Length>32_000_000)return null;
            using var image=D.Image.FromStream(stream,false,false);
            if((long)image.Width*image.Height>8_000_000)return null;
            int n=image.GetFrameCount(DI.FrameDimension.Time);
            if(n<2||n>400)return null;
            byte[]? delays;
            try{delays=image.GetPropertyItem(0x5100)?.Value;}catch(ArgumentException){delays=null;}
            var factor=Math.Min(1.0,Math.Min(200,Math.Sqrt(6_000_000.0/n))/Math.Max(image.Width,image.Height));
            int w=Math.Max(1,(int)Math.Round(image.Width*factor)),h=Math.Max(1,(int)Math.Round(image.Height*factor));
            using var bitmap=new D.Bitmap(w,h,DI.PixelFormat.Format32bppPArgb);
            using var g=D.Graphics.FromImage(bitmap);g.CompositingMode=D.Drawing2D.CompositingMode.SourceCopy;
            g.InterpolationMode=D.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode=D.Drawing2D.PixelOffsetMode.HighQuality;
            var result=new Motion(new(),new());var rect=new D.Rectangle(0,0,w,h);
            for(int i=0;i<n;i++)
            {
                token.ThrowIfCancellationRequested();image.SelectActiveFrame(DI.FrameDimension.Time,i);
                g.Clear(D.Color.Transparent);g.DrawImage(image,rect);g.Flush();
                var f=bitmap.LockBits(rect,DI.ImageLockMode.ReadOnly,DI.PixelFormat.Format32bppPArgb);
                try
                {
                    var frame=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,f.Scan0,f.Stride*h,f.Stride);
                    frame.Freeze();result.Images.Add(frame);
                }
                finally{bitmap.UnlockBits(f);}
                int ticks=delays!=null && delays.Length>=(i+1)*4 ? BitConverter.ToInt32(delays,4*i):8;
                result.Intervals.Add(Math.Clamp(ticks,2,1500)*10);
            }
            return result;
        }
        catch(OperationCanceledException){throw;}
        catch(Exception){return null;}
    }
}
