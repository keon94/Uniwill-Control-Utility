namespace OpenChassis.Storage;

/// <summary>
/// OpenChassis' configuration: text values (each caller's own serialized form) under a section and
/// a key. Every call is one transaction, so a write never half-lands and two writers to
/// different keys never undo each other. Business code depends on this, never on SQLite.
/// </summary>
public interface IConfigStore
{
    /// <summary>A section's values by key; empty when it has none.</summary>
    IReadOnlyDictionary<string, string> Read(string section);

    /// <summary>Writes the given keys of a section in one transaction; a null value removes its key.</summary>
    void Write(string section, IReadOnlyDictionary<string, string?> values);

    /// <summary>Makes a section hold exactly the given values, in one transaction.</summary>
    void Replace(string section, IReadOnlyDictionary<string, string> values);

    /// <summary>
    /// Reads one key, lets <paramref name="change"/> compute its new value from the current
    /// one (null when absent) and writes it, with no other write in between. A null result
    /// removes the key. Returns what was written.
    /// </summary>
    string? Update(string section, string key, Func<string?, string?> change);
}
