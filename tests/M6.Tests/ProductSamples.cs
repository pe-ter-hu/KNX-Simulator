using System.Security.Cryptography;
using Knx.Application;
using Knx.Projects;

internal static partial class Program
{
    // 仅在指定仓库的 Windows Actions 或显式本地样本命令中运行。正式程序无联网依赖。
    private static async Task VerifyCatalogSamples(string? directory)
    {
        const string examples="thelsing/knx/980c047ad7fc5e27bf2fae95e48acde5d5e0b4fd/examples/";
        const string test2="XKNX/xknxproject/981d428f827ff41f761bc42bc6ccb9ff3d2170a2/test/resources/xknx_test_project_no_password.knxproj";
        (string Path,string Digest)[] samples =
        [
            ("knx-demo/knx-demo-tp.knxprod","1227C078C9B77CD4E254ED4F3088C011FC02ACC69DE3B3809B3E051D068C410F"),
            ("knx-433Dio/knx-433.knxprod","47248AE753EF25F02D8EF8AD23D734D793CFD22347F7EAD7DE27D25FB8BE2128"),
            ("knx-bme680/bme680.knxprod","D679E07AB4980C2EBC48D7271182B8DCB60C8A4A5A4F2C240C7ADBF22E88C5E2"),
            ("knx-demo-diy/knx-demo-diy-tp.knxprod","1227C078C9B77CD4E254ED4F3088C011FC02ACC69DE3B3809B3E051D068C410F"),
            ("knx-demo/knx-demo-ip.knxprod","531CACCDC6A3D80037CD9703280A882FCAD0ACF04D5774820BFA135F93FC8891"),
            ("knx-demo/knx-demo-rf.knxprod","66DCE03351D400A2B7D895E78DB86A358A380468D2BE1CB1469933D77142B0D0"),
            ("knx-h8i8o/knx-h8i8o.knxprod","02C4A7F380E125C8F7746028B0839820E1DCDF52B76744746B0F9DADF5DFD3DA"),
            ("knx-pzem004/knx-pzem004t.knxprod","0BDB8F3A8B8D66484A065A4098DAEEDC54CB7DD16929B3F247A97A4BD0ED2080"),
            ("knx-sonoffS20/knx-sonoffS20.knxprod","678EA6B5B510A37613EE8D8237EA75207181A4E48D38D62AE9CE2976749CC31C"),
        ];
        using var client=new HttpClient { Timeout=TimeSpan.FromSeconds(20), MaxResponseContentBufferSize=32*1024*1024 };
        async Task<string> Prepare(string remote,string digest)
        {
            string name=Path.GetFileName(remote);
            string path=directory==null ? FilePath(name) : Path.Combine(directory,name);
            if(directory==null)
            {
                for(int retry=0;;retry++)
                {
                    try
                    {
                        var data=await client.GetByteArrayAsync("https://raw.githubusercontent.com/"+remote);
                        await File.WriteAllBytesAsync(path,data);
                        break;
                    }
                    catch(Exception ex) when(retry<2 && ex is HttpRequestException or TaskCanceledException)
                    {
                        await Task.Delay(1000*(retry+1));
                    }
                }
            }
            Check(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))==digest,name+" 摘要不符");
            return path;
        }

        string mixed=FilePath("混合公开库");
        var db=ProductLibrary.Open(mixed);
        foreach(var sample in samples)
        {
            var path=await Prepare(examples+sample.Path,sample.Digest);
            string name=Path.GetFileNameWithoutExtension(path);
            if(name=="knx-h8i8o")
            {
                try { db.PreviewImport(path); throw new Exception("误接收 Schema 14"); }
                catch(InvalidDataException e) when(e.Message.Contains("版本")) { Console.WriteLine("Schema 14 正确拒绝 "+sample.Digest); }
                continue;
            }
            if(name=="knx-demo-tp")
            {
                var session=new ProjectSession();
                Check(await session.LoadAsync(path));
                VerifyPublicSample(session.Current);
            }
            ProductSample(path);
            VerifyParameterSample(path,name);
            VerifyProgrammingSample(path,name);
            var project=Manual(FilePath(name+".knxwork")).Current!;
            var device=project.Data.Nodes.Single(n=>n.Kind==Kind.设备).Id;
            if(name=="knx-demo-rf")
            {
                try { db.PreviewImport(path); throw new Exception("未拒绝 TP/RF 冲突"); }
                catch(InvalidDataException e) when(e.Message.Contains("冲突")) { Console.WriteLine("TP 与 RF 共库冲突，保留 TP"); }
                var single=ProductLibrary.Open(FilePath("样本-"+name));
                single=single.Commit(single.PreviewBind(project,device,single.Entries.Single()),true,project);
                Check(single.Binding(project,device)?.Key.Application=="M-00FA_A-ABCE-79-BB60");
                continue;
            }
            var change=db.PreviewImport(path);
            Check(change.Changes==(name!="knx-demo-diy-tp"));
            db=db.Commit(change,true);
            var product=db.Entries.Single(e=>e.Digest==sample.Digest);
            db=db.Commit(db.PreviewBind(project,device,product),true,project);
            db=ProductLibrary.Open(mixed);
            Check(db.Binding(project,device)?.Key==product.Key);
        }
        Check(db.Entries.Length==6 && db.Pins.Length==7);
        Console.WriteLine("公开产品 9/9 摘要及预期结果一致，混合库 6 版本、7 固定引用");
        var input=await Prepare(test2,"15CFD093017C8F258D78674B0F964195E96485B3DAAB555587B238BDB49ED8C5");
        var verify=new ProjectSession();
        Check(await verify.LoadAsync(input));
        VerifyPublicSample(verify.Current);
        VerifyTest2(input);
    }
}
