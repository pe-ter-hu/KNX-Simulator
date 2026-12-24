using Knx.Core.Contracts;
using Knx.Diagnostics;

namespace Knx.Application;

public interface IMonitorWorkspace
{
    Session? Current { get; }
    Mode? LastMode { get; }
    MonitorBuffer Group { get; }
    MonitorBuffer Bus { get; }
    int Rx { get; }
    int Tx { get; }
    int Received { get; }
    long Dropped { get; }
    bool CanRecord(MonitorKind monitor);
    void Record(MonitorKind monitor, bool enabled);
    bool SetSampleDpt(MonitorRecord row, string? manual) => false;
    void Change(MonitorBuffer page, Action change) => change();
}
