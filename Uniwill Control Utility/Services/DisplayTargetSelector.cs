using System;
using System.Collections.Generic;
using System.Linq;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>One active display path: its source's GDI name and whether its target is a built-in panel.</summary>
    internal readonly record struct DisplayPath(string GdiName, bool IsInternal);

    /// <summary>
    /// Picks the laptop's internal panel from the display paths Windows reports. Each path
    /// carries both the GDI name and the target's output technology, so no list has to be
    /// lined up against Screen.AllScreens by index. That index walk picked an external
    /// monitor whenever Windows numbered the screens in a different order (2026-12-10: the
    /// MSI on DISPLAY6 listed first, every "internal panel" refresh write landed on it).
    /// </summary>
    internal static class DisplayTargetSelector
    {
        /// <summary>The internal panel's GDI name, or null when it is not an attached screen (lid closed, external-only).</summary>
        public static string? InternalPanel(IEnumerable<DisplayPath> paths, IReadOnlyCollection<string> screenDeviceNames)
        {
            foreach (var path in paths)
            {
                if (path.IsInternal
                    && !string.IsNullOrEmpty(path.GdiName)
                    && screenDeviceNames.Contains(path.GdiName, StringComparer.OrdinalIgnoreCase))
                {
                    return path.GdiName;
                }
            }
            return null;
        }

        /// <summary>True when the named screen is driven by a built-in panel path.</summary>
        public static bool IsInternal(IEnumerable<DisplayPath> paths, string? deviceName) =>
            deviceName is not null
            && paths.Any(path => path.IsInternal && string.Equals(path.GdiName, deviceName, StringComparison.OrdinalIgnoreCase));

        /// <summary>The internal panel, else the primary screen (the legacy target when no panel is attached).</summary>
        public static string? LaptopScreen(IEnumerable<DisplayPath> paths, IReadOnlyCollection<string> screenDeviceNames, string? primaryDeviceName) =>
            InternalPanel(paths, screenDeviceNames) ?? primaryDeviceName;
    }
}
