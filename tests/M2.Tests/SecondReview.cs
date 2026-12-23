using System.Diagnostics.Tracing;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Offline;
using Knx.ViewModels;

internal static partial class Program
{
    private static void BusKeywords()
    {
        var baseline = Start();
        Feed(baseline);
        baseline.Bus.Filter = new(Keyword: "5.001");
        Equal("L05 L08 L09", Ids(baseline.Bus), "未手选");
        var expected = baseline.Bus.Visible().Select(x => x.Interpretation).ToArray();
        baseline.Bus.Filter = new();
        foreach (int at in new[] { 1, 4, 16 })
        {
            var w = Start();
            Feed(w, at);
            var first = w.Group.Visible()[0];
            Equal(true, w.SetSampleDpt(first, "5.001"));
            if (w.Remaining > 0) Feed(w);
            Equal("5.001", w.Group.Visible()[1].Interpretation.Dpt);
            w.Bus.Filter = new(Keyword: "5.001");
            Equal("L05 L08 L09", Ids(w.Bus), $"输入 {at} 条后手选");
            Equal(true, expected.SequenceEqual(w.Bus.Visible().Select(x => x.Interpretation)));
            w.Bus.Filter = new();
            Equal(true, baseline.Bus.Visible().Select(r => r.Interpretation)
                .SequenceEqual(w.Bus.Visible().Select(r => r.Interpretation)), "逐条总线解释");
            Equal(true, w.SetSampleDpt(first, null));
            Equal("1.001", w.Group.Visible()[1].Interpretation.Dpt);
            w.Bus.Filter = new(Keyword: "5.001");
            Equal("L05 L08 L09", Ids(w.Bus), "撤销手选");
            Equal((16, 12, 16, 2L), (w.Received, w.Group.Count, w.Bus.Count, w.Bus.Errors));
        }
        var mixed = Start(indexed: false);
        Feed(mixed, 1);
        var l01 = mixed.Group.Visible()[0];
        mixed.Bus.Filter = new(Keyword: "5.001");
        Equal(true, mixed.SetSampleDpt(l01, "5.001"));
        Feed(mixed, 3);
        Equal(true, mixed.SetSampleDpt(l01, null));
        Feed(mixed);
        Equal("L09", Ids(mixed.Bus), "无工程仍保留输入中的手选值");
    }

    private static void OfflineOnly(OfflineWorkspace w)
    {
        var s = w.Current!;
        Equal(Origin.Offline, s.Origin);
        Equal((Support.No, Support.No, Support.No), (s.Capabilities.GroupRead,
            s.Capabilities.GroupWrite, s.Capabilities.CanRestoreMode));
        Equal(true, w.SendRestriction.Length > 0);
    }

    private static void ReturnAfterReload()
    {
        foreach (bool index in new[] { false, true })
        foreach (int loads in new[] { 1, 2, 3 })
        {
            var w = Start(indexed: index);
            OfflineOnly(w);
            var link = w.Current!;
            Feed(w);
            Equal(true, w.SetSampleDpt(w.Group.Visible()[0], "5.001"));
            var sessions = new HashSet<Guid> { link.SessionId };
            for (int i = 0; i < loads; i++)
            {
                var old = w.Current!;
                Equal(true, w.Open(Mode.BusMonitor, !index, true));
                OfflineOnly(w);
                Equal(true, sessions.Add(w.Current!.SessionId));
                Equal((Mode.BusMonitor, 0, 4), (w.Current.Mode, w.Received, w.Remaining));
                Equal(false, w.Advance(old, 1));
                w.Record(MonitorKind.Group, true);
                w.Record(MonitorKind.Bus, true);
                Feed(w);
                Equal((false, 0, 4), (w.Group.Recording, w.Group.Count, w.Bus.Count));
            }
            var raw = w.Current!;
            w.ExitExclusive();
            Equal(Mode.Link, w.Current?.Mode, $"L → R × {loads} → 退出");
            OfflineOnly(w);
            Equal(true, sessions.Add(w.Current!.SessionId));
            Equal((index, 0, 16, 0, 0, false, false), (w.WithIndex, w.Received, w.Remaining,
                w.Group.Count, w.Bus.Count, w.Group.Recording, w.Bus.Recording));
            Equal(false, w.Advance(raw, 1) || w.Advance(link, 1));
            w.Record(MonitorKind.Group, true);
            Feed(w, 1);
            Equal(index ? "1.001" : "", w.Group.Visible().Single().Interpretation.Dpt);
        }
        foreach (bool reload in new[] { false, true })
        {
            var w = Start(Mode.BusMonitor);
            if (reload) w.Open(Mode.BusMonitor, false, true);
            OfflineOnly(w);
            w.ExitExclusive();
            Equal(null, w.Current);
        }
    }

    private static void ExclusiveTransitions()
    {
        var w = Start();
        Feed(w, 2);
        var link = w.Current!;
        Equal(false, w.Open(Mode.BusMonitor, false, false));
        Equal((link, 2, 14), (w.Current!, w.Received, w.Remaining));
        w.Open(Mode.BusMonitor, false, true);
        var r = w.Current!;
        w.Record(MonitorKind.Bus, true);
        Feed(w, 1);
        Equal(false, w.Open(Mode.BusMonitor, true, false));
        Equal((r, 1, 3, false), (w.Current!, w.Received, w.Remaining, w.WithIndex));
        w.Open(Mode.BusMonitor, true, true);
        var fresh = w.Current!;
        foreach (var stale in new[] { r, link, fresh with { CapabilityRevision = 0 },
            fresh with { Capabilities = link.Capabilities }, fresh with { Origin = Origin.Online },
            fresh with { Capabilities = fresh.Capabilities with { GroupWrite = Support.Yes } } })
            Equal(false, w.Advance(stale, 1));
        Equal(0, w.Received);
        OfflineOnly(w);
        w.End();
        w.ExitExclusive();
        Equal(null, w.Current);
        Equal(false, w.Advance(fresh, 1));
        w.Open(Mode.BusMonitor, true, true);
        w.ExitExclusive();
        Equal(null, w.Current, "结束后不得复用过期 L");

        var failed = new OfflineWorkspace(new ExpiredLink());
        failed.Open(Mode.Link, false, true);
        failed.Open(Mode.BusMonitor, true, true);
        failed.Open(Mode.BusMonitor, false, true);
        failed.Record(MonitorKind.Bus, true);
        Feed(failed);
        failed.ExitExclusive();
        Equal(null, failed.Current);
        Equal(true, failed.Message.Contains("前序输入失效"));
        Equal((4, false, 0), (failed.Bus.Count, failed.Bus.Recording, failed.Remaining));
    }

    private sealed class ExpiredLink : ISampleSource
    {
        private bool _used;
        public IReadOnlyList<Sample> Load(Mode mode, bool withIndex)
        {
            if (mode == Mode.Link && _used) throw new InvalidDataException("前序输入失效");
            if (mode == Mode.Link) _used = true;
            return new SampleSource().Load(mode, withIndex);
        }
    }

    private static void Reselect()
    {
        var shell = Loaded(2);
        Step(shell, 2);
        var page = shell.Group;
        page.Selected = page.Rows[0];
        page.Pause.Execute(null);
        Step(shell, 1);
        page.Pause.Execute(null);
        Equal(true, page.DisplayState.Contains("所选记录已覆盖"));
        bool notified = false;
        page.PropertyChanged += (_, e) => notified |= e.PropertyName == nameof(page.DisplayState);
        page.Selected = page.Rows[1];
        Equal(false, page.DisplayState.Contains("所选记录已覆盖"));
        Equal(true, notified && page.DisplayState.Contains("暂停期间覆盖 1"));
    }

    private static void LimitedNames()
    {
        foreach (var mode in new[] { Mode.Link, Mode.BusMonitor })
        {
            var w = Start(mode);
            Feed(w);
            var bad = mode == Mode.Link ? "L15" : "R03";
            var row = w.Bus.Visible().Single(r => r.Capture.Input.InputId == bad);
            foreach (string address in new[] { "1.1.1", "1/2/3" })
            {
                Equal(true, new RecordFilter(Address: address).Matches(row));
                Equal(true, new RecordFilter(Keyword: address).Matches(row));
            }
            foreach (string name in new[] { "墙面面板", "走廊开关" })
            {
                var filter = new RecordFilter(Keyword: name);
                Equal(false, filter.Matches(row), bad + " " + name);
                Equal(true, filter.Matches(w.Bus.Visible().Last()), "后续有效帧仍可查名称");
            }
            Equal(("—", "—"), (row.Interpretation.SourceName, row.Interpretation.TargetName));
        }
    }

    private static void RowReuse()
    {
        var w = Start();
        var page = new MonitorViewModel(w, MonitorKind.Group);
        Feed(w);
        var last = w.Group.Visible().Last();
        void Append(ulong n) => w.Group.Append(last.Frame with { Capture = last.Capture with { Sequence = n } }, last.Interpretation);
        for (ulong n = 17; n <= 10_004; n++) Append(n);
        page.Update();
        var old = page.Rows;
        var snapshot = w.Group.Visible();
        page.Update();
        Equal(true, ReferenceEquals(snapshot, w.Group.Visible()) && ReferenceEquals(old, page.Rows));
        Equal(10_000, old.Count);
        page.Selected = old[10];
        Append(10_005);
        page.Update();
        Equal(9_999, page.Rows.Take(9_999).Where((row, i) => ReferenceEquals(row, old[i + 1])).Count());
        Equal(true, ReferenceEquals(old[10], page.Selected));
        var keep = page.Rows[3];
        page.Keyword = "L07";
        Equal(1, page.Rows.Count);
        page.Reset.Execute(null);
        Equal(true, ReferenceEquals(keep, page.Rows[3]));
        page.Selected = page.Rows[5];
        Equal("L07", page.Selected.Record.Capture.Input.InputId);
        page.UsePercent.Execute(null);
        Equal("50.2%", page.Selected!.Value);
        Equal(true, ReferenceEquals(keep, page.Rows[3]));
        page.UseDefault.Execute(null);
        Equal(true, page.Selected!.Value.Contains("冲突"));
        page.Clear.Execute(null);
        Equal(0, page.Rows.Count);
    }

    // 仅观察本测试进程中的托管 Socket 连接尝试，不代替外部抓包或设备观测。
    private sealed class SocketObserver : EventListener
    {
        private int _attempts;
        public int Attempts => Volatile.Read(ref _attempts);

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "System.Net.Sockets") EnableEvents(source, EventLevel.Verbose);
        }

        protected override void OnEventWritten(EventWrittenEventArgs data)
        {
            if (data.EventName == "ConnectStart") Interlocked.Increment(ref _attempts);
        }
    }

    private static void OfflineBoundary(SocketObserver sockets)
    {
        foreach (var mode in new[] { Mode.Link, Mode.BusMonitor })
        {
            var w = Start(mode);
            var shell = new ShellViewModel(w, _ => true);
            var s = w.Current!;
            OfflineOnly(w);
            Equal(true, shell.SessionInfo.Contains(s.Snapshot) && shell.SessionInfo.Contains("内置样例"));
            var cap = s.Capabilities;
            var link = mode == Mode.Link ? Support.Yes : Support.No;
            var raw = mode == Mode.BusMonitor ? Support.Yes : Support.No;
            Equal((link, raw, link, link, raw, Support.Yes, link, raw, Support.No),
                (cap.LinkFrames, cap.RawBusFrames, cap.GroupReceive, cap.ParallelViews, cap.ExclusiveRequired,
                 cap.RepeatInfo, cap.LinkConfirmation, cap.BusAck, cap.ErrorInfo));
            Feed(w);
            OfflineOnly(w);
            Equal(s, w.Current);
            shell.Close();
            Equal(null, w.Current);
        }
        // 检查本测试实际引用的五个产品程序集，避免引入直接的传输层调用。
        Assembly[] assemblies = [typeof(Capture).Assembly, typeof(SampleSource).Assembly,
            typeof(MonitorBuffer).Assembly, typeof(OfflineWorkspace).Assembly, typeof(ShellViewModel).Assembly];
        foreach (var assembly in assemblies)
        {
            using var file = File.OpenRead(assembly.Location);
            using var pe = new PEReader(file);
            var metadata = pe.GetMetadataReader();
            foreach (var handle in metadata.TypeReferences)
            {
                var ns = metadata.GetString(metadata.GetTypeReference(handle).Namespace);
                Equal(false, ns == "System.Net" || ns.StartsWith("System.Net.", StringComparison.Ordinal)
                    || ns == "System.IO.Ports", assembly.GetName().Name + " 引用 " + ns);
            }
            foreach (var handle in metadata.MethodDefinitions)
                Equal(0, (int)(metadata.GetMethodDefinition(handle).Attributes & MethodAttributes.PinvokeImpl),
                    assembly.GetName().Name + " 本机调用");
        }
        Console.WriteLine($"离线进程 ConnectStart 事件 {sockets.Attempts}，检查 {assemblies.Length} 个产品程序集");
        Equal(0, sockets.Attempts);
    }
}
