namespace Knx.Application;

// 可手动推进的离线时钟可提供稳定的原始计数地址。单位与 GetTimestamp 一致。
// 回调前借用，末次许可返回后只读计数，不再调用可能改动许可的虚方法。
public interface IProgrammingTimestamp
{
    ref readonly long Timestamp { get; }
}

// 预览、重新识别、记录与交付共用单调时钟起点，确认不续期。
internal sealed class ManagementDeadline(TimeProvider clock)
{
    private readonly long _start = clock.GetTimestamp();
    // 最终移名锁内只可调用框架单调时钟。可重入的替身时钟在入锁前采样。
    internal void CheckSystemTime(CancellationToken token)
    {
        if (ReferenceEquals(clock,TimeProvider.System)) Check(token);
    }

    // 借用计数器，不把外部对象或回调带入最终会话锁。默认值表示无被动计数。
    internal readonly ref struct Sample(ref readonly long counter,long start,long frequency)
    {
        private readonly ref readonly long _counter=ref counter;
        private readonly long _start=start;
        private readonly long _frequency=frequency;
        internal void Verify()
        {
            if (_frequency==0) return;
            long end=Volatile.Read(in _counter);
            if (end<_start || (Int128)end-_start >= 60*(Int128)_frequency)
                throw new InvalidOperationException("许可已过期，禁止继续交付。");
        }
    }

    // 仅用于 M13。保留许可前的时钟检查，许可返回后重新采样，再核对采样期间的撤权。
    internal Sample CheckProgramming(Action checkPermission,CancellationToken token)
    {
        checkPermission();
        Sample sample=default;
        if (clock is IProgrammingTimestamp source)
        {
            long frequency=clock.TimestampFrequency;
            if (frequency<=0) throw new InvalidOperationException("时钟频率异常。");
            sample=new Sample(in source.Timestamp,_start,frequency);
        }
        Check(token);
        if (!ReferenceEquals(clock,TimeProvider.System)) checkPermission();
        token.ThrowIfCancellationRequested();
        sample.Verify();
        return sample;
    }

    public void Check(CancellationToken token)
    {
        var elapsed = clock.GetElapsedTime(_start);
        token.ThrowIfCancellationRequested();
        if (elapsed < TimeSpan.Zero || elapsed >= TimeSpan.FromSeconds(60))
            throw new InvalidOperationException("许可已过期，禁止继续交付。");
    }
}
