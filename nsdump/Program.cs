// find <interop dir> <type name>...: where each type lives (namespace, assembly, kind)
using System.Reflection.Metadata; using System.Reflection.PortableExecutable;
var want = args.Skip(1).ToHashSet();
foreach (var f in Directory.GetFiles(args[0], "*.dll")) {
  using var pe = new PEReader(File.OpenRead(f)); if (!pe.HasMetadata) continue; var md = pe.GetMetadataReader();
  foreach (var h in md.TypeDefinitions) { var t = md.GetTypeDefinition(h); var n = md.GetString(t.Name);
    if (want.Contains(n)) Console.WriteLine($"{n}: ns '{md.GetString(t.Namespace)}' in {Path.GetFileName(f)} {(t.Attributes.HasFlag(System.Reflection.TypeAttributes.Interface) ? "interface" : "class")}{(t.GetDeclaringType().IsNil ? "" : " (nested)")}"); } }
