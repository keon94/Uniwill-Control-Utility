using OpenChassis.Platform.Devices;

namespace OpenChassis.Vendors.Uniwill.Devices.Ite8291
{
    /// <summary>
    /// Streams whole frames, as BetterRGB (better_rgb.c) does. A frame is 512 bytes, laid out by
    /// the controller's own key positions. Brightness is part of the frame: the controller stays
    /// at its maximum.
    /// </summary>
    internal sealed class Ite8291Stream : IKeyboardStream
    {
        private const int FrameSize = 512;
        private const int ChunkSize = 64;

        private readonly IHidPort _port;
        private readonly Lock _writes;

        public Ite8291Stream(IHidPort port, Lock writes)
        {
            _port = port;
            _writes = writes;
        }

        public bool Start()
        {
            lock (_writes)
            {
                return _port.SetFeature([0x00, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x00, 0x00])
                    && _port.Write(new byte[1 + ChunkSize])
                    && _port.SetFeature([0x00, 0x08, 0x02, 0x33, 0x00, 0x32, 0x00, 0x00, 0x00]);
            }
        }

        public bool Send(byte[] frame)
        {
            if (frame.Length != FrameSize)
                return false;

            // One lock for the whole frame: the sender paces itself by how long this takes.
            lock (_writes)
            {
                if (!_port.SetFeature([0x00, 0x12, 0x00, 0x00, 0x08, 0x00, 0x00, 0x00, 0x00]))
                    return false;

                var chunk = new byte[1 + ChunkSize];
                for (int at = 0; at < FrameSize; at += ChunkSize)
                {
                    Array.Copy(frame, at, chunk, 1, ChunkSize);
                    if (!_port.Write(chunk))
                        return false;
                }
                return true;
            }
        }

        public void Stop()
        {
            lock (_writes)
            {
                _port.SetFeature([0x00, 0x09, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]);
                _port.SetFeature([0x00, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x00, 0x00]);
                _port.SetFeature([0x00, 0x08, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]);
                _port.SetFeature([0x00, 0x1A, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01]);
            }
        }
    }
}
