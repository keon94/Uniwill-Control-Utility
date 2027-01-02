namespace OpenChassis.Platform.Devices
{
    /// <summary>A keyboard controller's own effects. Profiles store the numbers, so they must not change.</summary>
    public enum KeyboardEffect : byte
    {
        /// <summary>Single solid color.</summary>
        Static = 0x01,

        /// <summary>Breathing between multiple colors.</summary>
        Breathing = 0x02,

        /// <summary>Wave traveling across the keyboard.</summary>
        Wave = 0x03,

        /// <summary>Random keys lighting up; on key presses when touch-reactive.</summary>
        Random = 0x04,

        /// <summary>Static rainbow gradient across all keys.</summary>
        Rainbow = 0x05,

        /// <summary>Ripple animation across the keyboard.</summary>
        Ripple = 0x06,

        /// <summary>Ripple triggered by keypress (touch a key to send ripples).</summary>
        TouchRipple = 0x07,

        /// <summary>Marquee-style sequential lighting.</summary>
        Marquee = 0x09,

        /// <summary>Backlight off, random keys breathe in multiple colors.</summary>
        Raindrop = 0x0A,

        /// <summary>Rows light up from random positions, spreading across.</summary>
        Aurora = 0x0E,

        /// <summary>Aurora effect triggered by keypress instead of random.</summary>
        TouchAurora = 0x0F,

        /// <summary>Spark effect triggered by keypress.</summary>
        TouchSpark = 0x10,

        /// <summary>Spark effect running randomly without keypress.</summary>
        Spark = 0x11,

        /// <summary>Only WASD and arrow keys lit, rest dark.</summary>
        GamingMode = 0x15,

        // No controller has these. An older version offered them for its rendered frames,
        // so a saved profile may still name one.
        Matrix = 0x20,
        Lightning = 0x21,
        Flame = 0x22,
        Wheel = 0x23,
    }

    public static class KeyboardEffects
    {
        /// <summary>How many colours of the user's choice the effect runs through; 0 when it has none or just one.</summary>
        public static int PaletteSize(this KeyboardEffect effect) => effect switch
        {
            KeyboardEffect.Static or KeyboardEffect.Rainbow => 0,
            KeyboardEffect.Lightning or KeyboardEffect.Flame or KeyboardEffect.Wheel => 0,
            KeyboardEffect.GamingMode => 4,
            _ => 7,
        };
    }

    /// <summary>Which way an effect moves, where it has a direction. Profiles store the numbers.</summary>
    public enum KeyboardDirection : byte
    {
        LeftRight = 0x00,
        RightLeft = 0x02,
        DownUp = 0x03,
        UpDown = 0x04,
        DiagonalBottomRightToTopLeft = 0x05,
        DiagonalBottomLeftToTopRight = 0x06,
    }

    /// <summary>The front light bar's effects, in the order of the Light Bar page. Profiles store the numbers.</summary>
    public enum LightBarEffect
    {
        Static,
        Breathing,
        Wave,
        Loading,
        Marquee,
        Meteor,
    }
}
