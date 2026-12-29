namespace Knx.Application;

// 仅受理手工工程草稿，无会话、设备写入、回读结果或模拟器输入。
public sealed class LocalAddressChange
{
    private readonly ProjectEditor _editor;
    private readonly ProjectDraft _draft;
    private int _reviewed;
    public string Preview { get; }

    public LocalAddressChange(ProjectEditor editor,AddressReview review,string manualAddress)
    {
        if (!ReferenceEquals(editor.Current,review.Snapshot))
            throw new InvalidOperationException("原工程已切换，请重新选择设备。");
        int number=review.Parse(manualAddress);
        review.CheckDestination(number);
        _editor=editor;
        _draft=editor.Edit(review.Device with { Number=number });
        Preview=$"仅修改本地工程，未核实现场。不会改变实物或模拟设备。\n{review.Target}\n"+
            $"手工地址 {review.Original} → {manualAddress}\n{_draft.Description}";
    }

    public bool Apply(bool confirmed)
    {
        if (Interlocked.Exchange(ref _reviewed,1)!=0) throw new InvalidOperationException("工程预览已使用。");
        if (!confirmed) return false;
        _editor.Apply(_draft,true);
        return true;
    }
}
