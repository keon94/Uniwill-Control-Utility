using System;

namespace OpenChassis.Core.Ec
{
    /// <summary>
    /// Which firmware variables the engine writes for a caller. The pipe admits every interactive
    /// user and the caller names the variable, so only the one family OpenChassis needs is allowed.
    /// </summary>
    public static class NvramWritePolicy
    {
        /// <summary>
        /// The OEM firmware variable family the NVRAM verbs may write. Both NVRAM
        /// rows (the CPU Advanced Performance Menu and the GPU mux's
        /// firmware-visible mirror) live in this one entry; a write to any other
        /// GUID is a firmware-variable brick and is refused.
        /// </summary>
        public const string OemMagicVariableGuid = "{9F33F85C-13CA-4FD1-9C4A-96217722C593}";

        /// <summary>
        /// True for the NVRAM GUIDs the raw get/set verbs may write. Comparison
        /// normalizes the brace/hyphen/case variants callers carry (the app writes
        /// braced lowercase, Windows reports bare) so the allowlist cannot be
        /// bypassed by formatting.
        /// </summary>
        public static bool IsAllowed(string guid)
        {
            return string.Equals(NormalizeGuid(guid), NormalizeGuid(OemMagicVariableGuid),
                StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeGuid(string guid)
        {
            if (string.IsNullOrWhiteSpace(guid))
                return string.Empty;

            return guid.Replace("{", "").Replace("}", "").Replace("-", "").Trim();
        }
    }
}
