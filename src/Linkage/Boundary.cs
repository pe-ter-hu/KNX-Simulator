using Knx.Core.Contracts;
using Knx.Diagnostics;

namespace Knx.Linkage;

// 宿主在打开诊断、观察或编程入口之前取得此范围。退出后原代次也不能复用。
public sealed class TransactionFence
{
    private int _count;
    internal readonly Lock Gate = new();
    internal long Revision { get; private set; }
    internal bool Busy => _count != 0;
    public IDisposable Enter()
    {
        lock (Gate)
        {
            ++_count;
            ++Revision;
            return new Lease(this);
        }
    }

    private sealed class Lease(TransactionFence owner) : IDisposable
    {
        private bool _closed;
        public void Dispose()
        {
            lock (owner.Gate)
            {
                if (!_closed) --owner._count;
                _closed = true;
            }
        }
    }
}

// 在线只交给扩展已记录的群组快照，绝不传递在线工作区或发送委托。
public sealed record PassiveSource(Session Session, Func<GroupSnapshot> Snapshot);
public sealed record Boundary(string Root, TransactionFence Transactions, Func<bool> IsCurrent,
    PassiveSource? Passive = null)
{
    internal string Check(long revision, bool pending)
    {
        try
        {
            if (!IsCurrent()) return "工程、配置、接口或连接已变更";
            if (Transactions.Busy || Transactions.Revision != revision) return "诊断、管理或编程事务隔离";
            if (pending)
            {
                foreach (var dir in new[] { "Programming-Sim", "M12-Lab", "Transactions-Sim", "Transactions-Offline" })
                {
                    string folder = Path.Combine(Root,dir);
                    try
                    {
                        if (new DirectoryInfo(folder).LinkTarget != null ||
                            Directory.EnumerateFiles(folder,"*.pending").Any()) return "存在未决事务或不可核实的目录";
                    }
                    catch (DirectoryNotFoundException) { }
                }
            }
            return "";
        }
        catch (Exception) { return "无法核实运行上下文"; }
    }
}
