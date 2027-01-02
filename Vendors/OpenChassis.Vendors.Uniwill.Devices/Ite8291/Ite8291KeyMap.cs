namespace OpenChassis.Vendors.Uniwill.Devices.Ite8291
{
    /// <summary>
    /// Where each key of the app's keyboard layout sits in the controller's grid. Row 0 is the
    /// bottom one (modifiers), row 5 the top; columns run left to right through the number pad.
    /// The rows do not line up with each other, so the columns were found by lighting single keys
    /// and looking.
    /// </summary>
    internal static class Ite8291KeyMap
    {
        public const int Rows = 6;
        public const int Columns = 21;

        public static IReadOnlyDictionary<int, (int Row, int Column)> Positions { get; } = new Dictionary<int, (int, int)>
        {
            // === ITE Row 5 (top): Esc + F1-F12 + PrtSc/Ins/Del + Home/End/PgUp/PgDn ===
            // Reference grid: X=0,36,72,...,690 → cols 0-19
            { 105, (5, 0) },  // Esc  X=0
            { 106, (5, 1) },  // F1   X=36
            { 107, (5, 2) },  // F2   X=72
            { 108, (5, 3) },  // F3   X=108
            { 109, (5, 4) },  // F4   X=144
            { 110, (5, 5) },  // F5   X=180
            { 111, (5, 6) },  // F6   X=216
            { 112, (5, 7) },  // F7   X=252
            { 113, (5, 8) },  // F8   X=288
            { 114, (5, 9) },  // F9   X=324
            { 115, (5, 10) }, // F10  X=360
            { 116, (5, 11) }, // F11  X=396
            { 117, (5, 12) }, // F12  X=432
            { 118, (5, 13) }, // PrtSc X=468
            { 119, (5, 14) }, // Ins  X=504
            { 120, (5, 15) }, // Del  X=538
            { 121, (5, 16) }, // Home X=576
            { 122, (5, 17) }, // End  X=614
            { 123, (5, 18) }, // PgUp X=652
            { 124, (5, 19) }, // PgDn X=690

            // === ITE Row 4: ` 1-0 - = Backspace + Numpad top ===
            // Main KB: cols 0-12 as visual position, col 13 unused, Bksp=14.
            // Numpad rows 1-4 use cols 15-18 (shifted -1 from row 5).
            { 84, (4, 0) },   // `    X=0
            { 85, (4, 1) },   // 1    X=30
            { 86, (4, 2) },   // 2    X=68
            { 87, (4, 3) },   // 3    X=106
            { 88, (4, 4) },   // 4    X=144
            { 89, (4, 5) },   // 5    X=182
            { 90, (4, 6) },   // 6    X=220
            { 91, (4, 7) },   // 7    X=258
            { 92, (4, 8) },   // 8    X=296
            { 93, (4, 9) },   // 9    X=334
            { 94, (4, 10) },  // 0    X=372
            { 95, (4, 11) },  // -    X=410
            { 96, (4, 12) },  // =    X=448
            { 98, (4, 14) },  // ⌫    X=487
            { 36, (4, 15) },  // Num  X=576 (numpad col 15)
            { 37, (4, 16) },  // /    X=614 (numpad col 16)
            { 38, (4, 17) },  // *    X=652 (numpad col 17)
            { 39, (4, 18) },  // -    X=690 (numpad col 18)

            // === ITE Row 3: Tab + QWERTY + Enter + Numpad ===
            // Tab spans cols 0-1 (48px wide). Q-P at cols 2-11.
            // [=12, ]=13, Enter=14 (X=511, right edge at 571 = RIGHT_EDGE)
            // Numpad rows 1-4 use cols 15-18.
            { 63, (3, 0) },   // Tab  X=0 (spans 0-1)
            { 65, (3, 2) },   // Q    X=50
            { 66, (3, 3) },   // W    X=88
            { 67, (3, 4) },   // E    X=126
            { 68, (3, 5) },   // R    X=164
            { 69, (3, 6) },   // T    X=202
            { 70, (3, 7) },   // Y    X=240
            { 71, (3, 8) },   // U    X=278
            { 72, (3, 9) },   // I    X=316
            { 73, (3, 10) },  // O    X=354
            { 74, (3, 11) },  // P    X=392
            { 75, (3, 12) },  // [    X=430
            { 76, (3, 13) },  // ]    X=468
            { 77, (3, 14) },  // ↵    X=511 (spans 14-15, right edge at RIGHT_EDGE)
            { 40, (3, 15) },  // 7    X=576 (numpad col 15)
            { 41, (3, 16) },  // 8    X=614 (numpad col 16)
            { 56, (3, 17) },  // 9    X=652 (numpad col 17)
            { 64, (3, 18) },  // +    X=690 (numpad col 18, spans 2 rows)

            // === ITE Row 2: Caps + ASDF + ;' \ + Numpad ===
            // Caps spans cols 0-1 (60px wide). A-L at cols 2-10.
            // ;=11, '=12, \=13. Numpad cols 15-17.
            { 42, (2, 0) },   // Caps X=0 (spans 0-1)
            { 44, (2, 2) },   // A    X=62
            { 45, (2, 3) },   // S    X=100
            { 46, (2, 4) },   // D    X=138
            { 47, (2, 5) },   // F    X=176
            { 48, (2, 6) },   // G    X=214
            { 49, (2, 7) },   // H    X=252
            { 50, (2, 8) },   // J    X=290
            { 51, (2, 9) },   // K    X=328
            { 52, (2, 10) },  // L    X=366
            { 53, (2, 11) },  // ;    X=404
            { 54, (2, 12) },  // '    X=442
            { 55, (2, 13) },  // \\   X=476
            { 57, (2, 15) },  // 4    X=576 (numpad col 15)
            { 58, (2, 16) },  // 5    X=614 (numpad col 16)
            { 59, (2, 17) },  // 6    X=652 (numpad col 17)

            // === ITE Row 1: LShift + ZXCV + RShift + Numpad ===
            // LShift=1, \\=2, Z=3, X=4, C=5, V=6, B=7, N=8, M=9
            // ,=10, .=11, /=12, col 13 unused, RShift=14 (spans 14-15)
            // col 0 is unused in firmware for this row.
            // Numpad cols 15-18.
            { 22, (1, 1) },   // ⇧    X=0 (LShift)
            { 23, (1, 2) },   // \\   X=48
            { 24, (1, 3) },   // Z    X=86
            { 25, (1, 4) },   // X    X=124
            { 26, (1, 5) },   // C    X=162
            { 27, (1, 6) },   // V    X=200
            { 28, (1, 7) },   // B    X=238
            { 29, (1, 8) },   // N    X=276
            { 30, (1, 9) },   // M    X=314
            { 31, (1, 10) },  // ,    X=352
            { 32, (1, 11) },  // .    X=390
            { 33, (1, 12) },  // /    X=428
            { 35, (1, 14) },  // ⇧    X=466 (RShift, spans 14-15)
            { 60, (1, 15) },  // 1    X=576 (numpad col 15)
            { 61, (1, 16) },  // 2    X=614 (numpad col 16)
            { 62, (1, 17) },  // 3    X=652 (numpad col 17)
            { 97, (1, 18) },  // ↵    X=690 (numpad col 18, spans 2 rows)

            // === ITE Row 0 (bottom): Modifiers + Space + Arrows + Numpad ===
            // Firmware layout (calibrated from user feedback):
            //   col 0=LCtrl, 1=unused, 2=Fn, 3=Win, 4=LAlt, 5=Space,
            //   10=RAlt, 12=RCtrl, 13=←, 14=↑, 15=→, 18=↓,
            //   16-17=numpad0, 19=numpad.
            { 0, (0, 0) },    // Ctrl X=0
            { 2, (0, 2) },    // Fn   X=48
            { 3, (0, 3) },    // ⊞    X=86
            { 4, (0, 4) },    // Alt  X=124
            { 7, (0, 7) },    // Space X=162 (center of space bar)
            { 10, (0, 10) },  // Alt  X=352
            { 12, (0, 12) },  // Ctrl X=390
            { 13, (0, 13) },  // ←    X=452
            { 14, (0, 14) },  // ↑    X=492
            { 15, (0, 15) },  // →    X=532
            { 18, (0, 18) },  // ↓    X=492 (firmware col 18)
            { 99, (0, 16) },  // 0    X=576 (numpad)
            { 100, (0, 17) }, // .    X=652 (numpad col 17)
        };
    }
}
