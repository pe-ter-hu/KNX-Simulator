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

    public static void ImportFile(string path, Func<string,string>? change = null)
    {
        string Wrap(string body) => (change ?? (s => s))(Xml(body).Replace("<KNX ", "<KNX CreatedBy=\"ETS5\" ToolVersion=\"5.7.1.0\" "));
        Zip(path, ("P-1/project.xml",Wrap("""
            <Project Id="P-1"><ProjectInformation Guid="4e7e1af4-bda1-419a-bc53-0ef362550985" Name="客厅🌱" GroupAddressStyle="ThreeLevel"/></Project>
            """)), ("P-1/0.xml", Wrap("""
            <Project Id="P-1"><Installations><Installation>
            <Locations><Space Id="B" Type="Building" Name="楼"><Space Id="F" Type="Floor" Name="层">
              <Space Id="R1" Type="Room" Name="厅"><DeviceInstanceRef RefId="DI-1"/></Space>
              <Space Id="R2" Type="Room" Name="厅"><Space Id="S" Type="Space" Name="窗边"><DeviceInstanceRef RefId="DI-2"/></Space></Space>
            </Space></Space></Locations>
            <Topology><Area Id="A" Address="1" Name="区"><Line Id="L" Address="1" Name="线">
              <DeviceInstance Id="P-1-0_DI-1" Name="面板" Address="1" ProductRefId="P" Hardware2ProgramRefId="HP">
                <ComObjectInstanceRefs><ComObjectInstanceRef RefId="O-1" Links="GA-1 GA-2"/></ComObjectInstanceRefs>
              </DeviceInstance>
              <DeviceInstance Id="P-1-0_DI-2" Name="面板" Address="2" ProductRefId="P" Hardware2ProgramRefId="HP">
                <ComObjectInstanceRefs><ComObjectInstanceRef RefId="O-1" Links="GA-1"/></ComObjectInstanceRefs>
              </DeviceInstance>
            </Line></Area></Topology>
            <GroupAddresses><GroupRanges><GroupRange Name="主" Id="GR1" RangeStart="2048" RangeEnd="4095">
            <GroupRange Name="中" Id="GR2" RangeStart="2560" RangeEnd="2815">
            <GroupAddress Id="P-1-0_GA-1" Address="2563" Name="导入灯" DatapointType="DPST-1-1"/>
            <GroupAddress Id="P-1-0_GA-2" Address="2564" Name="导入灯" DatapointType="DPST-1-1"/>
            </GroupRange></GroupRange></GroupRanges></GroupAddresses>
            </Installation></Installations></Project>
            """)), ("M-1/Hardware.xml",Wrap("""
            <ManufacturerData><Manufacturer RefId="M-1">
              <Hardware><Hardware Id="H" VersionNumber="2"><Products><Product Id="P" OrderNumber="开关"/></Products>
              <Hardware2Programs><Hardware2Program Id="HP"><ApplicationProgramRef RefId="APP"/></Hardware2Program></Hardware2Programs>
              </Hardware></Hardware>
              <ApplicationPrograms><ApplicationProgram Id="APP" ApplicationVersion="9"><Static>
              <ComObjectTable><ComObject Id="D" ObjectSize="1 Bit" DatapointType="DPST-1-1"/></ComObjectTable>
              <ComObjectRefs><ComObjectRef Id="APP_O-1" RefId="D"/></ComObjectRefs>
              </Static></ApplicationProgram></ApplicationPrograms>
            </Manufacturer></ManufacturerData>
            """)));
    }
}
