using System.Windows;
using System.Windows.Controls;
using Knx.Application;
using Knx.Desktop;
using Knx.Offline;
using Knx.Projects;
using Knx.ViewModels;

internal static partial class Program
{
    private static async Task VerifyEngineering(MainWindow window, Action layout, Action<FrameworkElement,string> click)
    {
        var dir = Directory.CreateTempSubdirectory();
        var workspace = new OfflineWorkspace(new SampleSource());
        var shell = new ShellViewModel(workspace, _ => true);
        window.DataContext = shell;
        layout();
        var entry = (Button)window.FindName("ManageButton");
        Check(entry.IsVisible && entry.IsEnabled, "工程入口");
        entry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        layout();
        var view = window.OwnedWindows.OfType<EngineeringWindow>().Single();
        var vm = shell.Manager;
        var review = vm.Confirm;
        bool confirm = true;
        vm.Confirm = message => message.Length > 0 && confirm;
        vm.Pick = _ => Path.Combine(dir.FullName, "住宅.knxwork");
        var list = (ListBox)view.FindName("ObjectList");
        void Press(string id) => click(view, id);
        async Task FileCommand(string name)
        {
            Press(name);
            await vm.Pending.WaitAsync(TimeSpan.FromSeconds(10));
            layout();
            Check(!vm.Status.Contains("失败"), vm.Status);
        }
        void Fill(string name, string number)
        {
            ((TextBox)view.FindName("NodeName")).Text = name;
            ((TextBox)view.FindName("LocalNumber")).Text = number;
            layout();
        }
        void Add(Kind kind, string name, string number = "0")
        {
            ((ComboBox)view.FindName("TypePicker")).SelectedItem = kind;
            layout();
            Press("AddNode");
            Fill(name, number);
            if (kind == Kind.组地址) ((TextBox)view.FindName("GroupType")).Text = "1.001";
            if (kind == Kind.设备) ((ComboBox)view.FindName("RoomPicker")).SelectedIndex = 1;
            layout();
            Press("ApplyDraft");
            Check(!vm.Editing && vm.Selected?.Label.Contains(name) == true, name + " " + vm.Status);
        }
        try
        {
            await FileCommand("NewFile");
            Add(Kind.建筑, "住宅");
            Add(Kind.楼层, "一楼");
            Add(Kind.房间, "客厅");
            Add(Kind.区域, "主区", "1");
            Add(Kind.线路, "照明线", "1");
            Add(Kind.设备, "面板", "1");
            Check(vm.Details.Contains("客厅"), "设备分配房间");
            Add(Kind.主组, "照明", "1");
            Add(Kind.中组, "客厅灯", "2");
            Add(Kind.组地址, "灯具", "3");
            Press("EditNode");
            Fill("新灯", "256");
            Press("ApplyDraft");
            Check(vm.Editing && vm.Status.Contains("越界"), vm.Status);
            Fill("新灯", "4");
            confirm = false;
            Press("ApplyDraft");
            Check(vm.Editing && workspace.Projects.Current.Index!.Target(2563) == "灯具", "拒绝改址");
            confirm = true;
            Press("ApplyDraft");
            Check(workspace.Projects.Current.Index!.Target(2564) == "新灯", vm.Status);
            Press("UndoEdit");
            await FileCommand("SaveFile");
            await FileCommand("CloseFile");
            Check(list.Items.Count == 0, "清除工程树");
            await FileCommand("OpenFile");
            list.SelectedIndex = 8;
            layout();
            Check(list.Items.Count == 9 && vm.Details.Contains("1/2/3") && vm.Header.Contains("已保存")
                && workspace.Projects.Current.Index!.Candidates(2563) == "1.001" && workspace.Tx == 0, vm.Details);
            Snapshot(view, "M8-Engineering");
            await VerifyProducts(view,vm,dir.FullName,layout,click);
            Console.WriteLine("通过  M8 WPF 入口、空间、拓扑、设备位置、组址、拒绝、改址、撤销及保存重开");
            var editor = workspace.Projects.Editor;
            var device = editor.Current!.Data.Nodes.Single(n => n.Kind == Kind.设备);
            var first = device.Location;
            Add(Kind.房间, "客厅");
            var second = vm.Selected!.Id;
            string Key(Guid id) => "[" + id.ToString("N")[..8] + "]";
            Guid Actual() => editor.Current!.Get(device.Id).Location;
            void SelectDevice()
            {
                list.SelectedItem = vm.Rows.Single(r => r.Id == device.Id);
                layout();
            }
            SelectDevice();
            ((ComboBox)view.FindName("TypePicker")).SelectedItem = Kind.空间;
            Press("AddNode");
            var parents = (ComboBox)view.FindName("ParentPicker");
            Check(parents.SelectedIndex == -1 && parents.Items.Count == 2 &&
                parents.Items.Cast<Choice>().All(r => r.Label.Contains(Key(r.Id))), "同名上级不得默认选择第一项");
            Press("DropDraft");
            SelectDevice();
            Press("EditNode");
            var picker = (ComboBox)view.FindName("RoomPicker");
            Check(((Choice)picker.SelectedItem).Id == first &&
                picker.Items.Cast<Choice>().Count(c => c.Label.Contains("客厅") && c.Label.Contains(Key(c.Id))) == 2,
                "同名位置按标识区分");
            picker.SelectedItem = vm.Locations.Single(r => r.Id == second);
            layout();
            Snapshot(view, "M8-RoomSelection");

            // 进入实际模态确认窗口，读取用户所见的差异，先取消再按确认按钮。
            var injected = vm.Confirm;
            vm.Confirm = review;
            void ReviewMove(bool accept)
            {
                string? text = null;
                var inspect = view.Dispatcher.InvokeAsync(() =>
                {
                    var dialog = view.OwnedWindows.OfType<Window>().Single();
                    try
                    {
                        dialog.UpdateLayout();
                        var panel = (DockPanel)dialog.Content;
                        text = panel.Children.OfType<TextBox>().Single().Text;
                        if (!accept) Snapshot(dialog, "M8-RoomPreview");
                        if (accept)
                            panel.Children.OfType<StackPanel>().Single().Children.OfType<Button>()
                                .Single(b => Equals(b.Content, "确认")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                    finally { if (dialog.IsVisible) dialog.DialogResult = false; }
                }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Press("ApplyDraft");
                Check(inspect.Task.IsCompletedSuccessfully && text != null &&
                    text.Contains(Key(first)) && text.Contains(Key(second)) &&
                    text.IndexOf(Key(first), StringComparison.Ordinal) < text.IndexOf(Key(second), StringComparison.Ordinal),
                    "变更窗口须显示原位置和目标标识 " + text + vm.Status);
            }
            ReviewMove(false);
            Check(vm.Editing && Actual() == first, "取消同名移动");
            ReviewMove(true);
            Check(!vm.Editing && Actual() == second, "确认同名移动");
            vm.Confirm = injected;
            Press("UndoEdit");
            Check(Actual() == first, "撤销同名移动");
            SelectDevice();
            Press("EditNode");
            picker.SelectedItem = vm.Locations.Single(r => r.Id == second);
            layout();
            Press("ApplyDraft");
            await FileCommand("SaveFile");
            await FileCommand("SaveFile");
            await FileCommand("CloseFile");
            await FileCommand("OpenFile");
            SelectDevice();
            Check(Actual() == second && vm.Details.Contains(Key(second)) && workspace.Tx == 0, "重开后位置与标识一致");
            Snapshot(view, "M8-RoomReopen");
            Console.WriteLine("通过  M8 同名上级与位置选择、实际差异弹窗、取消、确认、撤销、重复保存及重开");
            // M10-F01-B 由界面完成编辑与保存。使用独立空产品库，避免把已有固定引用当成绑定资格。
            Add(Kind.设备,"面板B","2");
            var b=vm.Selected!.Id;
            SelectDevice();
            Press("RemoveNode");
            Check(editor.Current!.Data.Nodes.All(n=>n.Id!=device.Id),vm.Status);
            await FileCommand("SaveFile");
            Check(ProjectStore.Read(editor.FileName!).Data.Nodes.All(n=>n.Id!=device.Id),"已保存删除 A");
            Press("UndoEdit");
            Check(editor.Current!.Get(device.Id).Number==1 && editor.Current.Get(b).Number==2,vm.Status);
            await FileCommand("SaveFile");
            await FileCommand("CloseFile");
            await FileCommand("OpenFile");
            SelectDevice();
            Check(editor.Current!.Get(device.Id).Location==second && editor.Current.Get(b).Number==2,"重开恢复 A 并保留 B");
            Snapshot(view,"M10-F01-B-Undo");
            var home=Path.Combine(dir.FullName,"撤销绑定");
            var package=Path.Combine(dir.FullName,"撤销.knxprod");
            RevisionFixture.Package(package);
            var lib=ProductLibrary.Open(home);
            lib=lib.Commit(lib.PreviewImport(package),true);
            Check(lib.Pins.IsEmpty,"验证前无固定引用");
            var products=vm.Products(home);
            var catalog=new ProductWindow(products) {Owner=view};
            products.Confirm=_=>true;
            try
            {
                catalog.Show();
                layout();
                await products.Pending.WaitAsync(TimeSpan.FromSeconds(15));
                foreach(var id in new[]{device.Id,b})
                {
                    ((ListBox)catalog.FindName("ProductList")).SelectedIndex=0;
                    ((ComboBox)catalog.FindName("ProductDevice")).SelectedItem=products.Devices.Single(d=>d.Id==id);
                    layout();
                    click(catalog,"BindProduct");
                    await products.Pending.WaitAsync(TimeSpan.FromSeconds(15));
                    layout();
                    Check(products.Binding.Contains("A9 v9") &&
                        ProductLibrary.Open(home).Binding(editor.Current!,id)?.Key.Version==9,products.Status);
                    Snapshot(catalog,id==device.Id ? "M10-F01-B-A" : "M10-F01-B-B");
                }
                Check(ProductLibrary.Open(home).Pins.Length==2 && workspace.Tx==0,"恢复及新增两台均可绑定且禁发");
                Console.WriteLine("通过  M10-F01-B WPF 新增 B、删除 A、保存、撤销、再次保存、重开，两台首次绑定成功");
            }
            finally { catalog.Close(); }
            // 仅在本用例新建的工程目录对应的本机记录上注入故障。
            string retired=ManualDeviceEvidence.FileName(editor.Current!.Data.Id)+".retired";
            var pins=ProductLibrary.Open(home).Pins;
            async Task BlockRetirement()
            {
                SelectDevice();
                Press("RemoveNode");
                File.Move(retired,retired+".held");
                Directory.CreateDirectory(retired);
                try
                {
                    await FileCommand("SaveFile");
                    var status=(TextBlock)view.FindName("Feedback");
                    Check(status.IsVisible && status.Text.Contains("设备标识凭据未同步") &&
                        status.Text.Contains("再次保存") && !editor.Dirty &&
                        ProjectStore.Read(editor.FileName!).Data.Nodes.All(n=>n.Id!=device.Id),vm.Status);
                    Snapshot(view,"M10-R4-Warning");
                }
                finally
                {
                    Directory.Delete(retired);
                    File.Move(retired+".held",retired);
                }
            }
            await BlockRetirement();
            await FileCommand("SaveFile");
            Check(editor.OriginWarning=="" && vm.Status=="保存成功。",vm.Status);
            Press("UndoEdit");
            await FileCommand("SaveFile");
            await FileCommand("CloseFile");
            await FileCommand("OpenFile");
            SelectDevice();
            Check(editor.OriginWarning=="" && ProductLibrary.Open(home).Binding(editor.Current!,device.Id)?.Key.Version==9,
                "重试并撤销后原绑定保持");
            Snapshot(view,"M10-R4-Retry");
            await BlockRetirement();
            await FileCommand("CloseFile");
            await FileCommand("OpenFile");
            Check(vm.Status.Contains("设备标识历史无法核实"),vm.Status);
            Snapshot(view,"M10-R4-Incomplete");
            Add(Kind.设备,"新面板","1");
            var fresh=vm.Selected!.Id;
            await FileCommand("SaveFile");
            Check(fresh!=device.Id && ProductLibrary.Open(home).Binding(editor.Current!,fresh)==null &&
                ProductLibrary.Open(home).Pins.SequenceEqual(pins) && workspace.Tx==0,"历史缺失时新设备独立，旧引用不转移");
            Console.WriteLine("通过  M10 第四轮 WPF 退役同步提示、原会话重试、撤销恢复、重开未核实提示与新设备隔离");
            await FileCommand("CloseFile");
            string ets = Path.Combine(dir.FullName,"测试.knxproj"), target = Path.Combine(dir.FullName,"导入.knxwork");
            Fixture.ImportFile(ets);
            vm.Pick = verb => verb == "导入" ? ets : target;
            bool approved = false;
            bool seen = false;
            vm.Confirm = text =>
            {
                var check = view.Dispatcher.InvokeAsync(() =>
                {
                    var dialog = view.OwnedWindows.OfType<Window>().Single();
                    try
                    {
                        dialog.UpdateLayout();
                        var panel = (DockPanel)dialog.Content;
                        var preview = panel.Children.OfType<TextBox>().Single().Text;
                        seen = preview.Contains("关联 3/3") && preview.Contains("P-1-0_DI-2") && preview.Contains("SHA-256");
                        if (!approved) Snapshot(dialog,"M9-Preview");
                        if (approved) panel.Children.OfType<StackPanel>().Single().Children.OfType<Button>()
                            .Single(b => Equals(b.Content,"确认")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                    finally { if (dialog.IsVisible) dialog.DialogResult = false; }
                }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                bool result = review(text);
                Check(check.Task.IsCompletedSuccessfully && seen,"导入预览明细");
                return result;
            };
            await FileCommand("ImportFile");
            Check(seen && !File.Exists(target) && editor.Current == null, "取消预览不写入");
            approved = true;
            await FileCommand("ImportFile");
            Check(editor.Current?.Data.Links.Length == 3 && vm.Rows.Length == 13 && File.Exists(target+".import.txt"),vm.Status);
            Snapshot(view,"M9-Imported");
            await FileCommand("CloseFile");
            await FileCommand("OpenFile");
            Check(editor.Current?.Data.Links.Length == 3 && workspace.Tx == 0,"重开关联与禁发");
            await FileCommand("CloseFile");
            Console.WriteLine("通过  M9 实窗导入、预览、拒绝、确认、保存、重开、零发送");
        }
        finally { view.Close(); await shell.CloseAsync(); dir.Delete(true); }
    }
}
