using System.Globalization;
using Knx.Application;
using Knx.Core;
using Knx.Core.Contracts;
using Knx.Diagnostics;

namespace Knx.ViewModels;

// 草稿和按钮都绑定到建立时的会话对象。选行、带入、编辑、连接和恢复绝不执行发送。
public sealed class GroupEditor(Func<string, bool> confirm) : Bindable
{
    private OnlineWorkspace? _live;
    private Session? _session;
    private bool _busy;
    private string _target = "", _dpt = "", _value = "";
    public string[] Types { get; } = ["", "1.001", "5.001", "5.010"];
    public ActionCommand? Read { get; private set; }
    public ActionCommand? Write { get; private set; }
    public Task Pending { get; private set; } = Task.CompletedTask;
    public string Result { get; private set; } = "";
    public bool Editable => !_busy;
    public bool CanRead => Read?.CanExecute(null) == true;
    public bool CanWrite => Write?.CanExecute(null) == true;
    public string Target
    {
        get => _target;
        set
        {
            if (value == null || value == _target) return;
            _target = value;
            _value = _dpt = "";
            Changed();
        }
    }
    public string Dpt
    {
        get => _dpt;
        set
        {
            if (value == null || value == _dpt) return;
            _dpt = value;
            _value = "";
            Changed();
        }
    }
    public string Value
    {
        get => _value;
        set { if (value != null && value != _value) { _value = value; Changed(); } }
    }
    public string ValueHint => GroupDpt.Hint(Dpt);

    internal void Attach(IMonitorWorkspace? workspace)
    {
        var live = workspace as OnlineWorkspace;
        var session = workspace?.Current;
        if (ReferenceEquals(_session, session) && ReferenceEquals(_live, live)) return;
        _live = live;
        _session = session;
        _busy = false;
        _target = _dpt = _value = "";
        Read = Write = null;
        if (live != null && session is { Origin: Origin.Online, Mode: Mode.Link })
        {
            Read = Button(live, session, Service.组读);
            Write = Button(live, session, Service.组写);
        }
        Changed();
    }

    internal void Take(MonitorRecord row)
    {
        if (_busy || !ReferenceEquals(_session, row.Capture.Session) || !row.Frame.IsGroup) return;
        _target = row.Target;
        var info = row.Interpretation;
        _dpt = GroupDpt.Bits(info.Dpt) != null && info.Issue == "" ? info.Dpt : "";
        _value = "";
        Changed();
    }

    internal void Reset()
    {
        _target = _dpt = _value = "";
        Changed();
    }

    private void Changed()
    {
        Result = "";
        Refresh();
    }

    private void Refresh()
    {
        Notify("");
        Read?.Refresh();
        Write?.Refresh();
    }

    private ActionCommand Button(OnlineWorkspace live, Session session, Service service) =>
        new(() => Pending = SubmitAsync(live, session, service),
            () => !_busy && ReferenceEquals(_live, live) && ReferenceEquals(session, _session) &&
                ReferenceEquals(live.Current, session) && Prepare(service, out _, out _) == "");

    public string Preview
    {
        get
        {
            if (_live == null) return "离线、历史和模拟独占禁止发送。带入参数会清空旧写值。";
            if (_session == null) return "接口未就绪，禁止发送。";
            if (_busy) return "正在确认或提交单次请求，不排队、不自动重发。";
            if (_session.Capabilities is not { GroupRead: Support.Yes } and not { GroupWrite: Support.Yes })
                return $"{_session.InterfaceId} · 只监视，未获读写能力。";
            string read = Prepare(Service.组读, out _, out var readHex);
            string write = Prepare(Service.组写, out _, out var writeHex);
            if (read != "" && read == write) return read;
            return $"{_session.InterfaceId} · 读 { (read == "" ? readHex : read) } · 写 { (write == "" ? writeHex : write) }";
        }
    }

    private string Prepare(Service service, out GroupCommand? command, out string hex)
    {
        command = null;
        hex = "";
        if (_session == null || _live == null) return "无可用在线会话。";
        if (service == Service.组读) command = new(_session, service, Target);
        else
        {
            if (_session.Capabilities.GroupWrite != Support.Yes) return "未获写入能力。";
            if (GroupDpt.Bits(Dpt) is not int bits) return GroupDpt.Hint(Dpt);
            // 限定可精确表示的十进制输入，防止过长文本被 decimal 静默舍入。
            if (Value.Length is 0 or > 28 || Value.Any(c => !char.IsAsciiDigit(c) && c != '.') ||
                Value.StartsWith('.') || Value.EndsWith('.') ||
                !decimal.TryParse(Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
                return $"请输入有效数值。{ValueHint}";
            command = new(_session, service, Target, Dpt, number, bits);
        }
        string issue = SendPolicy.Validate(_live.Current, command, out var bytes);
        if (issue == "") hex = "APDU " + Frame.Hex(bytes[9..]);
        return issue;
    }

    private async Task SubmitAsync(OnlineWorkspace live, Session expected, Service service)
    {
        if (_busy || Prepare(service, out var request, out string hex) != "" || request == null ||
            !ReferenceEquals(expected, request.Expected)) return;
        _busy = true;
        Changed();
        try
        {
            string detail = service == Service.组写 ? $"DPT {request.Dpt}   写值 {request.Value}   {ValueHint}\n" : "";
            string prompt = $"确认单次{service}？\n接口 {expected.InterfaceId}\n{expected.Evidence}\n" +
                $"会话 {expected.SessionId}\n目标 {request.Target}\n{detail}{hex}\n不会自动重发。";
            if (!confirm(prompt))
            {
                if (ReferenceEquals(_session, expected)) Result = "已取消，未提交请求。";
                return;
            }
            // 模态对话框期间仍可能中断或换会话。校验完整草稿且始终提交原始请求。
            if (!ReferenceEquals(_session, expected) || !ReferenceEquals(live.Current, expected) ||
                Prepare(service, out var again, out _) != "" || again != request)
            {
                if (ReferenceEquals(_session, expected)) Result = "会话或参数已改变，已取消。";
                return;
            }
            var result = await live.SendAsync(request);
            if (!ReferenceEquals(_session, expected)) return;
            string ack = result.ProtocolAck switch { true => "协议应答肯定", false => "协议应答否定", _ => "无肯定协议应答证据" };
            Result = $"{request.Service} {request.Target} · {(result.Submitted ? "已提交" : "未确认提交")} · {ack}。{result.Message}" +
                " 链路确认和设备反馈单独核对。";
            if (service == Service.组写) _value = "";
        }
        finally
        {
            if (ReferenceEquals(_session, expected)) { _busy = false; Refresh(); }
        }
    }
}
