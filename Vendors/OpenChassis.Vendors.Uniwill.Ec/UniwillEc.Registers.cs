using static OpenChassis.Core.Ec.Generated.EcVault;

namespace OpenChassis.Vendors.Uniwill.Ec
{
    // Single registers and blocks, each access under the lock or inside a caller that holds it.
    public sealed partial class UniwillEc
    {
        /// <summary>
        /// Reads a single register through the transport. Callers hold <see cref="_lock"/>
        /// when a sequence of reads and writes must stay contiguous for the EC state machine.
        /// </summary>
        private byte ReadECInternal(ushort address)
        {
            return _transport.Read(address);
        }

        /// <summary>Writes a single register through the transport.</summary>
        private void WriteECInternal(ushort address, byte value)
        {
            _transport.Write(address, value);
        }

        /// <summary>
        /// Writes a byte directly to EC without the outer lock (used internally by Activate).
        /// </summary>
        private void WriteECRaw(ushort address, byte value)
        {
            try
            {
                WriteECInternal(address, value);
            }
            catch
            {
                TryReconnect();
                WriteECInternal(address, value);
            }
            Thread.Sleep(EcDelayMs);
        }

        private byte ReadECRaw(ushort address)
        {
            try
            {
                return ReadECInternal(address);
            }
            catch
            {
                TryReconnect();
                return ReadECInternal(address);
            }
        }

        /// <summary>
        /// Writes multiple bytes directly to EC without the outer lock (used by Activate step 5).
        /// </summary>
        private void WriteECRegistersRaw(ushort startAddress, byte[] data)
        {
            for (int i = 0; i < data.Length; i++)
            {
                WriteECRaw((ushort)(startAddress + i), data[i]);
            }
        }

        /// <summary>
        /// Reads a single byte from the EC at the specified address.
        /// </summary>
        public byte ReadECRegister(ushort address)
        {
            EnsureInitialized();
            lock (_lock)
            {
                return ReadECInternal(address);
            }
        }

        /// <summary>
        /// Writes a single byte to the EC at the specified address.
        /// </summary>
        public void WriteECRegister(ushort address, byte value)
        {
            EnsureInitialized();
            lock (_lock)
            {
                WriteECInternal(address, value);
            }
        }

        /// <summary>
        /// The largest block one read may ask for. Every fan table is 16 bytes
        /// (EcVault.EC_TABLE_LENGTH); this is four times the largest legitimate
        /// block. The count comes from a pipe verb, so it is caller-chosen, and an
        /// unbounded one held the EC lock for minutes (one delay per byte) until
        /// the watchdog killed the service mid-write.
        /// </summary>
        public const int MaxBlockBytes = 64;

        /// <summary>
        /// Reads multiple bytes starting at the given address. Refuses a count
        /// outside 1..<see cref="MaxBlockBytes"/> and a range past the 16-bit
        /// address space before taking the lock.
        /// </summary>
        public byte[] ReadECRegisters(ushort startAddress, int count)
        {
            if (count < 1 || count > MaxBlockBytes)
            {
                throw new ArgumentOutOfRangeException(nameof(count), count,
                    $"an EC block read must be 1..{MaxBlockBytes} bytes");
            }

            // (ushort)(startAddress + i) wraps silently: without this, a read at
            // 0xFFFF reads register 0x0000 instead of failing.
            if (startAddress + count - 1 > ushort.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(count), count,
                    $"the block read starts at 0x{startAddress:X4} and runs past the 16-bit address space");
            }

            EnsureInitialized();
            byte[] data = new byte[count];
            lock (_lock)
            {
                for (int i = 0; i < count; i++)
                {
                    data[i] = ReadECInternal((ushort)(startAddress + i));
                    Thread.Sleep(EcDelayMs);
                }
            }
            return data;
        }

        /// <summary>
        /// Writes multiple bytes starting at the given address.
        /// </summary>
        public void WriteECRegisters(ushort startAddress, byte[] data)
        {
            EnsureInitialized();
            lock (_lock)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    WriteECInternal((ushort)(startAddress + i), data[i]);
                    Thread.Sleep(EcDelayMs);
                }
            }
        }

        private void WriteECRegisterChecked(ushort address, byte value)
        {
            EnsureInitialized();
            lock (_lock)
            {
                WriteECInternal(address, value);
                Thread.Sleep(EcDelayMs);
            }
        }

        private void WriteECRegistersChecked(ushort startAddress, byte[] data)
        {
            EnsureInitialized();
            lock (_lock)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    WriteECInternal((ushort)(startAddress + i), data[i]);
                    Thread.Sleep(EcDelayMs);
                }
            }
        }
    }
}
