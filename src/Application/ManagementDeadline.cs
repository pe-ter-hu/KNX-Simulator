namespace Knx.Application;

// 预览、重新识别、记录与交付共用单调时钟起点，确认不续期。
internal sealed class ManagementDeadline(TimeProvider clock)
{
    private readonly long _start = clock.GetTimestamp();
    // 最终移名锁内只可调用框架单调时钟。可重入的替身时钟在入锁前采样。
    internal void CheckSystemTime(CancellationToken token)
    {
        if (ReferenceEquals(clock,TimeProvider.System)) Check(token);
    }

    public void Check(CancellationToken token)
    {
        var elapsed = clock.GetElapsedTime(_start);
        token.ThrowIfCancellationRequested();
        if (elapsed < TimeSpan.Zero || elapsed >= TimeSpan.FromSeconds(60))
            throw new InvalidOperationException("许可已过期，禁止继续交付。");
    }
}
