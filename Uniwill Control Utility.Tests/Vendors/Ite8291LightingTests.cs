using System;
using System.Collections.Generic;
using System.Linq;
using UCU.Platform.Devices;
using UCU.Vendors.Uniwill.Devices.Ite8291;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Vendors;

/// <summary>
/// The reports the lighting controller gets, byte for byte: they were found by trying them on the
/// hardware, so a change here needs the hardware too. F is a feature report, W an output report.
/// </summary>
public sealed class Ite8291LightingTests
{
    private sealed class RecordingPort : IHidPort
    {
        public List<string> Sent { get; } = new();
        public bool Disposed { get; private set; }

        public bool SetFeature(byte[] report) => Record("F", report);
        public bool Write(byte[] report) => Record("W", report);
        public bool SetOutputReport(byte[] report) => Record("O", report);
        public void Dispose() => Disposed = true;

        private bool Record(string kind, byte[] report)
        {
            Sent.Add($"{kind} {Convert.ToHexString(report)}");
            return true;
        }
    }

    private readonly RecordingPort _keyboard = new();
    private readonly RecordingPort _strip = new();
    private readonly RecordingPort _stream = new();
    private readonly Ite8291Lighting _lighting;

    public Ite8291LightingTests() => _lighting = new Ite8291Lighting(_keyboard, _strip, _stream);

    [Fact]
    public void Keyboard_TurnsOnOffAndChangesColor()
    {
        _lighting.Keyboard.TurnOn(1, 2, 3, 100);
        _lighting.Keyboard.SetColor(4, 5, 6, 42);
        _lighting.Keyboard.TurnOff();

        Assert.Equal(new[]
        {
            "F 001A00010400000001", "F 001400010102030000", "F 000800010564000000", "F 000802010564080000",
            "F 001400010405060000", "F 00080201052A080000",
            "F 000902000000000000", "F 001200030000000000", "F 000805000000000000", "F 000801000000000000", "F 001A00000000000001",
        }, _keyboard.Sent);
    }

    [Fact]
    public void AnEffect_StartsFromBlackWithItsDirection()
    {
        _lighting.Keyboard.RunEffect(KeyboardEffect.Wave, 9, 9, 9, 50, speed: 200, KeyboardDirection.UpDown);

        Assert.Equal(new[]
        {
            "F 000902000000000000", "F 001200030000000000", "F 001400010000000000",
            "F 000800030B32000000", "F 000802030B32080400", "F 001A00010400000001",
        }, _keyboard.Sent);
    }

    [Fact]
    public void ATouchReactiveEffect_GetsTouchInPlaceOfTheDirection()
    {
        _lighting.Keyboard.RunEffect(KeyboardEffect.Ripple, 9, 9, 9, 50, 3, KeyboardDirection.UpDown, touchReactive: true);

        Assert.Equal(new[]
        {
            "F 000902000000000000", "F 001200030000000000", "F 001400010000000000",
            "F 000802060332080100", "F 001A00010400000001",
        }, _keyboard.Sent);
    }

    [Fact]
    public void SingleKeys_GoOutRowByRowBlueFirst()
    {
        _lighting.Keyboard.SetKeysBrightness(80);
        _keyboard.Sent.Clear();
        _lighting.Keyboard.ShowKeys(new Dictionary<int, (byte, byte, byte)> { [105] = (1, 2, 3) }); // Esc: row 5, column 0

        Assert.Equal(1 + 6 * 2, _keyboard.Sent.Count);
        Assert.Equal("F 080802330032000000", _keyboard.Sent[0]); // these stop at brightness 50
        Assert.Equal("F 161600000000000000", _keyboard.Sent[1]);
        Assert.Equal("W " + new string('0', 130), _keyboard.Sent[2]);
        Assert.Equal("F 161600050000000000", _keyboard.Sent[11]);
        string dark = new('0', 40); // the row's other 20 columns
        Assert.Equal($"W 000003{dark}02{dark}01{dark}", _keyboard.Sent[12]);
    }

    [Fact]
    public void Rainbow_IsDrawnKeyByKeyOnALitKeyboard()
    {
        _lighting.Keyboard.RunEffect(KeyboardEffect.Rainbow, 9, 9, 9, 100, 5);

        Assert.Equal(new[]
        {
            "F 000902000000000000", "F 001200030000000000", "F 001A00010400000001", "F 001400010000000000",
            "F 000800010564000000", "F 000802010564080000", "F 080802330032000000", "F 161600000000000000",
        }, _keyboard.Sent.Take(8));
        Assert.Equal(6, _keyboard.Sent.Count(report => report.StartsWith('W')));
        Assert.EndsWith("FF", _keyboard.Sent[8]); // red at both ends
    }

    [Fact]
    public void Stream_SendsAFrameInEightPieces()
    {
        IKeyboardStream stream = _lighting.Keyboard.Stream!;
        var frame = new byte[512];
        frame[511] = 7;

        Assert.True(stream.Start());
        Assert.True(stream.Send(frame));
        Assert.False(stream.Send(new byte[100]));
        stream.Stop();

        Assert.Empty(_keyboard.Sent);
        string empty = "W " + new string('0', 130);
        Assert.Equal(new[] { "F 001200030000000000", empty, "F 000802330032000000", "F 001200000800000000" }, _stream.Sent.Take(4));
        Assert.Equal(Enumerable.Repeat(empty, 7).Append(empty[..^2] + "07"), _stream.Sent.Skip(4).Take(8));
        Assert.Equal(new[] { "F 000902000000000000", "F 001200030000000000", "F 000805000000000000", "F 001A00000000000001" }, _stream.Sent.Skip(12));
    }

    [Fact]
    public void LightBar_CountsEffectsFromOneAndSpeedBackwards()
    {
        LightingApplier.WriteLightBar(_lighting.LightBar!, new LightBarLighting { ColorR = 1, ColorG = 2, ColorB = 3, Effect = 2, Speed = 11 });
        LightingApplier.WriteLightBar(_lighting.LightBar!, new LightBarLighting { Power = false });

        Assert.Equal(new[]
        {
            "F 001A02010400000001", "F 001402010102030000", "F 000822010164010000", "F 000822030064010000",
            "F 000805000000000000", "F 000801020000000000", "F 001A02000000000001",
        }, _strip.Sent);
    }

    /// <summary>What a profile holds reaches the keyboard: its palette, backwards for Marquee, filled up with the default one.</summary>
    [Fact]
    public void WriteKeyboard_SendsTheProfilesPalette()
    {
        LightingApplier.WriteKeyboard(_lighting.Keyboard, new KeyboardSettings { EffectMode = KeyboardEffect.Marquee, MultiColors = "#010203" });

        Assert.Equal(7, _keyboard.Sent.Skip(6).Count());
        Assert.Equal("F 001400018B00FF0000", _keyboard.Sent[6]);
        Assert.Equal("F 001400070102030000", _keyboard.Sent[^1]);
    }

    [Fact]
    public void Dispose_ClosesEveryPort()
    {
        _lighting.Dispose();

        Assert.True(_keyboard.Disposed && _strip.Disposed && _stream.Disposed);
    }

    [Fact]
    public void AVendorNobodyKnows_HasNoDevices()
    {
        IDeviceVendor generic = new GenericDeviceVendor();

        Assert.Null(generic.OpenLighting());
        Assert.Null(generic.WatchPerformanceButton(() => { }));
    }
}
