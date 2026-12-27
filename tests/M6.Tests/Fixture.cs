using System.IO.Compression;
using System.Text;

internal static class Fixture
{
    public static string Xml(string body, string schema = "20") =>
        $"<KNX xmlns=\"http://knx.org/xml/project/{schema}\">{body}</KNX>";

    public static void Zip(string path, params (string Name, string Content)[] entries)
    {
        using var output = File.Create(path);
        using var zip = new ZipArchive(output, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            using var entry = zip.CreateEntry(name).Open();
            entry.Write(Encoding.UTF8.GetBytes(content));
        }
    }

    public static void Project(string path, string name, string dpt = "DPST-1-1", string style = "ThreeLevel",
        bool device = true, bool groups = true, string extra = "", string links = "GA-1 GA-2", string second = "")
    {
        string id = name == "乙" ? "P-0002" : "P-0001";
        string prefix = id + "-0_";
        string topology = !device ? "" : $"""
            <Topology><Area Address="1"><Line Address="1">
              <DeviceInstance Id="{prefix}DI-1" Name="{name}面板" Address="1" ProductRefId="M-0001_P" Hardware2ProgramRefId="M-0001_HP">
                <ComObjectInstanceRefs>
                  <ComObjectInstanceRef RefId="O-1_R-1" Links="{links}"/>
                  {second}
                </ComObjectInstanceRefs>
              </DeviceInstance>
            </Line></Area></Topology>
            """;
        string addresses = !groups ? "" : $"""
            <GroupAddresses><GroupRanges><GroupRange Name="楼层">
              <GroupAddress Id="{prefix}GA-1" Address="2563" Name="{name}灯" DatapointType="{dpt}"/>
              <GroupAddress Id="{prefix}GA-2" Address="2564" Name=""/>
              {extra}
            </GroupRange></GroupRanges></GroupAddresses>
            """;
        Zip(path, (id + "/project.xml", Xml($"<Project Id=\"{id}\"><ProjectInformation Name=\"{name}\" GroupAddressStyle=\"{style}\"/></Project>")),
            (id + "/0.xml", Xml($"<Project Id=\"{id}\"><Installations><Installation>{topology}{addresses}</Installation></Installations></Project>")));
    }

    public static void Product(string path, string type = "DPST-1-1", string size = "1 Bit")
    {
        string Wrap(string body) => Xml($"<ManufacturerData><Manufacturer RefId=\"M-0001\">{body}</Manufacturer></ManufacturerData>", "11");
        Zip(path, ("M-0001/Hardware.xml", Wrap("""
            <Hardware><Hardware Id="M-0001_H" VersionNumber="3">
              <Products><Product Id="M-0001_P" Text="合成开关" OrderNumber="T1"/></Products>
              <Hardware2Programs><Hardware2Program Id="M-0001_HP">
              <ApplicationProgramRef RefId="M-0001_A"/></Hardware2Program></Hardware2Programs>
            </Hardware></Hardware>
            """)), ("M-0001/M-0001_A.xml", Wrap($"""
            <ApplicationPrograms><ApplicationProgram Id="M-0001_A" ApplicationVersion="7"><Static>
              <ComObjectTable><ComObject Id="M-0001_A_O-1" Number="1" Text="开关对象" ObjectSize="{size}" DatapointType="{type}"/></ComObjectTable>
              <ComObjectRefs><ComObjectRef Id="M-0001_A_O-1_R-1" RefId="M-0001_A_O-1"/></ComObjectRefs>
            </Static></ApplicationProgram></ApplicationPrograms>
            """)));
    }
}
