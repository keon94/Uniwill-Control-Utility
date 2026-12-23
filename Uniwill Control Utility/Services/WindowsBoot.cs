using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Uniwill_Control_Utility.Services;

/// <summary>Names the running Windows boot, for work that is done once per boot.</summary>
internal static class WindowsBoot
{
    /// <summary>KUSER_SHARED_DATA.BootId: Windows maps it into every process and counts it up on each boot.</summary>
    public static string Id() => Marshal.ReadInt32(new IntPtr(0x7FFE02C4)).ToString(CultureInfo.InvariantCulture);
}