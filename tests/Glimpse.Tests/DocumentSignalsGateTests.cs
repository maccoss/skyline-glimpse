using Glimpse.Core.Assignment;
using Xunit;

namespace Glimpse.Tests;

public sealed class DocumentSignalsGateTests
{
    [Fact]
    public void SignalsMeasuredBeforeTheDocumentOrIsotopeSettingChangedAreStale()
    {
        var gate = new DocumentSignalsGate();
        var reading = gate.Begin();          // a file starts being read against the open document
        Assert.True(gate.IsCurrent(reading));

        gate.InputsChanged();                // a .sky replaces the document while it is read
        Assert.False(gate.IsCurrent(reading));
        var pass = gate.Begin();             // the pass that measures the new document
        Assert.True(gate.IsCurrent(pass));

        gate.InputsChanged();                // the isotope setting changes during that pass
        Assert.False(gate.IsCurrent(pass));
        Assert.False(gate.IsCurrent(reading));
        Assert.True(gate.IsCurrent(gate.Begin()));
    }
}
