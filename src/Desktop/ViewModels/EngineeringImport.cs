namespace Knx.ViewModels;

public sealed partial class EngineeringViewModel
{
    private CancellationTokenSource? _import;
    public bool Importing => _import != null;
    public int ImportProgress { get => field; private set => Set(ref field,value); }
    public ActionCommand Import { get; }
    public ActionCommand CancelImport { get; }

    private async Task ImportAsync()
    {
        using var job = new CancellationTokenSource();
        try
        {
            string? path = Pick("导入");
            if (path == null) return;
            Busy = true;
            _import = job;
            ImportProgress = 0;
            Status = "正在检查 ETS 文件并生成预览，当前工程保持不变。";
            Notify("");
            _refresh();
            var progress = new Progress<int>(n => { if (_import == job) ImportProgress = n; });
            var draft = await Task.Run(() => _editor.PreviewImport(path,job.Token,progress));
            job.Token.ThrowIfCancellationRequested();
            Status = "已取消导入，当前工程保持不变。";
            if (!Confirm(draft.Description)) return;
            job.Token.ThrowIfCancellationRequested();
            string? target = Pick("另存为");
            if (target == null) return;
            job.Token.ThrowIfCancellationRequested();
            _import = null;
            Notify(nameof(Importing));
            Status = "正在校验并保存独立工程及差异记录…";
            await Task.Run(() => _editor.ApplyImport(draft,target,true,job.Token));
            Refresh(null);
            Status = $"已导入 {Rows.Length} 个节点。差异记录见 {target}.import.txt"+_editor.OriginWarning;
        }
        catch (OperationCanceledException) { Status = "已取消导入，当前工程保持不变。"; }
        catch (Exception e) { Status = $"导入失败。{e.Message}"; }
        finally
        {
            _import = null;
            Busy = false;
            Notify("");
            _refresh();
        }
    }
}
