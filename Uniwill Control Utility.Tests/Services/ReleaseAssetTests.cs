using System;
using System.IO;
using System.Linq;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// The release asset contract. UCU has no in-app updater (2026-11-10: the
/// Velopack <c>UpdateManager</c> flow was deleted after its in-process
/// per-machine registration repair destroyed live installs), so the packing
/// script ships the per-machine MSI, Setup.exe and the full package, and nothing
/// that only an updater reads: no delta pass, no feed.
/// </summary>
public sealed class ReleaseAssetTests
{
    [Fact]
    public void PackScript_ShipsTheInstallers_AndKeepsSetupsPackageInside()
    {
        string script = ReadRepoFile("build", "pack.ps1");

        Assert.Contains("--msi --instLocation PerMachine", script, StringComparison.Ordinal);
        Assert.Contains("-delta\\.nupkg$", script, StringComparison.Ordinal);
        Assert.Contains("-full\\.nupkg$", script, StringComparison.Ordinal);

        // Setup.exe carries its package appended to the exe. mt.exe drops that, and
        // 0.9.16 shipped a 7 MB Setup with nothing to install.
        Assert.DoesNotContain("-outputresource", script, StringComparison.Ordinal);
        Assert.Contains("Setup.exe does not contain the package it installs", script, StringComparison.Ordinal);

        // The updater-only half stays gone: no delta pass, no feed download.
        Assert.DoesNotContain("--delta", script, StringComparison.Ordinal);
        Assert.DoesNotContain("vpk download github", script, StringComparison.Ordinal);
    }

    private static string ReadRepoFile(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { RepositoryRoot() }.Concat(parts).ToArray()));

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "Uniwill Control Utility")) &&
                File.Exists(Path.Combine(directory.FullName, "Uniwill Control Utility.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Repository root not found from " + AppContext.BaseDirectory);
    }
}
