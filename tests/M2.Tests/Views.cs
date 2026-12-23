using Knx.Application;
using Knx.Core.Contracts;
using Knx.Offline;
using Knx.ViewModels;

internal static partial class Program
{
    private static ShellViewModel Loaded(int capacity = 10_000)
    {
        var shell = new ShellViewModel(new OfflineWorkspace(new SampleSource(), capacity), _ => true);
        Equal(false, shell.Step.CanExecute(null));
        Equal(false, shell.Group.Record.CanExecute(null));
        shell.Load.Execute(null);
        shell.Group.Record.Execute(null);
        shell.Bus.Record.Execute(null);
        return shell;
    }

    private static void Step(ShellViewModel shell, int count)
    {
        for (int i = 0; i < count; i++) shell.Step.Execute(null);
    }

    private static void ViewCommands()
    {
        var shell = Loaded();
        var (g, b) = (shell.Group, shell.Bus);
        Step(shell, 3);
        g.Selected = g.Rows[1];
        var frozen = g.Selected;
        g.Pause.Execute(null);
        g.Columns[0].Shown = false;
        g.Keyword = "亮度";
        shell.ActiveTab = 1;
        Step(shell, 6);
        b.Address = "1/2/3";
        Equal((3, 9, 9, 4), (g.Rows.Count, g.Count, b.Count, b.Rows.Count));
        Equal(true, ReferenceEquals(frozen, g.Selected) && b.Columns[0].Shown);
        shell.ActiveTab = 0;
        g.Pause.Execute(null);
        Equal("L05", g.Rows.Single().Record.Capture.Input.InputId);
        Equal(null, g.Selected);
        g.Reset.Execute(null);
        Equal((9, 4, false), (g.Rows.Count, b.Rows.Count, g.Columns[0].Shown));
        g.ShowAll.Execute(null);
        Equal(true, g.Columns.All(x => x.Shown));
        b.Pause.Execute(null);
        b.Record.Execute(null);
        shell.Fill.Execute(null);
        Equal((12, 9, 4), (g.Count, b.Count, b.Rows.Count));
        b.Clear.Execute(null);
        Equal((true, "1/2/3", 0, 12), (b.Paused, b.Address, b.Count, g.Count));
    }

    private static void Selection()
    {
        var shell = Loaded(3);
        var g = shell.Group;
        Step(shell, 3);
        g.Selected = g.Rows[0];
        g.Take.Execute(null);
        g.Pause.Execute(null);
        Step(shell, 2);
        Equal(1UL, g.Selected!.Sequence);
        g.Pause.Execute(null);
        Equal(null, g.Selected);
        Equal("", g.Parameters);
        Equal(true, g.DisplayState.Contains("覆盖 2") && g.DisplayState.Contains("所选记录已覆盖"));
        g.Selected = g.Rows[2];
        Step(shell, 1);
        Equal(5UL, g.Selected!.Sequence);
        g.Clear.Execute(null);
        Equal((0, 0L, 0L, true), (g.Count, g.Overwritten, g.Errors, g.Recording));
        Equal(null, g.Selected);
        Equal(3, shell.Bus.Count);
    }

    private static void ViewSessions()
    {
        bool answer = false;
        var w = new OfflineWorkspace(new SampleSource());
        var shell = new ShellViewModel(w, _ => answer);
        shell.Load.Execute(null);
        shell.Step.Execute(null);
        Equal(0, w.Received);
        shell.Group.Record.Execute(null);
        shell.Fill.Execute(null);
        var g = shell.Group;
        g.Selected = g.Rows[6];
        g.UsePercent.Execute(null);
        g.Take.Execute(null);
        Equal("50.2%", g.Selected!.Value);
        Equal(true, g.Parameters.Contains("5.001") && g.Selected.Evidence.Contains("5.001+5.010"));
        g.UseDefault.Execute(null);
        Equal(true, g.Selected!.Value.Contains("冲突"));
        shell.SourceIndex = 1;
        shell.Load.Execute(null);
        Equal((false, 0, 12), (shell.Exclusive, shell.SourceIndex, g.Count));
        answer = true;
        shell.SourceIndex = 1;
        shell.Load.Execute(null);
        Equal((true, 1, false), (shell.Exclusive, shell.ActiveTab, g.Record.CanExecute(null)));
        shell.Bus.Record.Execute(null);
        shell.Fill.Execute(null);
        Equal((0, 4), (g.Count, shell.Bus.Count));
        shell.ExitExclusive.Execute(null);
        Equal((Mode.Link, 0, false), (w.Current!.Mode, w.Received, g.Recording));
        shell.Close();
        Equal(null, w.Current);
    }

    private static void Columns()
    {
        var shell = Loaded();
        shell.Fill.Execute(null);
        var (g, b) = (shell.Group, shell.Bus);
        Equal((13, 11), (g.Columns.Length, b.Columns.Length));
        foreach (var page in new[] { g, b })
            foreach (var row in page.Rows)
                foreach (var col in page.Columns)
                    Equal(true, typeof(RowViewModel).GetProperty(col.Path)?.GetValue(row) != null, col.Header);
        Equal(("10:00:00.080", "40 ms", "100%"), (g.Rows[4].Time, g.Rows[4].Delta, g.Rows[4].Value));
        Equal("TX 历史", g.Rows[9].Direction);
        Equal(("1.1.1*", "1/2/3*", "否（受限）", "接口未提供"),
            (b.Rows[14].Source, b.Rows[14].Target, b.Rows[14].Repeat, b.Rows[14].Confirmation));
        shell.SourceIndex = 1;
        shell.Load.Execute(null);
        b.Record.Execute(null);
        shell.Fill.Execute(null);
        Equal(("ACK", "不适用", "38 ms"), (b.Rows[1].Confirmation, b.Rows[2].Confirmation, b.Rows[2].Delta));
        Equal(true, b.Rows[2].Summary.Contains("3B") && b.Rows[2].RawHex.EndsWith("3A"));
        shell.End.Execute(null);
        Equal((4, false, false), (b.Count, b.Recording, shell.Step.CanExecute(null)));
    }
}
