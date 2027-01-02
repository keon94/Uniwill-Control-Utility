using OpenChassis.Core.Ec;

namespace OpenChassis.Core.Tests.Ec;

/// <summary>Which firmware variables the engine writes, in every GUID format callers use.</summary>
public sealed class NvramWritePolicyTests
{
    [Theory]
    [InlineData("{9F33F85C-13CA-4FD1-9C4A-96217722C593}")] // the app's braced form
    [InlineData("9F33F85C-13CA-4FD1-9C4A-96217722C593")]   // bare
    [InlineData("{9f33f85c-13ca-4fd1-9c4a-96217722c593}")] // lowercase
    public void OemMagicGuid_IsAllowed_InEveryFormat(string guid)
    {
        Assert.True(NvramWritePolicy.IsAllowed(guid));
    }

    [Theory]
    [InlineData("{00000000-0000-0000-0000-000000000000}")]
    [InlineData("{8BE4DF61-93CA-11D2-AA0D-00E098032B8C}")] // the EFI global GUID
    [InlineData("")]
    [InlineData("not-a-guid")]
    public void ForeignGuids_AreRefused(string guid)
    {
        Assert.False(NvramWritePolicy.IsAllowed(guid));
    }
}
