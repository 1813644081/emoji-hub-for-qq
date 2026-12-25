using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows;
using ComData = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Kiku;

// Shell virtual files use a zero-based lindex per descriptor. They have no local
// path to open. Read the offered bytes on the OLE thread and ignore source names
// for storage. https://learn.microsoft.com/windows/win32/shell/clipboard
internal static class VirtualPictures
{
    [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref STGMEDIUM medium);
    [DllImport("kernel32.dll")] static extern nuint GlobalSize(nint handle);
    [DllImport("kernel32.dll")] static extern nint GlobalLock(nint handle);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(nint handle);

    static MemoryStream? CopyGlobal(nint handle, int limit, int declared)
    {
        long size = (long)GlobalSize(handle);
        if (declared > 0 && declared <= size) size = declared;
        if (size <= 0 || size > limit) return null;
        nint ptr = GlobalLock(handle);
        if (ptr == 0) return null;
        try
        {
            var bytes = new byte[(int)size];
            Marshal.Copy(ptr, bytes, 0, bytes.Length);
            return new MemoryStream(bytes, false);
        }
        finally { GlobalUnlock(handle); }
    }

    static MemoryStream? CopyStream(nint handle, int limit)
    {
        var stream = (IStream)Marshal.GetObjectForIUnknown(handle);
        nint count = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            try { stream.Seek(0, 0, 0); } catch (COMException) { } // Some streams are forward-only.
            var result = new MemoryStream();
            var chunk = new byte[65536];
            while (result.Length <= limit)
            {
                Marshal.WriteInt32(count, 0);
                stream.Read(chunk, chunk.Length, count);
                int n = Marshal.ReadInt32(count);
                if (n == 0) { result.Position = 0; return result; }
                if (n < 0 || n > chunk.Length || result.Length + n > limit) return null;
                result.Write(chunk, 0, n);
            }
            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(count);
            if (Marshal.IsComObject(stream)) Marshal.ReleaseComObject(stream);
        }
    }

    static MemoryStream? Read(ComData data, string format, int index, int limit, int declared = 0)
    {
        var request = new FORMATETC
        {
            cfFormat = unchecked((short)DataFormats.GetDataFormat(format).Id),
            dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = index,
            tymed = TYMED.TYMED_HGLOBAL | TYMED.TYMED_ISTREAM
        };
        try
        {
            data.GetData(ref request, out var medium);
            try
            {
                if (medium.unionmember == 0) return null;
                return medium.tymed switch
                {
                    TYMED.TYMED_HGLOBAL => CopyGlobal(medium.unionmember, limit, declared),
                    TYMED.TYMED_ISTREAM => CopyStream(medium.unionmember, limit),
                    _ => null
                };
            }
            finally { ReleaseStgMedium(ref medium); }
        }
        catch (Exception) { return null; }
    }

    internal static bool Add(ComData data, PictureOffer offer, bool wide)
    {
        // FILEGROUPDESCRIPTOR starts with a DWORD count, followed by fixed-size
        // FILEDESCRIPTOR records. The name starts 72 bytes into each record.
        using var group = Read(data, wide ? "FileGroupDescriptorW" : "FileGroupDescriptor", -1, 1 << 20);
        if (group == null || group.Length < 4) return false;
        byte[] list = group.ToArray();
        int count = BitConverter.ToInt32(list), stride = wide ? 592 : 332;
        if (count < 1 || count > (list.Length - 4) / stride) return false;
        int remaining = (int)PackFiles.MaxImage; // Bound total memory held for virtual files.
        offer.Rejected += Math.Max(0, count - PictureOffer.Limit);
        for (int i = 0; i < Math.Min(count, PictureOffer.Limit); i++)
        {
            int pos = 4 + i * stride;
            int flags = BitConverter.ToInt32(list, pos);
            long size = (flags & 0x40) == 0 ? 0 :
                ((long)BitConverter.ToUInt32(list, pos + 64) << 32) | BitConverter.ToUInt32(list, pos + 68);
            string file = (wide ? Encoding.Unicode : Encoding.Latin1)
                .GetString(list, pos + 72, stride - 72).Split('\0')[0];
            if (size < 0 || size > remaining || remaining == 0 || !PictureTransfer.ImageName(file) ||
                Read(data, "FileContents", i, remaining, (int)size) is not { } bytes)
            {
                offer.Rejected++;
                continue;
            }
            remaining -= (int)bytes.Length;
            offer.Pictures.Add([new PictureSource(bytes, Path.GetExtension(file))]);
        }
        return true;
    }
}
