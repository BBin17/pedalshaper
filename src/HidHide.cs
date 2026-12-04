using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace HePedalCurves;

internal sealed class HidHide : IDisposable
{
    public const uint Applications = 2048;
    public const uint Blocked = 2050;
    public const uint Active = 2052;
    public const uint Inverse = 2054;

    private readonly SafeFileHandle handle;

    private HidHide(SafeFileHandle handle) => this.handle = handle;

    public static HidHide Open()
    {
        const uint genericRead = 0x80000000, shareReadWriteDelete = 7, openExisting = 3;
        var handle = CreateFile(@"\\.\HidHide", genericRead, shareReadWriteDelete,
            IntPtr.Zero, openExisting, 0, IntPtr.Zero);
        if (!handle.IsInvalid) return new HidHide(handle);
        var error = Marshal.GetLastWin32Error();
        handle.Dispose();
        if (error is 2 or 3)
            throw new PedalIsolationException(new("请重新运行安装包准备游戏输出，并在 Windows 重启后再试。",
                "Run Setup to prepare game output, then restart Windows and try again."));
        throw new Win32Exception(error);
    }

    public string[] ReadList(uint property)
    {
        int size = Request(property, null, null);
        if (size == 0) return [];
        var bytes = new byte[size];
        int written = Request(property, null, bytes);
        return Encoding.Unicode.GetString(bytes, 0, written).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    public void ChangeList(uint property, string entry, bool add)
    {
        var entries = ReadList(property).ToList();
        var index = entries.FindIndex(item => string.Equals(item, entry, StringComparison.OrdinalIgnoreCase));
        if (add && index < 0)
            entries.Add(entry);
        else if (!add && index >= 0)
            entries.RemoveAt(index);
        else
            return;
        var data = Encoding.Unicode.GetBytes(string.Join('\0', entries) + "\0\0");
        Request(property + 1, data, null);
    }

    public bool ReadFlag(uint property)
    {
        var data = new byte[1];
        if (Request(property, null, data) != 1) throw new IOException("Invalid HidHide status.");
        return data[0] != 0;
    }

    public void WriteFlag(uint property, bool enabled) => Request(property + 1, [enabled ? (byte)1 : (byte)0], null);

    private int Request(uint property, byte[]? input, byte[]? output)
    {
        // HidHide's public CTL_CODE contract uses METHOD_BUFFERED and FILE_READ_DATA.
        uint code = (32769u << 16) | (1u << 14) | (property << 2);
        if (!DeviceIoControl(handle, code, input, input?.Length ?? 0, output, output?.Length ?? 0,
            out int bytes, IntPtr.Zero))
            throw new Win32Exception();
        return bytes;
    }

    public void Dispose() => handle.Dispose();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[]? input, int inputSize,
        [Out] byte[]? output, int outputSize, out int returned, IntPtr overlapped);
}
