using Serilog;
using OpenChassis.Platform.Devices;

namespace OpenChassis.Vendors.Uniwill.Devices.Ite8291
{
    /// <summary>
    /// The keyboard's zone. <see cref="KeyboardEffect"/> and <see cref="KeyboardDirection"/> have
    /// the numbers this controller takes.
    /// </summary>
    internal sealed class Ite8291Keyboard : IKeyboardBacklight
    {
        private const int Rows = Ite8291KeyMap.Rows;
        private const int Columns = Ite8291KeyMap.Columns;

        /// <summary>Two bytes of padding, then the blue, green and red of each column.</summary>
        private const int RowReportSize = 2 + 3 * Columns;

        private const int MaxKeysBrightness = 50;
        private const byte MaxSpeed = 0x0B;

        private readonly IHidPort _port;
        private readonly Lock _writes;
        private int _brightness = 50;

        public Ite8291Keyboard(IHidPort port, IKeyboardStream? stream, Lock writes)
        {
            _port = port;
            _writes = writes;
            Stream = stream;
        }

        public IKeyboardStream? Stream { get; }

        public int KeyCount => Rows * Columns;

        public void TurnOn(byte r, byte g, byte b, int brightness)
        {
            lock (_writes)
            {
                byte level = Remember(brightness);
                EnableZone();
                SetColorAt(1, r, g, b);
                SendMode(0x00, KeyboardEffect.Static, 5, level, 0x00, 0x00);
                SendMode(0x02, KeyboardEffect.Static, 5, level, 0x08, 0x00);
            }
        }

        public void TurnOff()
        {
            lock (_writes)
            {
                Reset();
                Send(0x08, 0x05);
                Send(0x08, 0x01);
                Send(0x1A, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01);
            }
        }

        public void SetColor(byte r, byte g, byte b, int brightness)
        {
            lock (_writes)
            {
                SetColorAt(1, r, g, b);
                SendMode(0x02, KeyboardEffect.Static, 5, Remember(brightness), 0x08, 0x00);
            }
        }

        public void RunEffect(KeyboardEffect effect, byte r, byte g, byte b, int brightness, byte speed,
            KeyboardDirection direction, bool touchReactive)
        {
            lock (_writes)
            {
                byte level = Remember(brightness);
                if (effect == KeyboardEffect.Rainbow)
                {
                    RunRainbow(level);
                    return;
                }

                // The controller keeps what ran before it was opened: without the reset the old
                // colours flash up. An animated effect brings its own colours, so it gets black.
                Reset();
                if (effect == KeyboardEffect.Static)
                    SetColorAt(1, r, g, b);
                else
                    SetColorAt(1, 0, 0, 0);

                speed = Math.Min(speed, MaxSpeed);
                if (effect is KeyboardEffect.Random or KeyboardEffect.Ripple or KeyboardEffect.Aurora or KeyboardEffect.Spark)
                {
                    // For these the last byte says whether they answer key presses, and the first
                    // of the two reports below would spoil it.
                    SendMode(0x02, effect, speed, level, 0x08, touchReactive ? (byte)1 : (byte)0);
                }
                else
                {
                    SendMode(0x00, effect, speed, level, 0x00, 0x00);
                    SendMode(0x02, effect, speed, level, 0x08, (byte)direction);
                }

                EnableZone();
            }
        }

        public void SetPalette(IEnumerable<(byte R, byte G, byte B)> colors)
        {
            lock (_writes)
            {
                byte index = 1;
                foreach (var (r, g, b) in colors.Take(7))
                    SetColorAt(index++, r, g, b);
            }
        }

        public void SetKeysBrightness(int brightness)
        {
            lock (_writes)
            {
                Remember(brightness);
                EnterKeysMode();
            }
        }

        public void ShowKeys(IReadOnlyDictionary<int, (byte R, byte G, byte B)> colors)
        {
            if (colors.Count == 0)
                return;

            var grid = new (byte R, byte G, byte B)[Rows, Columns];
            foreach (var (key, color) in colors)
            {
                if (Ite8291KeyMap.Positions.TryGetValue(key, out var at))
                    grid[at.Row, at.Column] = color;
            }

            lock (_writes)
            {
                EnterKeysMode();
                SendGrid(grid);
            }
        }

        /// <summary>The controller's own Rainbow leaves the leftmost columns dark, so this draws it key by key.</summary>
        private void RunRainbow(byte level)
        {
            var grid = new (byte R, byte G, byte B)[Rows, Columns];
            for (int column = 0; column < Columns; column++)
            {
                (byte R, byte G, byte B) color = ColorOfHue(column * 360.0 / (Columns - 1) / 360.0);
                for (int row = 0; row < Rows; row++)
                    grid[row, column] = color;
            }

            // It takes single keys only once the zone is on and an effect runs.
            Reset();
            EnableZone();
            SetColorAt(1, 0, 0, 0);
            SendMode(0x00, KeyboardEffect.Static, 5, level, 0x00, 0x00);
            SendMode(0x02, KeyboardEffect.Static, 5, level, 0x08, 0x00);
            EnterKeysMode();
            SendGrid(grid);
        }

        private byte Remember(int brightness) => (byte)(_brightness = Math.Clamp(brightness, 0, 100));

        private void Reset()
        {
            Send(0x09, 0x02);
            Send(0x12, 0x00, 0x03);
        }

        private void EnableZone() => Send(0x1A, 0x00, 0x01, 0x04, 0x00, 0x00, 0x00, 0x01);

        private void SetColorAt(byte index, byte r, byte g, byte b) => Send(0x14, 0x00, index, r, g, b);

        private void SendMode(byte zone, KeyboardEffect effect, byte speed, byte brightness, byte flags, byte variant) =>
            Send(0x08, zone, (byte)effect, speed, brightness, flags, variant);

        /// <summary>
        /// Report id and command are both the command here, unlike everywhere else. That is how the
        /// Linux driver (hid-ite8291r3) sends these two.
        /// </summary>
        private void EnterKeysMode() => SendRaw(0x08, 0x08, 0x02, 0x33, 0x00, (byte)Math.Min(_brightness, MaxKeysBrightness));

        private void SendGrid((byte R, byte G, byte B)[,] grid)
        {
            for (int row = 0; row < Rows; row++)
            {
                SendRaw(0x16, 0x16, 0x00, (byte)row);

                var report = new byte[RowReportSize];
                for (int column = 0; column < Columns; column++)
                {
                    var (r, g, b) = grid[row, column];
                    report[2 + column] = b;
                    report[2 + Columns + column] = g;
                    report[2 + 2 * Columns + column] = r;
                }

                if (!_port.Write(report) && !_port.SetOutputReport(report))
                    Log.Debug("[ITE8291] keyboard row {Row} refused", row);
            }
        }

        private void Send(params ReadOnlySpan<byte> command) => SendRaw([0x00, .. command]);

        private void SendRaw(params ReadOnlySpan<byte> report)
        {
            var padded = new byte[Ite8291Lighting.FeatureReportSize];
            report.CopyTo(padded);
            if (!_port.SetFeature(padded))
                Log.Debug("[ITE8291] keyboard report refused: {Report}", Convert.ToHexString(padded));
        }

        /// <summary>The full, bright colour of a hue from 0 to 1.</summary>
        private static (byte R, byte G, byte B) ColorOfHue(double hue)
        {
            return (Channel(hue + 1.0 / 3.0), Channel(hue), Channel(hue - 1.0 / 3.0));

            static byte Channel(double t)
            {
                if (t < 0) t += 1.0;
                if (t > 1) t -= 1.0;
                double value = t < 1.0 / 6.0 ? 6.0 * t : t < 1.0 / 2.0 ? 1.0 : t < 2.0 / 3.0 ? (2.0 / 3.0 - t) * 6.0 : 0.0;
                return (byte)Math.Round(value * 255);
            }
        }
    }
}
