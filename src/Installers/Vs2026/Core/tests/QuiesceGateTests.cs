using Xunit;

namespace AiDevHelpers.Installers.Vs2026.Core.Tests;

public sealed class QuiesceGateTests
{
    [Fact]
    public void Resume_clears_a_quiesce_so_actions_are_accepted_again()
    {
        var gate = new QuiesceGate();
        gate.Quiesce();
        Assert.True(gate.IsQuiesced);

        gate.Resume();

        Assert.False(gate.IsQuiesced);
    }
}
