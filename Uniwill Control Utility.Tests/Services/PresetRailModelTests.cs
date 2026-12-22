using System;
using System.Linq;
using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// The rail currents are not part of a preset: they are a machine-wide choice written by the
/// sliders' own Apply, so the model carries no rail field and a save cannot stamp one.
/// </summary>
public sealed class PresetRailModelTests
{
    [Fact]
    public void ThePresetModelCarriesNoRailCurrents()
    {
        string[] railMembers = typeof(CustomPreset)
            .GetProperties()
            .Select(property => property.Name)
            .Where(name => name.Contains("Rail", StringComparison.Ordinal))
            .ToArray();

        Assert.Empty(railMembers);
    }
}
