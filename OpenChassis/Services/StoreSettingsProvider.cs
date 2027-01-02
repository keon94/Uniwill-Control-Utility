using System.Collections.Generic;
using System.Collections.Specialized;
using System.Configuration;
using System.Linq;
using OpenChassis.Storage;

namespace OpenChassis.Services
{
    /// <summary>
    /// Keeps <see cref="Properties.Settings"/> in the <see cref="ConfigDatabase.Store"/>, section
    /// <see cref="Section"/>, one row per setting in its usual string form. A save writes only
    /// the settings changed since the last one, in one transaction, so two parts of the app
    /// saving different settings never undo each other. A setting with no row has its default.
    /// </summary>
    internal sealed class StoreSettingsProvider : SettingsProvider
    {
        public const string Section = "settings";

        public override string ApplicationName { get; set; } = "OpenChassis";

        public override void Initialize(string? name, NameValueCollection? config) =>
            base.Initialize(name ?? nameof(StoreSettingsProvider), config);

        public override SettingsPropertyValueCollection GetPropertyValues(SettingsContext context, SettingsPropertyCollection collection)
        {
            IReadOnlyDictionary<string, string> stored = ConfigDatabase.Store.Read(Section);
            var values = new SettingsPropertyValueCollection();
            foreach (SettingsProperty property in collection)
            {
                var value = new SettingsPropertyValue(property) { IsDirty = false };
                if (stored.TryGetValue(property.Name, out string? text))
                {
                    value.SerializedValue = text;
                    value.Deserialized = false;
                }
                values.Add(value);
            }
            return values;
        }

        public override void SetPropertyValues(SettingsContext context, SettingsPropertyValueCollection collection)
        {
            List<SettingsPropertyValue> changed = collection.Cast<SettingsPropertyValue>().Where(value => value.IsDirty).ToList();
            ConfigDatabase.Store.Write(Section, changed.ToDictionary(value => value.Name, value => (string?)(value.SerializedValue as string)));
            foreach (SettingsPropertyValue value in changed)
                value.IsDirty = false;
        }
    }
}
