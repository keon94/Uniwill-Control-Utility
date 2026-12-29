using System;
using System.IO;
using UCU.Storage;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>What a page held before presets set it goes back once a preset sets nothing.</summary>
public sealed class BeforePresetTests
{
    private readonly ConfigDocument _document =
        new(new SqliteConfigStore(Path.Combine(Path.GetTempPath(), "ucu-tests", $"{Guid.NewGuid():N}.db")), "light-bar");

    private BeforePreset<LightBarLighting> Open() => new(() => _document);

    [Fact]
    public void ASecondPreset_AndARestart_KeepTheUsersOwnValue()
    {
        Open().Keep(() => new LightBarLighting { ColorR = 200, Brightness = 40 });
        Open().Keep(() => new LightBarLighting { ColorR = 1 }); // the first preset's values, after a restart

        LightBarLighting own = Open().Take()!;

        Assert.Equal((200, 40), (own.ColorR, own.Brightness));
    }

    [Fact]
    public void OnceBack_ThePageIsTheUsersAgain()
    {
        Assert.Null(Open().Take());

        Open().Keep(() => new LightBarLighting { ColorR = 1 });
        Open().Take();
        Assert.Null(Open().Read());

        Open().Keep(() => new LightBarLighting { ColorR = 2 });
        Assert.Equal(2, Open().Read()!.ColorR);
    }
}