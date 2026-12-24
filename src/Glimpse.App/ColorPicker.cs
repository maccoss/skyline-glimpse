using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Glimpse.Plotting;

namespace Glimpse.App;

/// <summary>Windows' own color dialog (WPF has none), called directly rather than bringing in Windows Forms.</summary>
internal static class ColorPicker
{
    private const int RgbInit = 0x1, FullOpen = 0x2;

    /// <summary>The dialog's 16 custom colors, kept while Glimpse runs: they start white, as in Windows' own programs.</summary>
    private static readonly int[] Custom = Enumerable.Repeat(0xFFFFFF, 16).ToArray();

    /// <summary>The color picked, as #RRGGBB, starting from <paramref name="current"/>; null when cancelled.</summary>
    public static string? Pick(Window owner, string current)
    {
        var start = TraceColors.ToColor(current);
        var custom = GCHandle.Alloc(Custom, GCHandleType.Pinned);
        try
        {
            var choose = new ChooseColorData
            {
                StructSize = Marshal.SizeOf<ChooseColorData>(),
                Owner = new WindowInteropHelper(owner).Handle,
                Result = start.R | start.G << 8 | start.B << 16,    // a COLORREF is 0x00BBGGRR
                CustomColors = custom.AddrOfPinnedObject(),
                Flags = RgbInit | FullOpen,
            };
            if (!ChooseColor(ref choose))
                return null;
            var c = choose.Result;
            return $"#{c & 0xFF:X2}{c >> 8 & 0xFF:X2}{c >> 16 & 0xFF:X2}";
        }
        finally
        {
            custom.Free();
        }
    }

    /// <summary>CHOOSECOLORW (commdlg.h).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ChooseColorData
    {
        public int StructSize;
        public IntPtr Owner;
        public IntPtr Instance;
        public int Result;
        public IntPtr CustomColors;
        public int Flags;
        public IntPtr CustomData;
        public IntPtr Hook;
        public IntPtr TemplateName;
    }

    [DllImport("comdlg32.dll", EntryPoint = "ChooseColorW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChooseColor(ref ChooseColorData data);
}
