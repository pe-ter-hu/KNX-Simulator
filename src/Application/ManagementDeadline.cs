namespace Knx.Application;

// 预览、重新识别、记录与交付共用单调时钟起点，确认不续期。
internal sealed class ManagementDeadline(TimeProvider clock)
{
    private readonly long _start = clock.GetTimestamp();
    public void Check(CancellationToken token)
    {
        var elapsed = clock.GetElapsedTime(_start);
        token.ThrowIfCancellationRequested();
        if (elapsed < TimeSpan.Zero || elapsed >= TimeSpan.FromSeconds(60))
            throw new InvalidOperationException("许可已过期，未交付。请重新预览并确认。");
    }
}
