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
        if (args is ["--m13-child",var home,var point]) { Dir.Delete(true); await CrashChild(home,point); return; }
        try
        {
            Fixture.Project(A, "甲");
            Fixture.Project(B, "乙", "DPST-5-1");
            Fixture.Product(Product);
            if (args is ["--m13-sample",var output]) { ProgrammingSample(output); return; }
            if (args is ["--m13-compare",var seed]) { await ProgrammingBoundaries(seed); return; }
            if (args is ["--m13-commit"]) { await CommitCases(); return; }
            if (args is ["--m13-commit-compare",var same]) { await CommitCases(same); return; }
            if (args is ["--m13-commit-system"]) { await CommitCases(systemWait:true); return; }
            if (args is ["--m13-complete"]) { await CompletionCases(); return; }
            if (args is ["--m13-complete-compare",var fixture]) { await CompletionCases(fixture); return; }
            if (args is ["--m13-system"]) { await CompletionCases(system:true); return; }
            if (args is ["--m13-f03"]) { await ArchiveCases(); return; }
            if (args is ["--m13-f03-compare",var source]) { await ArchiveCases(source); return; }
            if (args is ["--m13-p0"]) { await ProgrammingBoundaries(); return; }
            if (args is ["--m13"]) { await ProgrammingCases(); return; }
            if (args is ["--m12-wire"]) { InspectionCases(); SerialTrialCases(); return; }
            if (args is ["--m12-f02"]) { await ConflictCases(); await BoundaryCases(); return; }
            if (args is ["--m12-a"]) { await ManagementCases(); return; }
            if (args is ["--m12-f01"]) { await ExpiryCases(); return; }
            if (args is ["--m12-expiry"]) { await RecheckExpiry(); return; }
            if (args is ["--m12"]) { await DiagnosticCases(); return; }
            if (args is ["--m11-format"]) { FormatCases(); return; }
            if (args is ["--m11"]) { await ParameterCases(); return; }
            if (args is ["--m10-sample", var sample]) { ProductSample(sample); return; }
            if (args is ["--m10-retired"]) { RetirementCases(); return; }
            if (args is ["--m10-history"]) { OriginHistory(); return; }
            if (args is ["--m10-revision"]) { ProductRevision(); return; }
            if (args is ["--m10"]) { await ProductCases(); return; }
            if (args is ["--m9-flags"]) { await ReferenceProbes(); return; }
            if (args is ["--m9-third"]) { await ReferenceCases(); return; }
            if (args is ["--m9-probes"]) { ImportProbes(); return; }
            if (args is ["--m9-revision"]) { await ImportRevision(); return; }
            if (args is ["--m9"]) { await ImportCases(); return; }
            if (args is ["--m9-sample", var input]) { VerifyTest2(input); return; }
            if (args is ["--m10-public", var directory]) { await VerifyCatalogSamples(directory); return; }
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
            await ImportCases();
            await ImportRevision();
            await ReferenceCases();
            await ProductCases();
            ProductRevision();
            OriginHistory();
            RetirementCases();
            await ParameterCases();
            FormatCases();
            await DiagnosticCases();
            await ExpiryCases();
            await ManagementCases();
            await ConflictCases();
            await BoundaryCases();
            InspectionCases();
            SerialTrialCases();
            await ProgrammingCases();
            await ProgrammingBoundaries();
            await ArchiveCases();
            await CompletionCases();
            await CommitCases();
            if (OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true" &&
                Environment.GetEnvironmentVariable("GITHUB_REPOSITORY")=="pe-ter-hu/KNX-Simulator" &&
                Environment.GetEnvironmentVariable("GITHUB_REF") is "refs/heads/feature/m10-product-database" or "refs/heads/feature/m11-parameters-objects" or
                    "refs/heads/feature/m12-device-diagnostics-addressing" or "refs/heads/feature/m13-device-programming")
                await VerifyCatalogSamples(null);
        }
        finally { Dir.Delete(true); }
    }

    private static void VerifyTest2(string input)
    {
        var editor = new ProjectSession().Editor;
        var draft = editor.PreviewImport(input);
        Check(draft.Source.Digest == "15CFD093017C8F258D78674B0F964195E96485B3DAAB555587B238BDB49ED8C5");
        Console.WriteLine(draft.Description);
        var fileName = FilePath("公开.knxwork");
        editor.ApplyImport(draft, fileName, true);
        editor.Open(fileName);
        var data = editor.Current!.Data;
        var p = editor.Current!;
        Check(data.Nodes.Length == 18 && data.Nodes.Count(n => n.Kind == Kind.建筑) == 1 &&
            data.Nodes.Count(n => n.Kind == Kind.区域) == 2 && data.Nodes.Count(n => n.Kind == Kind.线路) == 3);
        Check(p.Address(data.Nodes.Single(n => n.Kind == Kind.设备)) == 4353);
        var groups = data.Nodes.Where(n => n.Kind == Kind.组地址).OrderBy(p.Address).ToArray();
        Check(groups.Select(n => (int)p.Address(n)).SequenceEqual([2048,2049,2050,2051,2052,2053,4102]));
        Check(groups.Select(n => n.Dpt).SequenceEqual(["1.008","","1.008","1.008","","","1.001"]));
        Check(data.Links.Single() is {InstanceId:"O-4_R-1417", Version:"20", Type:"1.001", Bits:1} edge && edge.Group == groups[6].Id);
        string[] refs = ["O-4_R-1417","O-40_R-1433","O-41_R-1434","O-70_R-1505","O-71_R-1506","O-100_R-1577","O-101_R-1578"];
        for (int i=1; i<refs.Length; i++) Check(draft.Description.Contains(refs[i]+" → GA-"+(i+1)+" 缺失或超出"));
        Check(data.Nodes.SequenceEqual(draft.Source.Candidate.Nodes) && data.Links.SequenceEqual(draft.Source.Candidate.Links));
        VerifyImportXml(input, p, File.ReadAllText(fileName + ".import.txt"));
    }
}
