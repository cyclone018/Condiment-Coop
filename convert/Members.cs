// convert --members <interop> <core> <type metadata name> [filter]: a wrapper type's members (development aid)
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

static class Members {
    public static void Print(string interop, string core, string type, string[] filter) {
        var refs = Directory.GetFiles(interop, "*.dll").Concat(Directory.GetFiles(core, "*.dll"))
            .Concat(Directory.GetFiles(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "*.dll"))
            .Where(f => { try { System.Reflection.AssemblyName.GetAssemblyName(f); return true; } catch { return false; } })
            .GroupBy(Path.GetFileName).Select(g => MetadataReference.CreateFromFile(g.First()));
        var comp = CSharpCompilation.Create("m", null, refs);
        var t = comp.GetTypeByMetadataName(type);
        if (t == null) { Console.WriteLine("no " + type); return; }
        Console.WriteLine($"{t} : {t.BaseType}  [{string.Join(", ", t.AllInterfaces)}]");
        foreach (var m in t.GetMembers().Where(m => filter.Length == 0 || filter.Any(f => m.Name.Contains(f))))
            Console.WriteLine($"  {m.Kind} {m.DeclaredAccessibility} {(m.IsStatic ? "static " : "")}{m}");
    }
}
