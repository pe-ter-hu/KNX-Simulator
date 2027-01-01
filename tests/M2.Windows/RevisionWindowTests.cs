using System.Collections.Immutable;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Knx.Desktop;
using Knx.Events;
using Knx.Simulation;
using Knx.ViewModels;

internal static partial class Program
{
    private static async Task VerifyRevisionControls(MainWindow owner, Action layout, Action<FrameworkElement,string> click)
    {
        var folder=Directory.CreateTempSubdirectory("m14-controls-");
        var store=new ConfigurationStore(folder.FullName);
        var a=Profiles.Create(DeviceKind.温度,"室内温度","1.1.1");
        var b=Profiles.Create(DeviceKind.温度,"走廊温度","1.1.2");
        store.Save(Configuration.Empty.Add(a),null);
        store.Save(Configuration.Empty.Add(a).Add(b),null);
        var original=store.Inspect();
        ProjectView? view=null;
        var model=new SimulationViewModel(()=>new(view,()=>true),new(),new(folder.FullName));
        var dialog=new SimulationWindow(model) { Owner=owner };
        bool approve=false;
        string prompt="";
        model.Confirm = text=>{ prompt=text; return approve; };
        void Press(string name) => click(dialog,name);
        async Task FileAction(string name)
        {
            Press(name);
            await model.Pending.WaitAsync(TimeSpan.FromSeconds(15));
            layout();
            Check(model.Ready,model.Status);
        }
        var save=(Button)dialog.FindName("SaveConfig");
        try
        {
            dialog.Show();
            dialog.MinWidth=dialog.Width=1220;
            dialog.MinHeight=dialog.Height=760;
            layout();
            Check(!save.IsEnabled && model.FileState==ConfigurationState.未加载,"未加载必须禁用保存");
            Snapshot(dialog,"M14-Unopened");
            Press("NewConfig");
            Check(model.FileState==ConfigurationState.新建 && save.IsEnabled,"可主动新建");
            await FileAction("SaveConfig");
            Check(prompt.Contains("未加载") && prompt.Contains("空配置") && store.Inspect()==original,model.Status);
            Press("AddDevice");
            await FileAction("SaveConfig");
            Check(model.Status.Contains("取消") && model.Devices.Count==1 && store.Inspect()==original,model.Status);
            Snapshot(dialog,"M14-Declined");
            approve=true;
            await FileAction("OpenConfig");
            Check(model.Devices.Count==2 && !save.IsEnabled,model.Status);
            Press("DeleteDevice");
            store.Save(Configuration.Empty.Add(b),null);
            var peer=store.Inspect();
            await FileAction("SaveConfig");
            Check(model.Status.Contains("已变化") && model.CanSave && peer==store.Inspect(),model.Status);
            Snapshot(dialog,"M14-Stale");
            await FileAction("OpenConfig");
            Press("DeleteDevice");
            approve=false;
            await FileAction("SaveConfig");
            Check(prompt.Contains("空配置") && model.Devices.Count==0 && peer==store.Inspect(),model.Status);
            approve=true;
            await FileAction("SaveConfig");
            Check(!save.IsEnabled && store.Open(null).Devices.Length==0,model.Status);
            var empty=store.Inspect();
            await FileAction("RecoverConfig");
            Check(model.FileState==ConfigurationState.备份恢复 && model.Selected?.Id==b.Id,model.Status);
            Snapshot(dialog,"M14-Recovery");
            approve=false;
            await FileAction("SaveConfig");
            Check(prompt.Contains("备份") && store.Inspect()==empty,model.Status);
            approve=true;
            await FileAction("SaveConfig");
            Check(!save.IsEnabled && store.Inspect().Backup==empty.Backup && store.Open(null).Devices.Single().Id==b.Id,model.Status);
            Console.WriteLine("M14-F01 WPF 未加载禁存、新建拒绝、过期拒写、明确清空、备份恢复和无变化禁存通过");

            Guid group=Guid.NewGuid();
            view=new(new(Guid.NewGuid(),1),ImmutableDictionary<Guid,GroupReference>.Empty.Add(group,new(group,"1/1/1","9.001")));
            Device Bind(Device device) => device with { Ports=[device.Ports[0] with { Group="1/1/1", ProjectGroup=group }] };
            store.Save(new(1,view.Version,[Bind(a),Bind(b)]),view);
            await FileAction("OpenConfig");
            view=view with {Version=view.Version with {Revision=2}};
            Press("StartSimulation");
            Check(!model.Active && model.Status.Contains("修订"),model.Status);
            approve=false;
            Press("UnlinkProject");
            Check(prompt.Contains(a.Name) && prompt.Contains(b.Name) && model.CanUnlink,model.Status);
            approve=true;
            Press("UnlinkProject");
            Check(!model.CanUnlink && model.Devices.All(d=>d.Ports[0].Group=="") && model.CanSave,model.Status);
            Snapshot(dialog,"M14-Unlinked");
            await FileAction("SaveConfig");
            Check(store.Open(null).Devices.Length==2 && store.Open(null).Project==null,model.Status);
            Press("StartSimulation");
            Check(model.Active,model.Status);
            Press("StopSimulation");
            Console.WriteLine("M14-S01 WPF 跨修订拒启、批量解除拒绝与确认、独立配置保存再启动通过");
        }
        finally
        {
            approve=true;
            dialog.Close();
            if (model.Pending.IsCompleted) folder.Delete(true);
        }
    }
}
