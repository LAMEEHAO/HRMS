using HrmsLogin.Services;
using Xunit;

namespace HrmsLogin.Tests;

public sealed class RecruitmentOutboxSignalTests
{
    [Fact]
    public async Task Notify_WakesWaitingOutboxImmediately()
    {
        var signal = new RecruitmentOutboxSignal();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        var waiting = signal.WaitAsync(TimeSpan.FromMinutes(1), timeout.Token);
        signal.Notify();

        Assert.True(await waiting);
    }
}
