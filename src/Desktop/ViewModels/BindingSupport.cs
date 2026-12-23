using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace Knx.ViewModels;

public abstract class Bindable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Notify([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Notify(name);
        return true;
    }
}

public sealed class ActionCommand(Action action, Func<bool>? enabled = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => enabled?.Invoke() ?? true;
    public void Execute(object? parameter)
    {
        if (CanExecute(parameter)) action();
    }
    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

public sealed class ColumnOption(string header, string path, int width) : Bindable
{
    public string Header => header;
    public string Path => path;
    public int Width => width;
    public bool Shown { get => field; set => Set(ref field, value); } = true;

    public static ColumnOption[] Group() =>
    [
        new("序号", "Sequence", 58), new("时间", "Time", 122), new("方向", "Direction", 88),
        new("源地址", "Source", 86), new("源名称", "SourceName", 105),
        new("目标组地址", "Target", 106), new("目标名称", "TargetName", 106),
        new("服务", "Service", 78), new("DPT", "Dpt", 80), new("解析值", "Value", 188),
        new("优先级", "Priority", 78), new("路由计数", "Hop", 88), new("HEX · APDU", "Apdu", 145)
    ];

    public static ColumnOption[] Bus() =>
    [
        new("序号", "Sequence", 58), new("时间", "Time", 122), new("接口", "Interface", 84),
        new("帧类型", "FrameType", 120), new("源", "Source", 92), new("目标", "Target", 95),
        new("重复", "Repeat", 112), new("确认状态", "Confirmation", 113), new("长度", "Length", 65),
        new("异常原因", "Reason", 148), new("原始字节", "RawHex", 366)
    ];
}
