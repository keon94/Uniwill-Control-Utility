using System.Configuration;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Properties
{
    /// <summary>The app's settings live in the config store, not in a per-version user.config.</summary>
    [SettingsProvider(typeof(StoreSettingsProvider))]
    internal sealed partial class Settings
    {
    }
}
