using System.Runtime.CompilerServices;
using UCU.Platform;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests;

/// <summary>The tests run as on this laptop, whatever computer builds them.</summary>
internal static class TestLaptop
{
    public static Machine Machine { get; } = new("Eluktronics Inc.", "HYDROC-16 G2", "HYDROC-16", "", CpuVendor.Amd, "");

    [ModuleInitializer]
    internal static void Use() => ThisLaptop.Identify(Machine);
}
