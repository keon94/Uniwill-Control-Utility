using System.ComponentModel;
using OpenChassis.Contracts;
using OpenChassis.Core.Ec;
using OpenChassis.Hardware.Ec;

namespace OpenChassis.Engine
{
    /// <summary>
    /// Owns the one <see cref="ILaptopEc"/> instance and the two steps that make it
    /// usable: opening the driver handle and running the EC activation handshake.
    ///
    /// The service starts before the EC is necessarily ready (the ACPI driver loads
    /// during boot), so initialization is lazy and retryable: the first verb that
    /// needs the EC opens it, and a failure leaves the gate closed so the next verb
    /// tries again rather than caching a dead handle. The handshake is part of
    /// initialization because the app always ran it at startup: the EC ignores custom
    /// fan tables until it has been written, so an engine the app never touched has
    /// to be activated by whoever writes the first curve.
    /// </summary>
    public sealed class EcEngineGate : IDisposable
    {
        private readonly object _gate = new();
        private readonly Func<ILaptopEc> _create;
        private ILaptopEc? _ec;
        private bool _initialized;

        public EcEngineGate(Func<ILaptopEc> create)
        {
            _create = create;
        }

        /// <summary>
        /// A ready EC. Throws <see cref="EngineException"/> with
        /// <see cref="EngineErrorCode.HardwareUnavailable"/> when the driver cannot be
        /// opened, which the dispatcher turns into the error code the app shows as
        /// "hardware unavailable".
        /// </summary>
        public ILaptopEc Acquire()
        {
            lock (_gate)
            {
                if (_initialized)
                    return _ec!;

                _ec ??= _create();

                if (!_ec.Open())
                    throw new EngineException(EngineErrorCode.HardwareUnavailable,
                        "the EC driver could not be opened");

                // The activation handshake is write-only, so it is safe to repeat once
                // the handle is open; Open() succeeding means the EC answered.
                _ec.Activate();
                _initialized = true;
                return _ec;
            }
        }

        /// <summary>
        /// One capability of a ready EC, as in <c>Acquire(ec => ec.FanCurves)</c>. Throws
        /// <see cref="EngineErrorCode.NotSupported"/> when this laptop has none.
        /// </summary>
        public T Acquire<T>(Func<ILaptopEc, T?> capability) where T : class =>
            capability(Acquire())
                ?? throw new EngineException(EngineErrorCode.NotSupported, $"this laptop's EC has no {typeof(T).Name}");

        /// <summary>
        /// Whether the EC can be reached, without throwing. <c>engine.is_hardware_available</c>
        /// answers from this, and a false here is what the app shows as the degraded
        /// banner instead of an exception per page.
        /// </summary>
        public bool TryProbe()
        {
            try
            {
                Acquire();
                return true;
            }
            catch (Exception ex) when (ex is EngineException or Win32Exception or InvalidOperationException)
            {
                return false;
            }
        }

        /// <summary>
        /// Drops the initialized state so the next <see cref="Acquire"/> reopens the handle
        /// and re-runs the activation handshake. The EC supervisor calls this after a resume
        /// (the device state can be stale) and when manual control went off (the EC reset
        /// itself). The handshake is write-only and idempotent, so repeating it is safe.
        /// </summary>
        public void Invalidate()
        {
            lock (_gate)
            {
                _initialized = false;
                _ec?.ResetActivation();
            }
        }

        /// <summary>The platform the engine resolved, initializing the engine if needed.</summary>
        public EcPlatform Platform => Acquire().Platform;

        public void Dispose()
        {
            lock (_gate)
            {
                _ec?.Dispose();
                _ec = null;
                _initialized = false;
            }
        }
    }
}
