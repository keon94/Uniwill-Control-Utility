using UCU.GpuTuners;
using UCU.GpuTuners.MVolt;

namespace Uniwill_Control_Utility.Tests.Services.GpuTuners;

/// <summary>
/// The engine route's retry: mVolt+'s "F7 changed" refusal is a race with the firmware and gets
/// one more try; any other refusal is the answer.
/// </summary>
public sealed class MVoltClientTests
{
    private const string F7Race = "F7 power request: F7 changed while preparing the write.";
    private static readonly GpuTunerProfile Profile = new("C3A34CE4-506B-4E62-AA25-1DBBB52997DD", "Locked OC");

    [Fact]
    public async Task F7Race_IsTriedOnceMore()
    {
        var host = new ScriptedHost(new HostedApply(true, 1, F7Race), new HostedApply(true, 0, ""));

        GpuTunerApplyResult result = await Client(host).ApplyProfileAsync(Profile, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(2, host.Calls);
    }

    [Fact]
    public async Task OtherFailure_IsNotRetried()
    {
        var host = new ScriptedHost(new HostedApply(true, 1, "A previous power-cap operation is incomplete."));

        GpuTunerApplyResult result = await Client(host).ApplyProfileAsync(Profile, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("A previous power-cap operation is incomplete.", result.Detail);
        Assert.Equal(1, host.Calls);
    }

    private static MVoltClient Client(IPrivilegedTunerHost host) =>
        new(new MVoltInstallation("mVolt+.exe", "profiles"), host);

    private sealed class ScriptedHost : IPrivilegedTunerHost
    {
        private readonly Queue<HostedApply> _answers;

        public ScriptedHost(params HostedApply[] answers) => _answers = new(answers);

        public int Calls { get; private set; }

        public Task<HostedApply> ApplyProfileAsync(string tunerId, string profileId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(_answers.Dequeue());
        }
    }
}
