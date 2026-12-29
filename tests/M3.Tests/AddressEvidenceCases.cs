using System.Text.Json;
using System.Text.Json.Nodes;
using Knx.Application;
using Knx.Core.Contracts;
using Knx.Projects;
using Knx.Routing;
using Knx.Tunneling;
using Knx.Usb;
using static Knx.Application.DiagnosticState;

namespace M3.Tests;

internal static partial class Program
{
    // 同一文件可在第四轮树直接编译。采集元数据使用公开 JSON 输入，旧版会忽略新增的字段。
    private static bool AddressEvidenceCases()
    {
        var root=Directory.CreateTempSubdirectory();
        try
        {
            var editor=new ProjectSession().Editor;
            editor.Create("离线证据");
            Guid device=default;
            foreach(var kind in new[]{Kind.区域,Kind.线路,Kind.设备})
            {
                var n=new Node(Guid.NewGuid(),kind,kind.ToString(),device,1);
                editor.Apply(editor.Add(n),true);
                device=n.Id;
            }
            string project=Path.Combine(root.FullName,"工程.knxwork");
            editor.Save(project);
            var original=File.ReadAllBytes(project);
            ManagementInspection New()=>new(editor,device,root.FullName,()=>true);
            string Folder()=>Path.Combine(root.FullName,Guid.NewGuid().ToString("N"));
            static string[] Files(string path,string pattern)=>Directory.Exists(path)?
                Directory.GetFiles(path,pattern,SearchOption.AllDirectories):[];
            int total=0,passed=0;
            bool all=true;
            void Test(string label,Func<bool> body)
            {
                total++;
                Console.Write($"{label} · ");
                try
                {
                    if(body()) { passed++; Console.WriteLine("通过"); return; }
                }
                catch(Exception ex) { Console.Write(ex.Message+" "); }
                Console.WriteLine("不符");
            }
            void Tally(string group)
            {
                Console.WriteLine($"M12-{group} 同例 {passed}/{total}");
                all &= passed==total && total>0;
                total=passed=0;
            }
            const string prog="2900B0E011010000010140",dd="2900B060110211FE0303400701";
            const string write="1100B0E0000000000D03DEAABBCC112233110200000000";
            static string Sn(int address,int end)=>$"2900B0E011{address:X2}00000B03DDAABBCC1122{end:X2}00000000";
            string a=Sn(1,51),moved=Sn(2,51),b=Sn(3,52),c=Sn(5,53);
            static OfflineLineImage Image(string rows,bool before=false)=>new(rows,true,before?prog:dd);
            static OfflineLineImage Capture(OfflineLineImage i,Guid? capture,bool independent=false)=>
                JsonSerializer.Deserialize<OfflineLineImage>(JsonSerializer.Serialize(new
                {
                    i.SerialResponses,i.Complete,i.AdditionalResponses,CaptureId=capture,IndependentFragment=independent
                }))!;
            static string Ip(string raw,int seq,int channel=7)=>
                $"06100420{10+raw.Length/2:X4}04{channel:X2}{seq&255:X2}00"+raw;
            static string Hid(string raw)=>$"0113{8+raw.Length/2:X2}0008{raw.Length/2:X4}01030000"+raw.PadRight(106,'0');
            var plain=new InspectionInput(new CemiManagementFormat(),InspectionTask.改址记录复核,
                "1.1.254","1.1.2","AABBCC112233",1,7,91,0,write);
            var tunnel=plain with {Format=new TunnelingAdapter.ManagementFormat(),Packets=Ip(write,91)};
            static bool Outcome(ManagementResult result,string folder,DiagnosticState expected,bool pending)
            {
                int p=Files(folder,"*.pending").Length,v=Files(folder,"*.verified").Length;
                Console.Write($"{result.State} 未决={p} verified={v} · ");
                return result.State==expected && result.Pending==pending && p==(pending?1:0) &&
                    v==(expected==回读确认成功?1:0);
            }
            bool Trial(InspectionInput input,OfflineLineImage pre,OfflineLineImage post,DiagnosticState state)
            {
                var path=Folder();
                int calls=0;
                var r=New().VerifySerialWrite(path,input,()=>{calls++;return pre;},()=>post,_=>true);
                return Outcome(r,path,state,state==结果不确定) && (state!=回读确认成功 || calls==3);
            }
            OfflineLineImage Start(int n)=>new(Ip(a,n),true,Ip(prog,n+1));
            OfflineLineImage End(int n)=>new(Ip(moved,n),true,Ip(dd,n+1));
            foreach(var (first,last,state) in new[]{
                (0,0,结果不确定),(0,2,回读确认成功),(254,254,结果不确定),(254,0,回读确认成功),
                (255,1,回读确认成功),(253,255,回读确认成功),(0,1,结果不确定),(0,3,结果不确定)})
                Test($"F03 {first},{(first+1)&255} → {last},{(last+1)&255}",()=>
                    Trial(tunnel with {ResponseSequence=(byte)first},Start(first),End(last),state));
            Test("F03 前段重复",()=>Trial(tunnel,Start(0) with {AdditionalResponses=Ip(prog,0)},End(2),请求被拒绝));
            Test("F03 后段重复",()=>Trial(tunnel,Start(0),End(2) with {AdditionalResponses=Ip(dd,2)},结果不确定));
            Test("F03 前段错通道",()=>Trial(tunnel,Start(0) with {SerialResponses=Ip(a,0,8)},End(2),请求被拒绝));
            Test("F03 后段错通道",()=>Trial(tunnel,Start(0),End(2) with {AdditionalResponses=Ip(dd,3,8)},结果不确定));
            Test("F03 发送序号独立且必须匹配",()=>Trial(tunnel with {RequestSequence=0},Start(0),End(2),请求被拒绝));
            Test("F03 多设备跨界乱序清单",()=>Trial(tunnel with {ResponseSequence=254},
                new(Ip(a,254)+"\n"+Ip(b,255),true,Ip(prog,0)),
                new(Ip(b,1)+"\n"+Ip(moved,2),true,Ip(dd,3)),回读确认成功));
            Guid id=Guid.NewGuid();
            Test("F03 同一采集",()=>Trial(tunnel,Capture(Start(0),id),Capture(End(2),id),回读确认成功));
            Test("F03 不同采集",()=>Trial(tunnel,Capture(Start(0),id),Capture(End(2),Guid.NewGuid()),结果不确定));
            Test("F03 无关联的前片段",()=>Trial(plain,Capture(Image(a,true),null,true),Image(moved),请求被拒绝));
            Test("F03 无关联的后片段",()=>Trial(plain,Image(a,true),Capture(Image(moved),null,true),结果不确定));
            Test("F03 独立片段即使序号相邻",()=>Trial(tunnel,Start(0),Capture(End(2),null,true),结果不确定));
            Test("F03 USB 单报告",()=>Trial(plain with {Format=new UsbAdapter.ManagementFormat(),Packets=Hid(write)},
                new(Hid(a),true,Hid(prog)),new(Hid(moved),true,Hid(dd)),回读确认成功));
            Test("F03 路由仅指示",()=>Trial(plain with {Format=new RoutingAdapter.ManagementFormat()},Image(a,true),Image(moved),请求被拒绝));
            bool Recover(string path,InspectionInput input,OfflineLineImage post,bool ok)
            {
                int beforeCalls=0;
                var r=New().VerifySerialWrite(path,input,()=>{beforeCalls++;throw new Exception("恢复重走前置");},
                    ()=>post,_=>true,true);
                return Outcome(r,path,ok?回读确认成功:需要人工恢复,!ok) && beforeCalls==0 &&
                    !r.Evidence.Contains("单次写入记录匹配");
            }
            foreach(var (label,rx,tx,last,ok) in new[]{("正常恢复",0,91,2,true),("重置",0,91,0,false),
                ("篡改接收起点",2,91,2,false),("篡改发送起点",0,92,2,false)})
                Test("F03 "+label,()=>
                {
                    string path=Folder();
                    var r=New().VerifySerialWrite(path,tunnel,()=>Start(0),()=>End(2) with {Complete=false},_=>true);
                    return r.Pending && Recover(path,tunnel with {ResponseSequence=(byte)rx,RequestSequence=(byte)tx,
                        Packets=""},End(last),ok);
                });
            Test("F03 恢复绑定原采集",()=>
            {
                string path=Folder();
                var r=New().VerifySerialWrite(path,tunnel,()=>Capture(Start(0),id),()=>End(2) with {Complete=false},_=>true);
                return r.Pending && Recover(path,tunnel,Capture(End(2),Guid.NewGuid()),false) &&
                    Recover(path,tunnel,Capture(End(2),id),true);
            });
            Test("F03 恢复回绕",()=>
            {
                string path=Folder();
                var start=tunnel with {ResponseSequence=254};
                var r=New().VerifySerialWrite(path,start,()=>Start(254),()=>End(0) with {Complete=false},_=>true);
                return r.Pending && Recover(path,start,End(0),true);
            });
            Test("F03 前段缺号",()=>Trial(tunnel,Start(0) with {AdditionalResponses=Ip(prog,2)},End(2),请求被拒绝));
            Test("F03 缺失采集标识",()=>Trial(plain,Capture(Image(a,true),id),Image(moved),结果不确定));
            Test("F03 空采集标识",()=>Trial(plain,Capture(Image(a,true),Guid.Empty),Image(moved),请求被拒绝));
            Tally("F03");

            var pre=Image(a+"\n"+b,true);
            var post=Image(moved+"\n"+b);
            var changes=new[]{("消失",moved),("迁移",moved+"\n"+Sn(4,52)),("替换",moved+"\n"+Sn(3,53)),
                ("新增",moved+"\n"+b+"\n"+c),("重复身份",moved+"\n"+b+"\n"+Sn(4,52)),
                ("地址冲突",moved+"\n"+b+"\n"+Sn(3,53)),("目标身份重复",moved+"\n"+Sn(3,51))};
            Test("F04 B 不变",()=>Trial(plain,pre,post,回读确认成功));
            Test("F04 清单乱序",()=>Trial(plain,pre,Image(b+"\n"+moved),回读确认成功));
            Test("F04 多台重排",()=>Trial(plain,Image(b+"\n"+a+"\n"+c,true),Image(c+"\n"+b+"\n"+moved),回读确认成功));
            Test("F04 同数同身份互换地址",()=>Trial(plain,Image(a+"\n"+b+"\n"+c,true),
                Image(moved+"\n"+Sn(5,52)+"\n"+Sn(3,53)),结果不确定));
            foreach(var (label,rows) in changes)
            {
                Test("F04 交付后"+label,()=>Trial(plain,pre,Image(rows),结果不确定));
                Test("F04 恢复"+label,()=>
                {
                    string path=Folder();
                    var r=New().VerifySerialWrite(path,plain,()=>pre,()=>post with {Complete=false},_=>true);
                    var file=Files(path,"*.pending").Single();
                    var bytes=File.ReadAllBytes(file);
                    return r.Pending && Recover(path,plain,Image(rows),false) && File.ReadAllBytes(file).SequenceEqual(bytes)
                        && Recover(path,plain,post,true);
                });
            }
            foreach(int step in new[]{2,3})
            foreach(var (label,rows) in changes.Take(4))
                Test($"F04 前置第{step}次"+label,()=>
                {
                    int calls=0;
                    string path=Folder();
                    var r=New().VerifySerialWrite(path,plain,()=>++calls==step?Image(rows.Replace(moved,a),true):pre,
                        ()=>post,_=>true);
                    return Outcome(r,path,请求被拒绝,false) && calls==step &&
                        Files(path,"*.not-sent").Length==(step==3?1:0);
                });
            Test("F04 复核重排",()=>
            {
                int calls=0;
                string path=Folder();
                var r=New().VerifySerialWrite(path,plain,()=>++calls==2?Image(b+"\n"+a,true):pre,()=>post,_=>true);
                return Outcome(r,path,回读确认成功,false);
            });
            string Pending()
            {
                string path=Folder();
                var r=New().VerifySerialWrite(path,plain,()=>pre,()=>Image(moved) with {Complete=false},_=>true);
                Check(r.Pending && r.State==结果不确定);
                return path;
            }
            Test("F04 原始前后记录保全",()=>
            {
                string path=Pending();
                var raw=Files(path,"*.json").Select(File.ReadAllText).ToArray();
                return raw.Any(x=>x.Contains(a)&&x.Contains(b)&&x.Contains(write)) &&
                    raw.Any(x=>x.Contains(moved)&&x.Contains(dd)) && Recover(path,plain,post,true) &&
                    raw.All(x=>Files(path,"*.json").Any(f=>File.ReadAllText(f)==x));
            });
            foreach(string fault in new[]{"丢失","截断","有效 JSON 内替换","版本不支持","旧版未决","意图损坏"})
                Test("F04 "+fault,()=>
                {
                    string path=Pending();
                    string file=Files(path,"*.pending").Single();
                    var item=JsonNode.Parse(File.ReadAllText(file))!.AsObject();
                    string baseline=file+"."+Guid.Parse(item["Operation"]!.ToString()).ToString("N")+".before.json";
                    // 第四轮没有清单文件。仍投放相应异常输入，确保进入真实恢复路径。
                    if(!File.Exists(baseline) && fault is "有效 JSON 内替换" or "版本不支持")
                        File.WriteAllText(baseline,JsonSerializer.Serialize(new {Version=1,Before=pre}));
                    switch(fault)
                    {
                        case "丢失": File.Delete(baseline);break;
                        case "截断": File.WriteAllText(baseline,"{");break;
                        case "有效 JSON 内替换": File.WriteAllText(baseline,File.ReadAllText(baseline).Replace(b,Sn(3,53)));break;
                        case "版本不支持":
                            var copy=JsonNode.Parse(File.ReadAllText(baseline))!;
                            copy["Version"]=99;
                            File.WriteAllText(baseline,copy.ToJsonString());
                            break;
                        case "旧版未决":
                            item.Remove("EvidenceHash");
                            File.WriteAllText(file,item.ToJsonString());
                            File.Delete(baseline);
                            break;
                        case "意图损坏": File.WriteAllText(file,"{");break;
                    }
                    var bytes=File.ReadAllBytes(file);
                    return Recover(path,plain,post,false) && File.ReadAllBytes(file).SequenceEqual(bytes);
                });
            Test("F04 归档失败保留未决",()=>
            {
                var path=Pending();
                string file=Files(path,"*.pending").Single();
                var bytes=File.ReadAllBytes(file);
                var op=Guid.Parse(JsonNode.Parse(bytes)!["Operation"]!.ToString());
                Directory.CreateDirectory(file+"."+op.ToString("N")+".verified");
                return Recover(path,plain,post,false) && File.ReadAllBytes(file).SequenceEqual(bytes);
            });
            Test("F04 归档前再次损坏",()=>
            {
                string path=Pending();
                var r=New().VerifySerialWrite(path,plain,()=>throw new Exception(),()=>
                {
                    var pending=Files(path,"*.pending").Single();
                    string op=Guid.Parse(JsonNode.Parse(File.ReadAllText(pending))!["Operation"]!.ToString()).ToString("N");
                    File.WriteAllText(pending+"."+op+".before.json","{}");
                    return post;
                },_=>true,true);
                return Outcome(r,path,需要人工恢复,true);
            });
            Test("F04 重开完整恢复无写请求",()=>Recover(Pending(),plain with {Packets=""},post,true));
            Test("F04 工程未变且无模拟记录",()=>!editor.Dirty && original.SequenceEqual(File.ReadAllBytes(project)) &&
                Directory.GetDirectories(root.FullName,"Transactions-Sim",SearchOption.AllDirectories).Length==0);
            Test("F04 孤立清单阻止二次提交",()=>
            {
                string path=Pending();
                File.Delete(Files(path,"*.pending").Single());
                int calls=0;
                var r=New().VerifySerialWrite(path,plain,()=>{calls++;return pre;},()=>post,_=>true);
                return r.Pending && r.State==需要人工恢复 && calls==0 && Files(path,"*.verified").Length==0;
            });
            Test("F04 交付后归档失败",()=>
            {
                string path=Folder();
                var r=New().VerifySerialWrite(path,plain,()=>pre,()=>
                {
                    var pending=Files(path,"*.pending").Single();
                    string op=Guid.Parse(JsonNode.Parse(File.ReadAllText(pending))!["Operation"]!.ToString()).ToString("N");
                    Directory.CreateDirectory(pending+"."+op+".verified");
                    return post;
                },_=>true);
                return Outcome(r,path,结果不确定,true) && Files(path,"*.verified.*.txt").Length==0;
            });
            Test("F04 交付前清单损坏",()=>
            {
                string path=Folder();
                int calls=0;
                var r=New().VerifySerialWrite(path,plain,()=>
                {
                    if(++calls==3)
                    {
                        string pending=Files(path,"*.pending").Single();
                        string op=Guid.Parse(JsonNode.Parse(File.ReadAllText(pending))!["Operation"]!.ToString()).ToString("N");
                        File.WriteAllText(pending+"."+op+".before.json","{}");
                    }
                    return pre;
                },()=>post,_=>true);
                return Outcome(r,path,需要人工恢复,true) && !r.Evidence.Contains("单次写入记录匹配");
            });
            Test("F04 重开拒绝跨事务清单",()=>
            {
                var path=Pending();
                var other=Pending();
                var raw=Files(other,"*.before.json").SingleOrDefault();
                if(raw!=null) File.Copy(raw,Files(path,"*.before.json").Single(),true);
                return Recover(path,plain,post,false);
            });
            Tally("F04");
            return all;
        }
        finally { root.Delete(true); }
    }
}
