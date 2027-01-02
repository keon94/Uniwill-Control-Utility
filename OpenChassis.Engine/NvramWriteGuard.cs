using Serilog;
using OpenChassis.Contracts;
using OpenChassis.Core.Ec;

namespace OpenChassis.Engine
{
    /// <summary>Enforcement mode for the firmware-variable gate (see <see cref="EngineRuntimeOptions.NvramWriteGate"/>).</summary>
    public enum NvramWriteGateMode
    {
        /// <summary>Refuse the write with <see cref="EngineErrorCode.BadRequest"/>.</summary>
        Enforce,
        /// <summary>Log the refusal and let the write through — field debugging of a too-strict allowlist.</summary>
        ReportOnly,
    }

    /// <summary>
    /// Checks a firmware-variable write against <see cref="NvramWritePolicy"/> before it happens.
    /// A refusal reaches the caller as <see cref="EngineErrorCode.BadRequest"/>.
    /// </summary>
    public sealed class NvramWriteGuard
    {
        private readonly NvramWriteGateMode _mode;

        public NvramWriteGuard(EngineRuntimeOptions options)
        {
            _mode = options.NvramWriteGate;
        }

        public void Check(string guid)
        {
            if (NvramWritePolicy.IsAllowed(guid))
                return;

            if (_mode == NvramWriteGateMode.ReportOnly)
            {
                Log.Warning("[Gate] firmware variable {Guid} is outside the allowlist — allowing (gate=report-only)", guid);
                return;
            }

            throw new ProtocolViolationException($"writing firmware variable '{guid}' is outside the engine's allowlist");
        }
    }
}
