using System.Runtime.CompilerServices;
using Knx.Application;
using Knx.Projects;

internal static partial class Program
{
    private static readonly DirectoryInfo Dir = Directory.CreateTempSubdirectory("M6-");
    private static readonly string A = FilePath("a.knxproj"), B = FilePath("b.knxproj"), Product = FilePath("p.knxprod");
    private static string FilePath(string filename) => Path.Combine(Dir.FullName, filename);
    private static void Check(bool ok, [CallerArgumentExpression(nameof(ok))] string reason = "")
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static async Task Main(string[] args)
    {
        try
        {
            Fixture.Project(A, "甲");
            Fixture.Project(B, "乙", "DPST-5-1");
            Fixture.Product(Product);
            if (args is ["--m8-probes"]) { EngineeringProbes(); return; }
            if (args is ["--m8"]) { await EngineeringCases(); EngineeringRevision(); return; }
            if (args is ["--soak"]) { await Online(true); return; }
            if (args is ["--review-probes"]) { await ReviewProbes(); return; }
            if (args is ["--sample" or "--verify-sample", var path])
            {
                var session = new ProjectSession();
                Check(await session.LoadAsync(path));
                var s = session.Current;
                if (args[0] == "--verify-sample")
                {
                    try { VerifyPublicSample(s); }
                    catch (InvalidOperationException e)
                    {
                        Console.Error.WriteLine($"公开样本核对失败，预期条件未满足。{e.Message}");
                        Environment.ExitCode = 1;
                        return;
                    }
                }
                var file = (s.Project ?? s.Catalog)!;
                Console.WriteLine($"{file.Creator} {file.ToolVersion} {file.Schema} SHA256 {file.Digest}");
                Console.WriteLine($"设备 {file.Devices.Length} 组址 {file.Groups.Length} 对象实例 {s.Objects.Length} 已解析 {s.Objects.Count(o => o.Complete)} 关联 {s.Objects.Sum(o => o.GroupIds.Length)}");
                Console.WriteLine($"产品 {file.Products.Count} 应用 {file.Programs.Count} 定义 {file.Programs.Values.Sum(x => x.Definitions.Count)} 引用 {file.Programs.Values.Sum(x => x.References.Count)} 提示 {s.Warnings.Length}");
                foreach (var g in file.Groups) Console.WriteLine($"{g.Display(file.Style)} {s.Index!.Candidates(g.Address)}");
                return;
            }
            await Cases();
            await SecondReview();
            await EngineeringCases();
            EngineeringRevision();
        }
        finally { Dir.Delete(true); }
    }
}
