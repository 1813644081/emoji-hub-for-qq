#if VERIFY
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows;
using ComData = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Kiku;

// A minimal OLE source with no paths. It only hands out FileContents for the
// requested index, once via a memory handle and once via an IStream.
internal sealed class VirtualSource(byte[] gif, byte[] png) : ComData, System.Windows.IDataObject
{
    [DllImport("shlwapi.dll")] static extern nint SHCreateMemStream(byte[] bytes, uint length);
    [DllImport("kernel32.dll")] static extern nint GlobalAlloc(uint flags, nuint size);
    [DllImport("kernel32.dll")] static extern nint GlobalLock(nint handle);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(nint handle);

    internal int Reads { get; private set; }
    internal bool InvalidCount { get; set; }

    static STGMEDIUM Native(byte[] b, bool stream)
    {
        if (stream)
            return new STGMEDIUM { tymed = TYMED.TYMED_ISTREAM, unionmember = SHCreateMemStream(b, (uint)b.Length) };
        nint handle = GlobalAlloc(0x42, (nuint)b.Length);
        try { Marshal.Copy(b, 0, GlobalLock(handle), b.Length); }
        finally { GlobalUnlock(handle); }
        return new STGMEDIUM { tymed = TYMED.TYMED_HGLOBAL, unionmember = handle };
    }

    public void GetData(ref FORMATETC request, out STGMEDIUM medium)
    {
        string format = DataFormats.GetDataFormat((ushort)request.cfFormat).Name;
        if (format == "FileGroupDescriptorW" && request.lindex == -1)
        {
            var group = new byte[4 + 592 * 4];
            BitConverter.GetBytes(InvalidCount ? int.MaxValue : 4).CopyTo(group, 0);
            void Add(int i, string name, int size)
            {
                int pos = 4 + i * 592;
                group[pos] = 0x40;
                BitConverter.GetBytes(size).CopyTo(group, pos + 68);
                Encoding.Unicode.GetBytes(name).CopyTo(group, pos + 72);
            }
            Add(0, "动画.jpg", gif.Length);
            Add(1, "普通.png", png.Length);
            Add(2, "跳过.exe", png.Length);
            Add(3, "太大.gif", int.MaxValue);
            medium = Native(group, false);
            return;
        }
        Reads++;
        if (format == "FileContents" && request.lindex == 0) medium = Native(gif, true);
        else if (format == "FileContents" && request.lindex == 1) medium = Native(png, false);
        else throw new COMException();
    }

    public string[] GetFormats(bool autoConvert) => ["FileGroupDescriptorW", "FileContents"];
    public string[] GetFormats() => GetFormats(false);
    public bool GetDataPresent(string format, bool autoConvert) => Array.IndexOf(GetFormats(), format) >= 0;
    public bool GetDataPresent(string format) => GetDataPresent(format, false);
    public bool GetDataPresent(Type format) => false;
    public object? GetData(string format, bool autoConvert) => null;
    public object? GetData(string format) => null;
    public object? GetData(Type format) => null;
    public void SetData(object data) => throw new NotSupportedException();
    public void SetData(string format, object data) => throw new NotSupportedException();
    public void SetData(string format, object data, bool autoConvert) => throw new NotSupportedException();
    public void SetData(Type format, object data) => throw new NotSupportedException();
    public int QueryGetData(ref FORMATETC format) => throw new NotSupportedException();
    public int GetCanonicalFormatEtc(ref FORMATETC from, out FORMATETC to) => throw new NotSupportedException();
    public void GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) => throw new NotSupportedException();
    public void SetData(ref FORMATETC format, ref STGMEDIUM medium, bool release) => throw new NotSupportedException();
    public IEnumFORMATETC EnumFormatEtc(DATADIR dir) => throw new NotSupportedException();
    public int DAdvise(ref FORMATETC fmt, ADVF flags, IAdviseSink sink, out int id) => throw new NotSupportedException();
    public void DUnadvise(int id) => throw new NotSupportedException();
    public int EnumDAdvise(out IEnumSTATDATA? list) => throw new NotSupportedException();
}
#endif
