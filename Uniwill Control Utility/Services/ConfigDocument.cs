using System;
using System.Collections.Generic;
using UCU.Storage;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// One settings document of the config store: a row of section <see cref="Section"/>,
    /// keyed by its name, holding the owner's own JSON text. A device page's settings are one
    /// document, read and written whole; each write is one transaction.
    /// </summary>
    public sealed class ConfigDocument
    {
        public const string Section = "documents";

        private readonly IConfigStore _store;

        public ConfigDocument(IConfigStore store, string name)
        {
            _store = store;
            Name = name;
        }

        /// <summary>The app's own document of this name.</summary>
        public static ConfigDocument Named(string name) => new(ConfigDatabase.Store, name);

        public string Name { get; }

        /// <summary>The document's text; null while it was never written.</summary>
        public string? Read() => _store.Read(Section).TryGetValue(Name, out string? json) ? json : null;

        public void Write(string json) => _store.Write(Section, new Dictionary<string, string?> { [Name] = json });

        public void Delete() => _store.Write(Section, new Dictionary<string, string?> { [Name] = null });

        /// <summary>
        /// Moves text that no longer reads to "&lt;name&gt;.unreadable", in one transaction: the
        /// user's data is kept, and the owner starts from an empty document.
        /// </summary>
        public void SetAside(string text) =>
            _store.Write(Section, new Dictionary<string, string?> { [Name] = null, [Name + ".unreadable"] = text });

        /// <summary>Reads and rewrites the document under the store's write lock, so no other write lands between.</summary>
        public void Update(Func<string?, string> change) => _store.Update(Section, Name, change);
    }
}
