using System.Globalization;
using System.Text.RegularExpressions;
using Serilog;
using OpenChassis.Platform.Devices;

namespace OpenChassis.Vendors.Uniwill.Devices.Ite8291
{
    /// <summary>
    /// The ITE 8291 in Uniwill's laptops, which lights the keyboard and the front light bar. It is
    /// a USB HID device with a collection for each; the EC has no part in it. The protocol is
    /// described in wiki/protocols/ite-8291-keyboard-hid-protocol.md.
    /// </summary>
    internal sealed class Ite8291Lighting : ILaptopLighting
    {
        public const int FeatureReportSize = 9;

        private const string VendorMark = "vid_048d";
        private const ushort KeyboardUsage = 1;
        private const ushort LightBarUsage = 2;
        private const ushort StreamUsagePage = 0xFF03;

        private readonly IHidPort[] _ports;

        internal Ite8291Lighting(IHidPort keyboard, IHidPort? lightBar, IHidPort? stream)
        {
            _ports = new[] { keyboard, lightBar, stream }.OfType<IHidPort>().Distinct().ToArray();

            var writes = new Lock();
            Keyboard = new Ite8291Keyboard(keyboard, stream is null ? null : new Ite8291Stream(stream, writes), writes);
            LightBar = lightBar is null ? null : new Ite8291LightBar(lightBar);
        }

        public IKeyboardBacklight Keyboard { get; }

        public ILightBar? LightBar { get; }

        /// <summary>Null when the keyboard's collection is not there, as for a moment after waking up, or refuses access.</summary>
        public static Ite8291Lighting? Open()
        {
            var collections = new List<Collection>();
            foreach (string path in HidPort.Find(VendorMark))
            {
                if (HidPort.ReadCapabilities(path) is not { } caps)
                    continue;

                var collection = new Collection(path, caps.Usage, caps.UsagePage, caps.FeatureLength);
                Log.Information("[ITE8291] {Path}: usage 0x{Usage:X4}, page 0x{Page:X4}, feature {Feature}, stream score {Score}",
                    path, caps.Usage, caps.UsagePage, caps.FeatureLength, collection.StreamScore);
                collections.Add(collection);
            }

            List<Collection> lights = collections.Where(c => c.FeatureLength == FeatureReportSize).ToList();
            string? lightBarPath = lights.Find(c => c.Usage == LightBarUsage)?.Path;
            string? keyboardPath = lights.Find(c => c.Usage == KeyboardUsage)?.Path
                ?? (lightBarPath is null ? lights.FirstOrDefault()?.Path : null);
            string? streamPath = collections.Where(c => c.StreamScore > 0).MaxBy(c => c.StreamScore)?.Path;

            HidPort? keyboard = keyboardPath is null ? null : HidPort.Open(keyboardPath);
            if (keyboard is null)
                return null;

            // Two handles on one collection would fight over it.
            HidPort? stream = streamPath is null ? null : streamPath == keyboardPath ? keyboard : HidPort.Open(streamPath);
            return new Ite8291Lighting(keyboard, lightBarPath is null ? null : HidPort.Open(lightBarPath), stream);
        }

        public void Dispose()
        {
            foreach (IHidPort port in _ports)
                port.Dispose();
        }

        private sealed record Collection(string Path, ushort Usage, ushort UsagePage, ushort FeatureLength)
        {
            /// <summary>
            /// Which collection takes streamed frames: page 0xFF03, else USB interface 1. Product
            /// 0x600B is preferred. Interface 0 never does. 0 means not at all.
            /// </summary>
            public int StreamScore
            {
                get
                {
                    int score = UsagePage == StreamUsagePage ? 3 : ReadHex("MI_", 2) == 1 ? 2 : 0;
                    return score > 0 && ReadHex("PID_", 4) == 0x600B ? score + 1 : score;
                }
            }

            private int? ReadHex(string mark, int digits)
            {
                Match match = Regex.Match(Path, $"{mark}([0-9a-f]{{{digits}}})", RegexOptions.IgnoreCase);
                return match.Success ? int.Parse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : null;
            }
        }
    }
}
