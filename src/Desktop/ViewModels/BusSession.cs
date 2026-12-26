using System.Diagnostics;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Diagnostics;

namespace Knx.ViewModels;

public sealed partial class ShellViewModel
{
    private ReplayWorkspace? _replay;
    private Func<string?>? _chooseHistory;
    private readonly Stopwatch _clock = new();
    private readonly CancellationTokenSource _fileStop = new();
    public ActionCommand OpenHistory { get; private set; } = null!;
    public ActionCommand Play { get; private set; } = null!;
    public ActionCommand PauseReplay { get; private set; } = null!;
    public ActionCommand StopReplay { get; private set; } = null!;
    public ActionCommand SwitchMode { get; private set; } = null!;
    public string HistoryName { get; private set; } = "";
    public bool ShowPlayback => _replay?.Current != null;
    public bool ShowHardware => _live != null;
    public string ModeLabel => _live?.Current?.Mode == Mode.BusMonitor ? "退出独占" : "申请独占";
    public string ReplayLabel => _replay?.State == Playback.回放暂停 ? "继续回放" : "开始回放";
    public string Progress => _replay == null ? "" : $"{_replay.Received}/{_replay.Total} · 实发 0";
    public double[] Speeds { get; } = [0.25, 1, 4, 16];
    public double Speed { get => field; set { if (Speeds.Contains(value)) Set(ref field, value); } } = 1;

    private void SetupHistory(Func<string?>? choose)
    {
        _chooseHistory = choose;
        OpenHistory = new(() => Pending = OpenAsync(), () => !_closed && !_busy && choose != null);
        SwitchMode = new(ChangeMode, () => !_closed && !_busy &&
            (_live?.CanEnterExclusive == true || _live?.Current?.Mode == Mode.BusMonitor));
        Play = new(() =>
        {
            if (_replay!.State == Playback.回放暂停) _replay.Resume();
            else
            {
                if (_replay.Received > 0 && !_confirm("重新从头回放将重置本次回放的两页缓存和手选解释。继续？")) return;
                if (!_replay.Bus.Recording && !_replay.Group.Recording &&
                    !_confirm("两页均未记录，本次只推进历史输入。继续？")) return;
                _replay.Start();
            }
            _notice = "";
            _clock.Restart();
            Update();
        }, () => ShowPlayback && !_busy && _replay!.State != Playback.回放中);
        PauseReplay = new(() => { _replay!.Pause(); _clock.Stop(); Update(); },
            () => !_busy && _replay?.State == Playback.回放中);
        StopReplay = new(() => { _replay!.Stop(); _clock.Reset(); Update(); },
            () => !_busy && _replay != null && _replay.State != Playback.离线就绪);
    }

    private void ChangeMode()
    {
        if (_live is not { Current: { } session } live) return;
        var target = session.Mode == Mode.Link ? Mode.BusMonitor : Mode.Link;
        bool confirmed = _confirm($"{session.InterfaceId} · {session.SessionId}\n" +
            (target == Mode.BusMonitor ? "从链路切换至只听独占，暂停群组分发并禁止主动读写。继续？" :
            "退出独占，重新识别原接口并按能力恢复链路和记录意图。继续？"));
        if (!confirmed) return;
        _notice = live.RequestMode(session, target, true) ? "" : "会话已变化、正在发送或能力不足，未切换。";
        Update();
    }

    private async Task OpenAsync()
    {
        bool wasPlaying = _replay?.State == Playback.回放中;
        if (wasPlaying) { _replay!.Pause(); _clock.Stop(); }
        try
        {
            string? path = _chooseHistory!();
            if (string.IsNullOrEmpty(path) || !_confirm("打开历史将结束当前会话、取消重连并替换两页记录。回放全程禁止发送。继续？")) return;
            _busy = true;
            _notice = "正在校验历史文件…";
            Update();
            if (_live != null)
            {
                await _live.DisposeAsync();
                if (_live.ReleaseFailed || _closed) { _notice = ""; return; }
                if (_live.Protocol.Release is { Outcome: ReleaseOutcome.已拒绝 or ReleaseOutcome.超时 or
                    ReleaseOutcome.通信异常 } release) _lastReleaseWarning = $"\n上次连接已释放本地资源。{release.Detail}";
            }
            var history = await BusHistory.OpenAsync(path, _fileStop.Token);
            if (_closed) return;
            var next = new ReplayWorkspace(history);
            _live = null;
            _workspace.End();
            _replay?.End();
            _replay = next;
            HistoryName = Path.GetFileName(path);
            _clock.Reset();
            Group.Use(next);
            Bus.Use(next);
            ActiveTab = 1;
            _notice = "";
        }
        catch (OperationCanceledException) { _notice = "已取消打开。"; }
        catch (Exception ex) { _notice = $"打开失败，保留原缓存。{ex.Message}"; }
        finally
        {
            _busy = false;
            if (!_closed)
            {
                if (wasPlaying && _replay?.State == Playback.回放暂停) { _replay.Resume(); _clock.Start(); }
                Update();
            }
        }
    }

    private void PumpHistory()
    {
        if (_replay is not { Current: { } session, State: Playback.回放中 } replay) return;
        var elapsed = _clock.Elapsed;
        _clock.Restart();
        if (replay.Advance(session, elapsed, Speed)) Update();
    }
}
