using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

// 两轮复用同一份最小样本。所有备份修改只作用于测试临时目录。
internal static class RevisionFixture
{
    public static void Unlinked(string path) => Fixture.ImportFile(path,
        s => s.Replace("Links=\"GA-1 GA-2\"","").Replace("Links=\"GA-1\"",""));

    public static void Package(string path, int version=9, string mapping="MediumTypes=\"MT-0\"",
        string reference="", string child="", string write="Enabled")
    {
        var body=Fixture.Xml($"""
        <ManufacturerData><Manufacturer RefId="M-1" Name="合成厂家">
          <Hardware><Hardware Id="H" VersionNumber="2"><Products><Product Id="P" Text="面板" OrderNumber="T1"/></Products>
          <Hardware2Programs><Hardware2Program Id="HPA{version}" {mapping}>
          <ApplicationProgramRef RefId="A{version}" {reference}/>{child}</Hardware2Program></Hardware2Programs></Hardware></Hardware>
          <ApplicationPrograms><ApplicationProgram Id="A{version}" Name="应用" ApplicationVersion="{version}">
          <Static><ParameterTypes><ParameterType Id="T"><TypeNumber minInclusive="1" maxInclusive="8"/></ParameterType></ParameterTypes>
          <Parameters><Parameter Id="K" ParameterType="T"/></Parameters>
          <ComObjectTable><ComObject Id="D" Number="1" ObjectSize="1 Bit" DatapointType="DPST-1-1"
            WriteFlag="{write}" ReadFlag="Enabled" TransmitFlag="Enabled" UpdateFlag="Enabled"
            CommunicationFlag="Enabled" ReadOnInitFlag="Enabled"/></ComObjectTable>
          <ComObjectRefs><ComObjectRef Id="O-1" RefId="D"/></ComObjectRefs></Static><Dynamic/>
          </ApplicationProgram></ApplicationPrograms>
        </Manufacturer></ManufacturerData>
        """);
        Fixture.Zip(path,("M-1/Hardware.xml",body));
    }

    public static void Change(string original,string target,Action<JsonNode> mutate,int version=2)
    {
        var file=JsonNode.Parse(File.ReadAllBytes(original))!;
        var data=file["Data"]!;
        mutate(data);
        file["Version"]=version;
        file["Digest"]=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data.ToJsonString())));
        File.WriteAllText(target,file.ToJsonString());
    }

    public static void Attribute(JsonNode data,string id,string from,string to)
    {
        var field=data["Programs"]![0]!["Fields"]!.AsArray().Single(x=>x!["Id"]!.ToString()==id)!;
        var old=field["Attributes"]!.ToString();
        if(!old.Contains(from)) throw new Exception("未命中测试属性 "+from);
        field["Attributes"]=old.Replace(from,to);
    }
}
