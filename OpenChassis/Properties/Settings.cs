using System.Configuration;
using OpenChassis.Services;

namespace OpenChassis.Properties
{
    /// <summary>The app's settings live in the config store, not in a per-version user.config.</summary>
    [SettingsProvider(typeof(StoreSettingsProvider))]
    internal sealed partial class Settings
    {
    }
}
