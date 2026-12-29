// Dev-time tool: reads WinRT metadata (.winmd) and prints interface IDs and vtable slots,
// or generates src/winui/abi.blood from tools/bindings.txt. Run: dotnet run tools/winmd.cs -- dump TYPE...
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;

var nuget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
const string sdk = "2.7.2";
string[] files =
[
    $@"{nuget}\microsoft.windowsappsdk.winui\{sdk}\metadata\Microsoft.UI.Xaml.winmd",
    $@"{nuget}\microsoft.windowsappsdk.interactiveexperiences\{sdk}\metadata\10.0.18362.0\Microsoft.UI.winmd",
    @"C:\Program Files (x86)\Windows Kits\10\UnionMetadata\10.0.26100.0\Windows.winmd",
];
var types = new Dictionary<string, (MetadataReader R, TypeDefinition T)>();
var keep = new List<PEReader>();
foreach (var f in files)
{
    var pe = new PEReader(File.OpenRead(f)); keep.Add(pe);
    var r = pe.GetMetadataReader();
    foreach (var h in r.TypeDefinitions)
    {
        var t = r.GetTypeDefinition(h);
        types.TryAdd(r.GetString(t.Namespace) + "." + r.GetString(t.Name), (r, t));
    }
}

string AttrName(MetadataReader r, CustomAttribute a)
{
    var parent = a.Constructor.Kind == HandleKind.MemberReference
        ? r.GetMemberReference((MemberReferenceHandle)a.Constructor).Parent
        : (EntityHandle)r.GetMethodDefinition((MethodDefinitionHandle)a.Constructor).GetDeclaringType();
    return parent.Kind == HandleKind.TypeReference ? r.GetString(r.GetTypeReference((TypeReferenceHandle)parent).Name)
        : r.GetString(r.GetTypeDefinition((TypeDefinitionHandle)parent).Name);
}
Guid IidOf(string name)
{
    var (r, t) = types[name];
    foreach (var h in t.GetCustomAttributes())
    {
        var a = r.GetCustomAttribute(h);
        if (AttrName(r, a) != "GuidAttribute") continue;
        var b = r.GetBlobReader(a.Value); b.ReadUInt16();
        return new Guid(b.ReadUInt32(), b.ReadUInt16(), b.ReadUInt16(), b.ReadByte(), b.ReadByte(), b.ReadByte(), b.ReadByte(), b.ReadByte(), b.ReadByte(), b.ReadByte(), b.ReadByte());
    }
    throw new Exception("no guid on " + name);
}
List<(string Name, bool Default)> Interfaces(string name)
{
    var (r, t) = types[name];
    var list = new List<(string, bool)>();
    foreach (var h in t.GetInterfaceImplementations())
    {
        var ii = r.GetInterfaceImplementation(h);
        var def = ii.GetCustomAttributes().Any(x => AttrName(r, r.GetCustomAttribute(x)) == "DefaultAttribute");
        list.Add((new Names().Entity(r, ii.Interface), def));
    }
    return list;
}
// Runtime type signature, used to derive the IID of a parameterized interface or delegate.
string Sig(string n)
{
    switch (n)
    {
        case "Object": return "cinterface(IInspectable)";
        case "String": return "string";
        case "Windows.Foundation.Point": return "struct(Windows.Foundation.Point;f4;f4)";
        case "Int32": return "i4"; case "UInt32": return "u4"; case "Boolean": return "b1"; case "Double": return "f8";
    }
    var lt = n.IndexOf('<');
    if (lt > 0)
    {
        var args = SplitArgs(n[(lt + 1)..^1]);
        return $"pinterface({{{IidOf(n[..lt])}}};{string.Join(";", args.Select(Sig))})";
    }
    var (r, t) = types[n];
    var b = r.GetTypeDefinition(MetadataTokens(r, n)).BaseType;
    var baseName = b.IsNil ? "" : new Names().Entity(r, b);
    if (t.Attributes.HasFlag(TypeAttributes.Interface)) return $"{{{IidOf(n)}}}";
    if (baseName == "System.MulticastDelegate") return $"delegate({{{IidOf(n)}}})";
    if (baseName == "System.Enum") return $"enum({n};i4)";
    return $"rc({n};{Sig(Interfaces(n).First(i => i.Default).Name)})";
}
TypeDefinitionHandle MetadataTokens(MetadataReader r, string n) =>
    r.TypeDefinitions.First(h => { var t = r.GetTypeDefinition(h); return r.GetString(t.Namespace) + "." + r.GetString(t.Name) == n; });
static List<string> SplitArgs(string s)
{
    var res = new List<string>(); int d = 0, st = 0;
    for (int i = 0; i < s.Length; i++)
    {
        if (s[i] == '<') d++; else if (s[i] == '>') d--;
        else if (s[i] == ',' && d == 0) { res.Add(s[st..i].Trim()); st = i + 1; }
    }
    res.Add(s[st..].Trim()); return res;
}
Guid Piid(string n)
{
    if (!n.Contains('<')) return IidOf(n);
    byte[] ns = [0x11, 0xf4, 0x7a, 0xd5, 0x7b, 0x73, 0x42, 0xc0, 0xab, 0xae, 0x87, 0x8b, 0x1e, 0x16, 0xad, 0xee];
    var h = SHA1.HashData([.. ns, .. Encoding.UTF8.GetBytes(Sig(n))])[..16];
    h[6] = (byte)((h[6] & 0x0f) | 0x50); h[8] = (byte)((h[8] & 0x3f) | 0x80);
    return new Guid(h, bigEndian: true);
}
IEnumerable<(int Slot, string Name, string Sig)> Methods(string name)
{
    var (r, t) = types[name.Split('<')[0]];
    var isIface = t.Attributes.HasFlag(TypeAttributes.Interface);
    var slot = isIface ? 6 : 3;
    foreach (var h in t.GetMethods())
    {
        var m = r.GetMethodDefinition(h); var n = r.GetString(m.Name);
        if (n == ".ctor") continue;
        var s = m.DecodeSignature(new Names(), null);
        var over = m.GetCustomAttributes().Select(r.GetCustomAttribute).Where(a => AttrName(r, a) == "OverloadAttribute")
            .Select(a => { var b = r.GetBlobReader(a.Value); b.ReadUInt16(); return b.ReadSerializedString(); }).FirstOrDefault();
        yield return (slot++, over ?? n, $"({string.Join(", ", s.ParameterTypes)}) -> {s.ReturnType}");
    }
}

if (args[0] == "dump")
{
    foreach (var n in args.Skip(1))
    {
        var bare = n.Split('<')[0];
        if (!types.TryGetValue(bare, out var e)) { Console.WriteLine($"?? {n}"); continue; }
        if (!e.T.BaseType.IsNil && new Names().Entity(e.R, e.T.BaseType) == "System.Enum")
        {
            Console.WriteLine("enum " + n);
            foreach (var h in e.T.GetFields())
            {
                var f = e.R.GetFieldDefinition(h);
                if (f.GetDefaultValue().IsNil) continue;
                var v = e.R.GetConstant(f.GetDefaultValue()).Value;
                Console.WriteLine($"  {e.R.GetString(f.Name)} = {e.R.GetBlobReader(v).ReadInt32()}");
            }
        }
        else if (e.T.Attributes.HasFlag(TypeAttributes.Interface) || Methods(n).Any(m => m.Name == "Invoke"))
        {
            Console.WriteLine($"{n} {Piid(n)}");
            foreach (var m in Methods(n)) Console.WriteLine($"  {m.Slot,3} {m.Name}{m.Sig}");
        }
        else
        {
            Console.WriteLine($"class {n} : {(e.T.BaseType.IsNil ? "" : new Names().Entity(e.R, e.T.BaseType))}");
            foreach (var i in Interfaces(n)) Console.WriteLine($"  {(i.Default ? "*" : " ")} {i.Name}");
        }
    }
}
else if (args[0] == "find")
{
    foreach (var k in types.Keys.Where(k => k.Contains(args[1], StringComparison.OrdinalIgnoreCase)).Order()) Console.WriteLine(k);
}

else if (args[0] == "gen")
{
    // bindings.txt lines: "Alias = Full.Type.Name : Member Member"; members are optional for delegates.
    static string Words(Guid g)
    {
        var b = g.ToByteArray();
        return $"credexp.com.Guid {{ lo: 0x{BitConverter.ToUInt64(b, 0):X16}, hi: 0x{BitConverter.ToUInt64(b, 8):X16} }}";
    }
    var o = new StringBuilder();
    o.Append("/// Generated by tools/winmd.cs from tools/bindings.txt and Windows App SDK " + sdk + " metadata. Do not edit.\n");
    o.Append("namespace credexp.abi\n");
    foreach (var raw in File.ReadLines(args[1]))
    {
        var line = raw.Trim();
        if (line.Length == 0 || line[0] == '#') continue;
        var eq = line.Split(" = ", 2);
        var parts = eq[1].Split(" : ", 2);
        var iid = Words(Piid(parts[0].Trim()));
        o.Append($"\npub const IID_{eq[0].Trim()}: credexp.com.Guid = {iid}\n");
        if (parts.Length == 1) continue;
        var methods = Methods(parts[0].Trim()).ToList();
        foreach (var m in parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var hit = methods.FirstOrDefault(x => x.Name == m);
            if (hit.Name is null) throw new Exception($"{parts[0]} has no {m}");
            o.Append($"/// `{hit.Name}{hit.Sig}`\n");
            o.Append($"pub const {eq[0].Trim()}_{m}: credexp.com.Method = credexp.com.Method {{ iid: IID_{eq[0].Trim()}, slot: {hit.Slot} }}\n");
        }
    }
    File.WriteAllText(args[2], o.ToString());
}

sealed class Names : ISignatureTypeProvider<string, object?>
{
    public string Entity(MetadataReader r, EntityHandle h) => h.Kind switch
    {
        HandleKind.TypeReference => GetTypeFromReference(r, (TypeReferenceHandle)h, 0),
        HandleKind.TypeDefinition => GetTypeFromDefinition(r, (TypeDefinitionHandle)h, 0),
        _ => r.GetTypeSpecification((TypeSpecificationHandle)h).DecodeSignature(this, null)
    };
    public string GetArrayType(string e, ArrayShape s) => e + "[]";
    public string GetByReferenceType(string e) => e + "&";
    public string GetFunctionPointerType(MethodSignature<string> s) => "fnptr";
    public string GetGenericInstantiation(string g, ImmutableArray<string> a) => $"{g}<{string.Join(", ", a)}>";
    public string GetGenericMethodParameter(object? c, int i) => "!!" + i;
    public string GetGenericTypeParameter(object? c, int i) => "!" + i;
    public string GetModifiedType(string m, string u, bool q) => u;
    public string GetPinnedType(string e) => e;
    public string GetPointerType(string e) => e + "*";
    public string GetPrimitiveType(PrimitiveTypeCode t) => t.ToString();
    public string GetSZArrayType(string e) => e + "[]";
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k) { var t = r.GetTypeDefinition(h); return r.GetString(t.Namespace) + "." + r.GetString(t.Name); }
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k) { var t = r.GetTypeReference(h); return r.GetString(t.Namespace) + "." + r.GetString(t.Name); }
    public string GetTypeFromSpecification(MetadataReader r, object? c, TypeSpecificationHandle h, byte k) => r.GetTypeSpecification(h).DecodeSignature(this, c);
}
