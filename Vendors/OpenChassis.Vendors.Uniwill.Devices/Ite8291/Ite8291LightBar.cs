using Serilog;
using OpenChassis.Platform.Devices;

namespace OpenChassis.Vendors.Uniwill.Devices.Ite8291
{
    /// <summary>The strip on the front: zone 2, on a collection of its own.</summary>
    internal sealed class Ite8291LightBar : ILightBar
    {
        private const byte Zone = 0x02;
        private const byte ZoneMask = 0x22;
        private const int MaxSpeed = 11;

        private readonly IHidPort _port;

        public Ite8291LightBar(IHidPort port) => _port = port;

        public void TurnOn(byte r, byte g, byte b, int brightness, LightBarEffect effect, int speed)
        {
            Send(0x1A, Zone, 0x01, 0x04, 0x00, 0x00, 0x00, 0x01);
            Update(r, g, b, brightness, effect, speed);
        }

        public void Update(byte r, byte g, byte b, int brightness, LightBarEffect effect, int speed)
        {
            SetColor(r, g, b, brightness);

            // The controller counts the effects from 1, and its speed runs from fast to slow.
            SendMode((byte)(effect + 1), (byte)(MaxSpeed - Math.Clamp(speed, 0, MaxSpeed)), brightness);
        }

        public void SetColor(byte r, byte g, byte b, int brightness)
        {
            Send(0x14, Zone, 0x01, r, g, b);
            SendMode(effect: 0x01, speed: 0x01, brightness);
        }

        public void TurnOff()
        {
            Send(0x08, 0x05);
            Send(0x08, 0x01, Zone);
            Send(0x1A, Zone, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01);
        }

        private void SendMode(byte effect, byte speed, int brightness) =>
            Send(0x08, ZoneMask, effect, speed, (byte)Math.Clamp(brightness, 0, 100), 0x01);

        private void Send(params ReadOnlySpan<byte> command)
        {
            var report = new byte[Ite8291Lighting.FeatureReportSize];
            command.CopyTo(report.AsSpan(1));
            if (!_port.SetFeature(report))
                Log.Debug("[ITE8291] light bar report refused: {Report}", Convert.ToHexString(report));
        }
    }
}
