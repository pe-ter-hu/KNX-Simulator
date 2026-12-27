using Knx.Application;

internal static partial class Program
{
    // 可选，本地核验公开样本。只登记预期摘要、计数和少量互操作字段。
    private static void VerifyPublicSample(ProjectSnapshot snapshot)
    {
        var file = (snapshot.Project ?? snapshot.Catalog)!;
        Check(snapshot.Warnings.Length == 0 && file.Products.Count == 1 && file.Programs.Count == 1);
        var app = file.Programs.Values.Single();
        var product = file.Products.Values.Single();
        Check(app.Manufacturer == product.Manufacturer && app.References.Values.All(x => app.Definitions.ContainsKey(x.Base)));
        if (file.IsProject)
        {
            Check(file.Digest == "15CFD093017C8F258D78674B0F964195E96485B3DAAB555587B238BDB49ED8C5");
            Check(file.Creator == "ETS5" && file.ToolVersion == "5.7.1428.39779" && file.Schema.EndsWith("/20"));
            Check(file.Name == "Test2" && file.Style == "ThreeLevel" && file.Devices.Single() is { Address: 4353, Name: "" });
            Check(app.Version == "20" && product.Version == "1" && app.Definitions.Count == 130 && app.References.Count == 303);
            Check(snapshot.Objects.Length == 7 && snapshot.Objects.All(o => o.Complete && o.GroupIds.Length == 1 &&
                o.Application == app.Id && app.Definitions.ContainsKey(o.DefinitionId)));
            Check(snapshot.Objects.SelectMany(o => o.GroupIds).ToHashSet().SetEquals(file.Groups.Select(g => g.Id)));
            Check(file.Groups.Select(g => (int)g.Address).Order().SequenceEqual([2048, 2049, 2050, 2051, 2052, 2053, 4102]));
            foreach (var g in file.Groups)
                Check(snapshot.Index!.Candidates(g.Address) == (g.Address switch
                    { 4102 => "1.001", 2048 or 2050 or 2051 => "1.008", _ => "" }));
        }
        else
        {
            Check(file.Digest == "1227C078C9B77CD4E254ED4F3088C011FC02ACC69DE3B3809B3E051D068C410F");
            Check(file.Creator == "KNX MT" && file.ToolVersion == "5.1.255.16695" && file.Schema.EndsWith("/11"));
            Check(product.Version == "0" && app.Version == "121" && app.Definitions.Count == 4 && app.References.Count == 4);
            Check(snapshot.Index == null && file.Devices.IsEmpty && snapshot.Objects.IsEmpty);
        }
        Console.WriteLine("公开样本 SHA-256、来源、版本、数量及关联字段核对通过。");
    }
}
