namespace Knx.Application;

// 自定义编程时钟必须提供同一稳定计数位置，单位与 GetTimestamp 相同、频率固定。
// 只在锁外借用。末次许可返回后只读计数，不再调用可能改变许可的虚方法。
public interface IProgrammingTimestamp
{
    ref readonly long Timestamp { get; }
}

// 预览、重新识别、记录与交付共用单调时钟起点，确认不续期。
internal sealed class ManagementDeadline(TimeProvider clock)
{
    private readonly long _start=clock.GetTimestamp();
    private readonly long _frequency;
    private long _last;

    private ManagementDeadline(TimeProvider clock,long frequency) : this(clock)
    {
        _frequency=frequency;
        _last=_start;
    }

    // 此能力要求只用于 M13。普通管理事务仍使用原构造和检查。
    internal static ManagementDeadline ForProgramming(TimeProvider? source)
    {
        if (source==null || ReferenceEquals(source,TimeProvider.System)) return new(TimeProvider.System);
        if (source is not IProgrammingTimestamp stable)
            throw new InvalidOperationException("预览拒绝：自定义编程时钟缺少稳定计数。");
        long frequency=source.TimestampFrequency;
        ref readonly long counter=ref stable.Timestamp;
        long before=Volatile.Read(in counter);
        var deadline=new ManagementDeadline(source,frequency);
        if (frequency<=0 || source.TimestampFrequency!=frequency ||
            deadline._start<before || deadline._start>Volatile.Read(in counter))
            throw new InvalidOperationException("预览拒绝：编程时钟计数或频率不一致。");
        return deadline;
    }

    private void VerifyTicks(long end)
    {
        if (_frequency<=0 || end<_last || (Int128)end-_start>=60*(Int128)_frequency)
            throw new InvalidOperationException("许可已过期，禁止继续交付。");
        _last=end;
    }

    // 只跨越本次同步的材料核验与移名，不持有自定义时钟对象。
    internal readonly ref struct Sample(ref readonly long counter)
    {
        private readonly ref readonly long _counter=ref counter;
        internal long Read()=>Volatile.Read(in _counter);
    }

    // 两处生效边界共用。权限回调可以推进时间，最后主动采样又可能撤权。
    internal Sample CheckProgramming(Action checkPermission,CancellationToken token)
    {
        checkPermission();
        if (ReferenceEquals(clock,TimeProvider.System))
        {
            Check(token);
            return default;
        }
        if (clock is not IProgrammingTimestamp source || _frequency<=0)
            throw new InvalidOperationException("编程时钟缺少稳定计数。");
        var sample=new Sample(in source.Timestamp);
        VerifyTicks(sample.Read());
        Check(token);
        checkPermission();
        VerifyCommit(sample,token);
        return sample;
    }

    // 持锁路径只读系统单调时钟或已借用的计数，不调用自定义时钟或权限判断。
    internal void VerifyCommit(Sample sample,CancellationToken token)
    {
        if (ReferenceEquals(clock,TimeProvider.System)) Check(token);
        else VerifyTicks(sample.Read());
        token.ThrowIfCancellationRequested();
    }

    public void Check(CancellationToken token)
    {
        if (_frequency>0)
        {
            long now=clock.GetTimestamp();
            token.ThrowIfCancellationRequested();
            if (clock.TimestampFrequency!=_frequency) throw new InvalidOperationException("编程时钟频率已变化。");
            VerifyTicks(now);
            return;
        }
        var elapsed = clock.GetElapsedTime(_start);
        token.ThrowIfCancellationRequested();
        if (elapsed < TimeSpan.Zero || elapsed >= TimeSpan.FromSeconds(60))
            throw new InvalidOperationException("许可已过期，禁止继续交付。");
    }
}
