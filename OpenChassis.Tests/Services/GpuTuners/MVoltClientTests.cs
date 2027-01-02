using OpenChassis.GpuTuners;
using OpenChassis.GpuTuners.MVolt;

namespace OpenChassis.Tests.Services.GpuTuners;

/// <summary>
/// The engine route: a refusal by mVolt+ is the answer. After an "F7" failure mVolt+ keeps its
/// power-cap lease until the user presses Reset, so running it again could only fail.
/// </summary>
public sealed class MVoltClientTests
{
    private static readonly GpuTunerProfile Profile = new("C3A34CE4-506B-4E62-AA25-1DBBB52997DD", "Locked OC");

    [Fact]
    public async Task Failure_IsNotRetried()
    {
        const string f7Changed = "F7 power request: F7 changed while preparing the write.";
        var host = new ScriptedHost(new HostedApply(true, 1, f7Changed));

        GpuTunerApplyResult result = await Client(host).ApplyProfileAsync(Profile, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(f7Changed, result.Detail);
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
