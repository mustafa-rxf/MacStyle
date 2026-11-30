// Windows.winmd'den seçili WinRT arayüzlerinin ABI (vtable) C++ tanımlarını üretir.
using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;

var winmd = args[0];
var wanted = args.Skip(1).ToArray();
using var fs = File.OpenRead(winmd);
using var pe = new PEReader(fs);
var md = pe.GetMetadataReader();

var types = new Dictionary<string, TypeDefinitionHandle>();
foreach (var h in md.TypeDefinitions)
{
    var t = md.GetTypeDefinition(h);
    types[md.GetString(t.Namespace) + "." + md.GetString(t.Name)] = h;
}

var provider = new Provider(md, types);
var sb = new StringBuilder();
sb.AppendLine("// Windows.winmd'den otomatik üretildi (native/gen). Elle değiştirmeyin.");
sb.AppendLine("#pragma once");
sb.AppendLine("#include <inspectable.h>");
sb.AppendLine("#include <winstring.h>");
sb.AppendLine("namespace xabi {");
sb.AppendLine("struct Size { FLOAT Width, Height; };");
sb.AppendLine("struct Point { FLOAT X, Y; };");
sb.AppendLine("struct Rect { FLOAT X, Y, Width, Height; };");
sb.AppendLine("struct FontWeight { UINT16 Weight; };");
sb.AppendLine("struct Thickness { DOUBLE Left, Top, Right, Bottom; };");
sb.AppendLine("struct Color { BYTE A, R, G, B; };");
foreach (var name in wanted)
{
    if (!types.TryGetValue(name, out var th)) { Console.Error.WriteLine("YOK: " + name); continue; }
    var t = md.GetTypeDefinition(th);
    string guid = GuidOf(md, t);
    string simple = md.GetString(t.Name);
    sb.AppendLine();
    sb.AppendLine($"// {name}");
    var g = Guid.Parse(guid).ToByteArray();
    uint d1 = BitConverter.ToUInt32(g, 0); ushort d2 = BitConverter.ToUInt16(g, 4), d3 = BitConverter.ToUInt16(g, 6);
    string bytes = string.Join(", ", g.Skip(8).Select(b => $"0x{b:X2}"));
    sb.AppendLine($"struct {simple} : public IInspectable {{");
    sb.AppendLine($"    static constexpr GUID iid = {{0x{d1:X8}, 0x{d2:X4}, 0x{d3:X4}, {{{bytes}}}}}; // {guid}");
    var seen = new Dictionary<string, int>();
    foreach (var mh in t.GetMethods())
    {
        var m = md.GetMethodDefinition(mh);
        string mname = md.GetString(m.Name);
        var sig = m.DecodeSignature(provider, null);
        var pnames = m.GetParameters().Select(p => md.GetParameter(p)).Where(p => p.SequenceNumber > 0)
            .OrderBy(p => p.SequenceNumber).Select(p => (Name: md.GetString(p.Name), Out: (p.Attributes & System.Reflection.ParameterAttributes.Out) != 0)).ToList();
        var ps = new List<string>();
        for (int i = 0; i < sig.ParameterTypes.Length; i++)
        {
            var ty = sig.ParameterTypes[i];
            string pn = i < pnames.Count ? pnames[i].Name : "p" + i;
            ps.AddRange(Expand(ty, pn, byRef: ty.EndsWith("&")));
        }
        if (sig.ReturnType != "void") ps.AddRange(Expand(sig.ReturnType, "result", byRef: true));
        // aynı ad: _2, _3 (sadece C++ derlensin diye; vtable sırası değişmez)
        seen[mname] = seen.GetValueOrDefault(mname) + 1;
        string uname = seen[mname] > 1 ? mname + "_" + seen[mname] : mname;
        sb.AppendLine($"    virtual HRESULT STDMETHODCALLTYPE {uname}({string.Join(", ", ps)}) = 0;");
    }
    sb.AppendLine("};");
}
sb.AppendLine("} // namespace xabi");
Console.Write(sb.ToString());

static IEnumerable<string> Expand(string ty, string name, bool byRef)
{
    ty = ty.TrimEnd('&');
    if (ty.EndsWith("[]"))
    {
        string el = ty[..^2];
        if (byRef) return new[] { $"UINT32* {name}Length", $"{el}** {name}" };
        return new[] { $"UINT32 {name}Length", $"{el}* {name}" };
    }
    return new[] { byRef ? $"{ty}* {name}" : $"{ty} {name}" };
}

static string GuidOf(MetadataReader md, TypeDefinition t)
{
    foreach (var ah in t.GetCustomAttributes())
    {
        var a = md.GetCustomAttribute(ah);
        if (a.Constructor.Kind != HandleKind.MemberReference) continue;
        var mr = md.GetMemberReference((MemberReferenceHandle)a.Constructor);
        if (mr.Parent.Kind != HandleKind.TypeReference) continue;
        var tr = md.GetTypeReference((TypeReferenceHandle)mr.Parent);
        if (md.GetString(tr.Name) != "GuidAttribute") continue;
        var r = md.GetBlobReader(a.Value);
        r.ReadUInt16();
        uint d1 = r.ReadUInt32(); ushort d2 = r.ReadUInt16(), d3 = r.ReadUInt16();
        var b = new byte[8];
        for (int i = 0; i < 8; i++) b[i] = r.ReadByte();
        return $"{d1:X8}-{d2:X4}-{d3:X4}-{b[0]:X2}{b[1]:X2}-{b[2]:X2}{b[3]:X2}{b[4]:X2}{b[5]:X2}{b[6]:X2}{b[7]:X2}";
    }
    return "00000000-0000-0000-0000-000000000000";
}

sealed class Provider : ISignatureTypeProvider<string, object>
{
    readonly MetadataReader md; readonly Dictionary<string, TypeDefinitionHandle> types;
    static readonly HashSet<string> Known = new() { "Windows.Foundation.Size", "Windows.Foundation.Point", "Windows.Foundation.Rect",
        "Windows.UI.Text.FontWeight", "Windows.UI.Xaml.Thickness", "Windows.UI.Color" };
    public Provider(MetadataReader m, Dictionary<string, TypeDefinitionHandle> t) { md = m; types = t; }
    public string GetPrimitiveType(PrimitiveTypeCode c) => c switch
    {
        PrimitiveTypeCode.Boolean => "boolean", PrimitiveTypeCode.Char => "WCHAR", PrimitiveTypeCode.Byte => "BYTE",
        PrimitiveTypeCode.SByte => "INT8", PrimitiveTypeCode.Int16 => "INT16", PrimitiveTypeCode.UInt16 => "UINT16",
        PrimitiveTypeCode.Int32 => "INT32", PrimitiveTypeCode.UInt32 => "UINT32", PrimitiveTypeCode.Int64 => "INT64",
        PrimitiveTypeCode.UInt64 => "UINT64", PrimitiveTypeCode.Single => "FLOAT", PrimitiveTypeCode.Double => "DOUBLE",
        PrimitiveTypeCode.String => "HSTRING", PrimitiveTypeCode.Object => "IInspectable*", PrimitiveTypeCode.Void => "void",
        PrimitiveTypeCode.IntPtr => "INT_PTR", _ => "void*",
    };
    string Classify(string full)
    {
        if (full == "System.Guid") return "GUID";
        if (Known.Contains(full)) return full[(full.LastIndexOf('.') + 1)..];
        if (types.TryGetValue(full, out var h))
        {
            var t = md.GetTypeDefinition(h);
            string bt = BaseName(t);
            if (bt == "System.Enum") return "INT32";
            if (bt == "System.ValueType") return "void* /*" + full + "*/"; // çağrılmayan yöntemlerde yuva sayısı yeter
            if (bt == "System.MulticastDelegate") return "IUnknown*";
        }
        return "IInspectable*";
    }
    string BaseName(TypeDefinition t)
    {
        if (t.BaseType.IsNil) return "";
        if (t.BaseType.Kind == HandleKind.TypeReference) { var r = md.GetTypeReference((TypeReferenceHandle)t.BaseType); return md.GetString(r.Namespace) + "." + md.GetString(r.Name); }
        if (t.BaseType.Kind == HandleKind.TypeDefinition) { var d = md.GetTypeDefinition((TypeDefinitionHandle)t.BaseType); return md.GetString(d.Namespace) + "." + md.GetString(d.Name); }
        return "";
    }
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k) { var t = r.GetTypeDefinition(h); return Classify(r.GetString(t.Namespace) + "." + r.GetString(t.Name)); }
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k) { var t = r.GetTypeReference(h); return Classify(r.GetString(t.Namespace) + "." + r.GetString(t.Name)); }
    public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte k) => "IInspectable*";
    public string GetSZArrayType(string e) => e + "[]";
    public string GetArrayType(string e, ArrayShape s) => e + "[]";
    public string GetByReferenceType(string e) => e + "&";
    public string GetPointerType(string e) => e + "*";
    public string GetGenericInstantiation(string g, ImmutableArray<string> a) => "IInspectable*";
    public string GetGenericMethodParameter(object c, int i) => "IInspectable*";
    public string GetGenericTypeParameter(object c, int i) => "IInspectable*";
    public string GetModifiedType(string m, string u, bool r) => u;
    public string GetPinnedType(string e) => e;
    public string GetFunctionPointerType(MethodSignature<string> s) => "void*";
}
