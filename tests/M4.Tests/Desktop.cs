using System.Text.Json;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;
using Knx.Offline;
using Knx.ViewModels;

namespace M4.Tests;

internal static partial class Program
{
    private static void RegisterDesktop()
    {
        Tests.Add(("M4-10 无工程写请求按确切发送参数解释，不影响总线和同值响应", SentDpt));
        Tests.Add(("M4-10 阻塞筛选结果的界面通知仍继续收发分发", HeldRefresh));
        Add("M4-10 唯一链路确认、歧义及筛选与会话提示重置", Evidence);
        Add("M4-07 群组定位、原始值、带参清值和离线禁发", OfflineEditor);
        Tests.Add(("M4-07 切换保存对话框期间继续接收，保留点击时快照", ExportButtons));
        Tests.Add(("M4-08 读写、APDU 预览、取消与值域复核", WriteEditor));
        Tests.Add(("M4-08 只读及未知能力、历史和独占来源", Restrictions));
        Tests.Add(("M4-08 路由源地址默认只收及显式配置", RouteSource));
        Tests.Add(("M4-09 确认期间修改草稿或切换到离线", ChangedDuringConfirmation));
        Tests.Add(("M4-09 阻止并发及重连后旧命令与选择失效", StaleEditor));
    }

    private static async Task SentDpt()
    {
        var links = new Links();
        await using var w = new OnlineWorkspace(links, new(Transport.Usb, "模拟"));
        w.Connect();
        await Until(() => w.Current != null);
        w.Record(MonitorKind.Group, true);
        w.Record(MonitorKind.Bus, true);
        var s = w.Current!;
        Check((await w.SendAsync(new(s, Service.组写, "1/2/3", "5.001", 50, 8))).Submitted);
        Check((await w.SendAsync(new(s, Service.组写, "1/2/3", "5.010", 128, 8))).Submitted);
        links.Input(Convert.FromHexString("2900BCE011010A0302004080"));
        await Until(() => w.Group.Count == 3);
        var rows = w.Group.Visible();
        Check(rows[0].Frame.RawHex == rows[1].Frame.RawHex);
        Check(rows[0].Interpretation is { Value: "50.2%", DptSource: "本机写入" } &&
            rows[1].Interpretation is { Value: "128 脉冲", DptSource: "本机写入" });
        Check(rows[2].Interpretation.Issue == "DPT缺失" && w.Group.Errors == 1);
        Check(w.Bus.Visible().All(r => r.Interpretation.Dpt == ""));
        Check(w.SetSampleDpt(rows[2], "5.001") && w.Group.Visible()[1].Interpretation.Value == "50.2%");
        Check(w.SetSampleDpt(rows[2], null) && w.Group.Visible()[1].Interpretation.Value == "128 脉冲");
    }

    private static async Task HeldRefresh()
    {
        var links = new Links();
        await using var w = new OnlineWorkspace(links, new(Transport.Usb, "模拟"));
        w.Connect();
        await Until(() => w.Current != null);
        w.Record(MonitorKind.Group, true);
        w.Record(MonitorKind.Bus, true);
        var page = new MonitorViewModel(w, MonitorKind.Group);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resume = new ManualResetEventSlim();
        page.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != "") return;
            entered.TrySetResult();
            Check(resume.Wait(TimeSpan.FromSeconds(10)));
        };
        links.Input();
        await Until(() => w.Group.Count == 1);
        var ui = Task.Run(() => page.Keyword = "00 80 80");
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            for (int i = 0; i < 256; i++) links.Input();
            await Until(() => w.Group.Count == 257 && w.Bus.Count == 257);
            Check(!ui.IsCompleted && w.Rx == 257 && w.Parsed == 257 && w.Dropped == 0);
        }
        finally { resume.Set(); }
        await ui;
        page.Update();
        Check(page.Rows.Count == 257 && w.Bus.Filter.Keyword == "");
    }

    private static void Evidence()
    {
        var w = Samples();
        var page = new MonitorViewModel(w, MonitorKind.Group);
        page.Update();
        page.Position = "11";
        page.Locate.Execute(null);
        Check(page.ConfirmationEvidence.Contains("REQ-01 → 总线 #12") && page.ConfirmationEvidence.Contains("链路肯定"));
        var confirmed = w.Bus.Visible()[11];
        w.Bus.Append(confirmed.Frame with { Capture = confirmed.Capture with { Sequence = 18 } }, confirmed.Interpretation);
        Check(page.ConfirmationEvidence.Contains("未见可唯一关联"));
        page.Position = "7";
        page.Locate.Execute(null);
        Check(page.LocationStatus.Contains("DPT冲突"));
        page.UseCount.Execute(null);
        Check(page.LocationStatus == "" && page.ConfirmationEvidence == "");
        page.Locate.Execute(null);
        page.Keyword = "L07";
        Check(page.LocationStatus == "");
        Check(w.Open(Mode.Link, true, true));
        page.Update();
        Check(page.Position == "" && page.LocationStatus == "" && page.Editor.Target == "");
    }

    private static void OfflineEditor()
    {
        var w = Samples();
        var page = new MonitorViewModel(w, MonitorKind.Group, _ => throw new Exception("离线不应请求确认"));
        page.Update();
        page.Position = "7";
        page.Locate.Execute(null);
        Check(page.Selected!.Sequence == 7 && page.Selected.GroupEvidence.Contains("字节值 128"));
        page.Take.Execute(null);
        Check(page.Editor.Dpt == "" && page.Editor.Target == "1/2/6");
        page.UseCount.Execute(null);
        page.Editor.Value = "12";
        page.Take.Execute(null);
        Check(page.Editor.Dpt == "5.010" && page.Editor.Value == "" && page.Selected.GroupEvidence.Contains("冲突"));
        page.Editor.Value = "128";
        Check(page.Editor.Read == null && page.Editor.Write == null && !page.Editor.CanWrite);
        page.UseDefault.Execute(null);
        Check(page.Selected.Value.Contains("冲突") && page.Editor.Target == "");
        w.Open(Mode.BusMonitor, false, true);
        page.Update();
        Check(page.Rows.Count == 0 && page.Editor.Read == null && page.Editor.Write == null);
    }

    private static async Task ExportButtons()
    {
        var w = Samples(3);
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "记录.json");
            var page = new MonitorViewModel(w, MonitorKind.Group, chooseExport: filtered =>
            {
                if (!filtered) return null;
                w.Advance(w.Current!, 13);
                return path;
            });
            page.Update();
            page.Service = "组写";
            page.ExportFiltered.Execute(null);
            await page.ExportTask;
            using var json = JsonDocument.Parse(File.ReadAllBytes(path));
            Check(w.Group.Count == 12 && json.RootElement.GetProperty("导出条数").GetInt32() == 1);
            Check(page.ExportStatus.Contains("已保存 1 条"));
            page.ExportAll.Execute(null);
            await page.ExportTask;
            Check(page.ExportStatus.Contains("已取消") && w.Bus.Count == 16);
            Check(w.Open(Mode.Link, true, true));
            page.Update();
            Check(page.ExportStatus == "");
        }
        finally { dir.Delete(true); }
    }

    private static async Task<ShellViewModel> Desktop(Links links, Func<string, bool>? confirm = null)
    {
        var shell = new ShellViewModel(new OfflineWorkspace(new SampleSource()), confirm ?? (_ => true), links);
        shell.SourceIndex = 4;
        shell.RefreshPorts.Execute(null);
        shell.SelectedPort = shell.Ports.Single();
        shell.Load.Execute(null);
        await shell.Pending;
        await Until(() => shell.State.Contains("在线就绪"));
        shell.RefreshLive();
        shell.Group.Record.Execute(null);
        shell.Bus.Record.Execute(null);
        return shell;
    }

    private static async Task WriteEditor()
    {
        bool accept = false;
        string prompt = "";
        var links = new Links();
        var vm = await Desktop(links, text => { prompt = text; return !text.StartsWith("确认单次") || accept; });
        var e = vm.Group.Editor;
        try
        {
            foreach (var target in new[] { "", "0/0/0", "01/2/3", "1/9/0", "1/2/256", "1.1.1" })
            {
                e.Target = target;
                Check(!e.CanRead && !e.CanWrite);
            }
            e.Target = "1/2/3";
            e.Dpt = "5.001";
            foreach (string invalid in new[] { "", "-1", "100.0001", "1e1", "0.0.0", "5,0", "NaN", "1.00000000000000000000000000009" })
            {
                e.Value = invalid;
                e.Write!.Execute(null);
                Check(!e.CanWrite && e.CanRead && links.Sends == 0);
            }
            e.Value = "50";
            Check(e.CanWrite && e.Preview.Contains("00 80 80"));
            e.Write!.Execute(null);
            await e.Pending;
            Check(links.Sends == 0 && e.Result.Contains("取消") && prompt.Contains("模拟端口") &&
                prompt.Contains("目标 1/2/3") && prompt.Contains("5.001") && prompt.Contains("写值 50") && prompt.Contains("APDU 00 80 80"));
            accept = true;
            e.Write.Execute(null);
            await e.Pending;
            Check(links.Sends == 1 && Convert.ToHexString(links.Last!) == "1100BCE000000A0302008080");
            Check(e.Result.Contains("协议应答肯定") && e.Value == "" && !e.CanWrite);
            e.Read!.Execute(null);
            await e.Pending;
            Check(links.Sends == 2 && Convert.ToHexString(links.Last!) == "1100BCE000000A03010000");
            links.Input(Convert.FromHexString("2E00BCE000000A0302008080"));
            links.Input(Convert.FromHexString("2900BCE011010A0302004080"));
            await Until(() => vm.Group.Count == 3 && vm.Bus.Count == 4);
            vm.RefreshLive();
            Check(vm.Group.Rows.Select(r => r.Service).SequenceEqual(new[] { "组写", "组读", "组响应" }));
            Check(vm.Bus.Rows[2].Confirmation == "链路肯定" && vm.Group.Rows[2].GroupEvidence.Contains("独立组响应"));
            Check(links.Sends == 2 && links.Stream.Tx == 2);
        }
        finally { await vm.CloseAsync(); }
    }

    private static async Task Restrictions()
    {
        var links = new Links();
        links.Caps = links.Caps with { GroupWrite = Support.Unknown };
        var vm = await Desktop(links);
        try
        {
            var e = vm.Group.Editor;
            e.Target = "1/2/3"; e.Dpt = "1.001"; e.Value = "1";
            Check(e.CanRead && !e.CanWrite);
            e.Write!.Execute(null);
            var s = links.Stream.Session;
            foreach (var forbidden in new[] { s with { Origin = Origin.Replay }, s with { Origin = Origin.Offline },
                s with { Mode = Mode.BusMonitor }, s with { Capabilities = s.Capabilities with { GroupRead = Support.Unknown } } })
                Check(SendPolicy.Validate(forbidden, new(forbidden, Service.组读, "1/2/3"), out var bytes) != "" && bytes.IsEmpty);
            Check(links.Sends == 0);
        }
        finally { await vm.CloseAsync(); }
    }

    private static async Task RouteSource()
    {
        var links = new Links();
        var vm = new ShellViewModel(new OfflineWorkspace(new SampleSource()), _ => true, links);
        vm.SourceIndex = 3;
        vm.RefreshPorts.Execute(null);
        vm.SelectedPort = vm.Ports.Single();
        foreach (var bad in new[] { "1.1.0", "16.1.1", "0.0.256", "1/2/3", " 1.1.1", "01.1.1" })
        {
            vm.RoutingSource = bad;
            vm.Load.Execute(null);
            Check(links.Opens == 0 && vm.Message.Contains("源物理地址"));
        }
        foreach (var address in new[] { "", "1.1.10" })
        {
            vm.RoutingSource = address;
            vm.Load.Execute(null);
            await vm.Pending;
            await Until(() => vm.State.Contains("在线就绪"));
            Check(links.Options?.RoutingSource == (address == "" ? 0 : 0x110A));
        }
        await vm.CloseAsync();
        Check(links.Releases == 2 && links.Sends == 0);
    }

    private static async Task ChangedDuringConfirmation()
    {
        var links = new Links();
        ShellViewModel? shell = null;
        bool switchSource = false;
        shell = await Desktop(links, prompt =>
        {
            if (!prompt.StartsWith("确认单次")) return true;
            if (!switchSource) shell!.Group.Editor.Value = "0";
            else { shell!.SourceIndex = 0; shell.Load.Execute(null); }
            return true;
        });
        try
        {
            var e = shell.Group.Editor;
            e.Target = "1/2/3"; e.Dpt = "1.001"; e.Value = "1";
            e.Write!.Execute(null);
            await e.Pending;
            Check(links.Sends == 0 && e.Result.Contains("改变"));
            switchSource = true;
            e.Write.Execute(null);
            await e.Pending;
            await shell.Pending;
            Check(links.Sends == 0 && links.Releases == 1 && e.Write == null && e.Value == "");
        }
        finally { await shell.CloseAsync(); }
    }

    private static async Task StaleEditor()
    {
        var links = new Links { Block = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var shell = await Desktop(links);
        try
        {
            links.Input();
            await Until(() => shell.Group.Count == 1);
            shell.RefreshLive();
            var g = shell.Group;
            g.Selected = g.Rows.Single();
            g.UsePercent.Execute(null);
            g.Take.Execute(null);
            var e = g.Editor;
            e.Value = "25";
            var old = e.Write!;
            old.Execute(null);
            old.Execute(null);
            e.Read!.Execute(null);
            Check(links.Sends == 1 && !e.CanRead && !e.CanWrite);
            var previous = links.Stream;
            links.Interruption.SetResult();
            await e.Pending;
            await Until(() => links.Stream != previous && shell.State.Contains("在线就绪"));
            shell.RefreshLive();
            Check(e.Value == "" && e.Target == "" && !g.Take.CanExecute(null));
            e.Target = "1/2/3"; e.Dpt = "5.001"; e.Value = "10";
            old.Execute(null);
            Check(links.Sends == 1 && links.Stream.Tx == 0 && e.CanWrite);
        }
        finally { await shell.CloseAsync(); }
    }
}
