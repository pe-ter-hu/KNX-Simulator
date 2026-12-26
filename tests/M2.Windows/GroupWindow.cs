using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Desktop;
using Knx.Offline;
using Knx.ViewModels;

internal static partial class Program
{
    private static async Task VerifyGroupAsync(MainWindow window, MonitorView group, MonitorView bus,
        DataGrid grid, DataGrid other, Action layout, Action<FrameworkElement, string> click,
        Func<Func<bool>, string, Task> wait)
    {
        var link = new GroupLink();
        var dir = Directory.CreateTempSubdirectory();
        bool accept = false;
        string prompt = "";
        var vm = new ShellViewModel(new OfflineWorkspace(new SampleSource()), message =>
        {
            if (!message.StartsWith("确认单次")) return true;
            prompt = message;
            return accept;
        }, link, filtered => Path.Combine(dir.FullName, filtered ? "筛选.json" : "全部.csv"));
        window.MinWidth = window.Width = 1560;
        window.Height = 850;
        window.DataContext = vm;
        layout();
        Button ButtonNamed(string name) => (Button)group.FindName(name);
        void Type(string name, string text)
        {
            ((TextBox)group.FindName(name)).SetCurrentValue(TextBox.TextProperty, text);
            layout();
        }
        try
        {
            click(window, "LoadButton");
            click(group, "RecordButton");
            click(window, "FillButton");
            Type("PositionBox", "7");
            click(group, "LocateButton");
            Check(vm.Group.Selected?.Sequence == 7 && grid.SelectedIndex == 6, "按捕获键定位 L07");
            click(group, "CountDptButton");
            Check(vm.Group.LocationStatus == "", "手选清除旧定位诊断");
            click(group, "TakeButton");
            Check(vm.Group.Selected?.Value == "128 脉冲" && vm.Group.Editor.Dpt == "5.010" &&
                !ButtonNamed("WriteButton").IsEnabled && ButtonNamed("WriteButton").Command == null, "离线手选带参不能发送");
            Type("AddressFilter", "1/2/6");
            click(group, "ExportFilteredButton");
            await vm.Group.ExportTask.WaitAsync(TimeSpan.FromSeconds(5));
            using (var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir.FullName, "筛选.json"))))
                Check(doc.RootElement.GetProperty("记录")[0].GetProperty("输入编号").GetString() == "L07" &&
                    doc.RootElement.GetProperty("导出条数").GetInt32() == 1, "筛选导出");
            click(group, "ExportAllButton");
            await vm.Group.ExportTask.WaitAsync(TimeSpan.FromSeconds(5));
            Check(File.ReadAllLines(Path.Combine(dir.FullName, "全部.csv")).Length == 13 && grid.Items.Count == 1, "全部导出不改变筛选");
            Snapshot(window, "M4-Export");

            vm.SourceIndex = 4;
            layout();
            click(window, "RefreshPortsButton");
            ((ComboBox)window.FindName("DevicePicker")).SetCurrentValue(ComboBox.SelectedIndexProperty, 0);
            layout();
            click(window, "LoadButton");
            await wait(() => vm.State.Contains("在线就绪") && ButtonNamed("RecordButton").IsEnabled, "群组模拟端口在线");
            vm.RefreshLive();
            layout();
            Check(vm.Group.ExportStatus == "", "新会话清除前次导出提示");
            click(group, "RecordButton");
            vm.ActiveTab = 1;
            layout();
            click(bus, "RecordButton");
            vm.ActiveTab = 0;
            layout();
            link.Receive("2900BCE011010A03010081");
            await wait(() => grid.Items.Count == 1 && other.Items.Count == 1, "两页收到在线指示");
            grid.SelectedIndex = 0;
            layout();
            click(group, "SwitchDptButton");
            click(group, "TakeButton");
            Type("GroupValue", "2");
            Check(!ButtonNamed("WriteButton").IsEnabled && link.Sends == 0, "拒绝越界值");
            Type("GroupValue", "1");
            Check(ButtonNamed("WriteButton").IsEnabled && link.Sends == 0 &&
                ((TextBlock)group.FindName("WritePreview")).Text.Contains("00 81"), "编码预览无发送");
            click(group, "WriteButton");
            Check(link.Sends == 0 && prompt.Contains("1/2/3") && prompt.Contains("1.001") && prompt.Contains("00 81"), "取消写入");
            Snapshot(window, "M4-Preview");
            accept = true;
            click(group, "WriteButton");
            await vm.Group.Editor.Pending;
            Check(link.Sends == 1 && link.Last == "1100BCE000000A03010081" &&
                !ButtonNamed("WriteButton").IsEnabled && vm.Group.Editor.Result.Contains("协议应答肯定"), "明确单次写入并清空值");
            click(group, "ReadButton");
            Check(link.Sends == 2 && link.Last == "1100BCE000000A03010000", "独立读取");
            await wait(() => grid.Items.Count == 3, "两条请求");
            click(group, "PauseButton");
            link.Receive("2E00BCE011010A03010081");
            link.Receive("2900BCE011020A03010041");
            await wait(() => other.Items.Count == 5 && vm.Group.Count == 4, "后台分发未受冻结影响");
            Check(grid.Items.Count == 3 && vm.Group.Received.Contains("RX 3") && vm.Group.Received.Contains("TX 2"), "画面暂停仍累计");
            click(group, "PauseButton");
            Check(grid.Items.Count == 4 && vm.Group.Rows[^1].Service == "组响应" &&
                vm.Bus.Rows[3].Confirmation == "链路肯定" && link.Sends == 2, "响应、请求和链路确认分层");
            window.MinWidth = 960;
            window.Width = 1024;
            window.Height = 680;
            Type("PositionBox", "5");
            click(group, "LocateButton");
            Check(grid.SelectedIndex == 3, "窄窗口使用序号定位已跳过确认的响应");
            layout();
            Snapshot(window, "M4-Response");
            click(window, "EndButton");
            await vm.Pending.WaitAsync(TimeSpan.FromSeconds(5));
            layout();
            Check(link.Released && ButtonNamed("ReadButton").Command == null &&
                !ButtonNamed("WriteButton").IsEnabled, "结束释放及发送入口关闭");
            Console.WriteLine("通过  M4 WPF 定位与手选、CSV 12 条、JSON 1 条、取消及单次读写、冻结 RX 3 / TX 2、群组 4 / 总线 5、释放禁发");
        }
        finally
        {
            await vm.CloseAsync();
            dir.Delete(true);
        }
    }

    private sealed class GroupLink : ILinkProvider, ILinkAdapter
    {
        private LinkStream _stream = null!;
        public int Sends;
        public string Last = "";
        public bool Released;
        public IReadOnlyList<PortChoice> List(Transport kind) => [new("M4", "M4 模拟端口")];
        public ILinkAdapter Create(LinkOptions options) => this;
        public Task<LinkProfile> OpenAsync(ProtocolLog log, CancellationToken token) =>
            Task.FromResult(new LinkProfile("M4 模拟端口", Capabilities.ForSample(Mode.Link) with
                { GroupRead = Support.Yes, GroupWrite = Support.Yes }, "只连接测试替身"));
        public Task RunAsync(LinkStream stream, CancellationToken token)
        {
            _stream = stream;
            return Task.Delay(Timeout.Infinite, token);
        }
        public void Receive(string hex) => _stream.Deliver(Direction.RX, RawFormat.cEMI,
            Convert.FromHexString(hex), 0, hex.Length / 2);
        public Task<SendResult> SendAsync(AuthorizedFrame request, CancellationToken token)
        {
            var bytes = request.Claim(_stream);
            Last = Convert.ToHexString(bytes.AsSpan());
            Sends++;
            _stream.Deliver(Direction.TX, RawFormat.cEMI, bytes.AsSpan(), 0, bytes.Length);
            return Task.FromResult(new SendResult(true, "模拟端口已接收。", true));
        }
        public ValueTask DisposeAsync() { Released = true; return ValueTask.CompletedTask; }
    }
}
