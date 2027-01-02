namespace OpenChassis.Platform.Devices
{
    /// <summary>A laptop's lighting controller, open. Colours are 0-255 per channel, brightness is 0-100.</summary>
    public interface ILaptopLighting : IDisposable
    {
        IKeyboardBacklight Keyboard { get; }

        /// <summary>The strip on the front; null where there is none.</summary>
        ILightBar? LightBar => null;
    }

    public interface IKeyboardBacklight
    {
        /// <summary>Lights the whole keyboard in one colour.</summary>
        void TurnOn(byte r, byte g, byte b, int brightness);

        void TurnOff();

        /// <summary>Changes the colour of a lit keyboard without going dark in between.</summary>
        void SetColor(byte r, byte g, byte b, int brightness);

        /// <summary>Runs an effect of the controller's own. It may go dark for a moment first.</summary>
        /// <param name="speed">0 (fastest) to 11 (stands still).</param>
        /// <param name="touchReactive">The effect answers key presses, where it can.</param>
        void RunEffect(KeyboardEffect effect, byte r, byte g, byte b, int brightness, byte speed,
            KeyboardDirection direction = KeyboardDirection.LeftRight, bool touchReactive = false);

        /// <summary>The colours an effect of several colours runs through, 7 at most.</summary>
        void SetPalette(IEnumerable<(byte R, byte G, byte B)> colors);

        /// <summary>How many keys <see cref="ShowKeys"/> knows.</summary>
        int KeyCount { get; }

        /// <summary>Brightness of <see cref="ShowKeys"/>. Call that again for it to take effect.</summary>
        void SetKeysBrightness(int brightness);

        /// <summary>Gives every key its own colour, by its index in the keyboard layout. A key left out goes dark.</summary>
        void ShowKeys(IReadOnlyDictionary<int, (byte R, byte G, byte B)> colors);

        /// <summary>Draws frames the app renders itself; null where the controller cannot.</summary>
        IKeyboardStream? Stream => null;
    }

    /// <summary>
    /// Frames in the controller's own layout, many a second. Only one may stream at a time. Each
    /// call answers whether the controller took it.
    /// </summary>
    public interface IKeyboardStream
    {
        bool Start();

        bool Send(byte[] frame);

        /// <summary>Turns the keyboard off and makes its own effects work again.</summary>
        void Stop();
    }

    public interface ILightBar
    {
        /// <param name="speed">0 (slowest) to 11 (fastest).</param>
        void TurnOn(byte r, byte g, byte b, int brightness, LightBarEffect effect, int speed);

        /// <summary>The same on a lit strip, without switching it on again.</summary>
        void Update(byte r, byte g, byte b, int brightness, LightBarEffect effect, int speed);

        /// <summary>One plain colour, for a strip that follows something else.</summary>
        void SetColor(byte r, byte g, byte b, int brightness);

        void TurnOff();
    }
}
