using Knx.Events;

namespace Knx.Simulation;

public sealed partial class Simulator
{
    private sealed record Fade(decimal From, decimal To, long Start, (long Due, long Order) End, Trace Trace, EventId Cause);
    private readonly Dictionary<Guid, Fade> _fades = [];
    private readonly Dictionary<Guid, decimal> _lastBrightness = [];

    private decimal Current(Port p)
    {
        if (p.Channel == Channel.电源 && Profiles.IsLight(Get(p.Id).Device.Kind))
            return Current(Get(p.Id).Device.Output(Channel.亮度)) > 0 ? 1 : 0;
        if (!_fades.TryGetValue(p.Id, out var fade)) return _state[p.Id];
        decimal ratio = (decimal)(_now - fade.Start) / (fade.End.Due - fade.Start);
        decimal Mix(decimal a, decimal b) => a + (b - a) * ratio;
        if (p.Channel == Channel.RGB)
        {
            int Component(int shift) => (int)decimal.Round(Mix(((int)fade.From >> shift) & 255,
                ((int)fade.To >> shift) & 255), MidpointRounding.AwayFromZero);
            return (Component(16) << 16) | (Component(8) << 8) | Component(0);
        }
        return decimal.Round(Mix(fade.From, fade.To), p.Channel == Channel.色温 ? 0 : 4, MidpointRounding.AwayFromZero);
    }

    private void Interrupt(Device d, Port p)
    {
        if (!_fades.TryGetValue(p.Id, out var fade)) return;
        _state[p.Id] = Current(p);
        _fades.Remove(p.Id);
        _jobs.Remove(fade.End);
        Cancelled++;
        Emit(fade.Trace, fade.Cause, d, p, EventKind.处理结果, _state[p.Id], Quality.已取消);
        if (p.Channel == Channel.亮度) SyncPower(d);
    }

    private void SyncPower(Device d)
    {
        var level = _state[d.Output(Channel.亮度).Id];
        _state[d.Output(Channel.电源).Id] = level > 0 ? 1 : 0;
        if (level > 0) _lastBrightness[d.Id] = level;
    }

    private void Apply(Device d, Port input, decimal number, Trace trace, EventId request, bool periodic)
    {
        bool light = Profiles.IsLight(d.Kind);
        bool level = light && input.Channel is Channel.电源 or Channel.亮度 or Channel.相对调光;
        var output = d.Output(level ? Channel.亮度 : input.Channel);
        decimal before = Current(output);
        decimal next = number;
        bool stop = input.Channel == Channel.相对调光 && number == 0;
        if (level && input.Channel == Channel.电源)
            next = number == 0 ? 0 : before > 0 ? before : _lastBrightness.GetValueOrDefault(d.Id, 100m);
        if (input.Channel == Channel.相对调光)
            next = stop ? before : Math.Clamp(before + Math.Sign(number) * 100m / (1 << ((int)Math.Abs(number) - 1)), 0, 100);

        if (_faults[d.Id] == Failure.状态不一致)
        {
            var mismatch = Emit(trace, request, d, input, EventKind.处理结果, number, Quality.不一致);
            Emit(trace, mismatch, d, output, EventKind.当前状态, before, Quality.不一致);
            Report(d, output, trace, mismatch, false);
            return;
        }
        if (level && before > 0 && next == 0) _lastBrightness[d.Id] = before;
        Interrupt(d, output);
        bool changed = before != next;
        bool fade = light && d.FadeMs > 0 && changed && !stop;
        var result = Emit(trace, request, d, input, EventKind.处理结果, number,
            fade ? Quality.过渡中 : changed || stop ? Quality.正常 : Quality.重复);

        void Finish()
        {
            _fades.Remove(output.Id);
            _state[output.Id] = next;
            if (level) SyncPower(d);
            void Publish(Port port)
            {
                var state = Emit(trace, result, d, port, EventKind.当前状态, _state[port.Id]);
                if (!Profiles.IsSensor(d.Kind) || periodic || (changed && d.ReportChanges))
                    Report(d, port, trace, state, false);
            }
            Publish(output);
            if (level) Publish(d.Output(Channel.电源));
        }

        if (fade)
        {
            Enqueue(d, d.FadeMs, Finish);
            _fades.Add(output.Id, new(before, next, _now, (_now + d.FadeMs, _order), trace, result));
            Emit(trace, result, d, output, EventKind.当前状态, before, Quality.过渡中);
        }
        else Finish();
    }

    private void Report(Device d, Port p, Trace trace, EventId cause, bool read)
    {
        var quality = FaultQuality(_faults[d.Id]);
        decimal value = Current(p);
        if (quality == Quality.错误反馈)
        {
            var spec = Profiles.Spec(p.Channel);
            value = value == spec.Min ? spec.Max : spec.Min;
        }
        else if (_fades.ContainsKey(p.Id)) quality = Quality.过渡中;
        var feedback = Emit(trace, cause, d, p, read ? EventKind.读取响应 : EventKind.模拟反馈, value, quality);
        if (read || p.Group == "" || quality != Quality.正常) return;
        // 只转发显式绑定的正常反馈。读响应、异常值和捕获不会产生控制。
        foreach (var target in _inputs[p.Group])
        {
            var spec = Profiles.Spec(target.Port.Channel);
            if (value < spec.Min || value > spec.Max)
            {
                Emit(trace, feedback, target.Device, target.Port, EventKind.处理结果, null, Quality.已拦截);
                continue;
            }
            Request(target, value, trace, feedback);
        }
    }
}
