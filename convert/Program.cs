// Converts RETUBED-Coop's source (BepInEx 5, Mono, RETUBED's PC build of H3VR2) into source that builds for the
// Quest (BepInEx 6 IL2CPP on Condiment Standalone). Never edits upstream: reads <src>, writes <out>.
//   convert <upstream src dir> <out dir> <interop dir> <compat dir> <bepinex core dir> [extra ref dll...]
// Passes (Passes/):
//   0. Fixtures (syntax): RETUBED-Coop's PC-only test fixtures (*Trial*.cs) keep signatures, lose bodies
//   1. Namespaces (syntax): game namespaces that the IL2CPP wrappers prefix (Footlong -> Il2CppFootlong, TMPro ->
//      Il2CppTMPro ...), and global-namespace game types, which the wrappers put in namespace Il2Cpp
//   1a. Fields (semantic): reflection on game fields -> CoopFields (the wrappers make fields properties)
//   1b. Saves (semantic): JSON through CoopJson, the mod's save components through CoopSaves
//   2. Injected (semantic): the mod's MonoBehaviours become IL2CPP-injected classes
//   3. Async (semantic): Unity Awaitables through compat/CoopAsync
//   4. Overrides (semantic): override signatures and access as the wrappers have them
//   5. Edits: hand edits in coop_port/edits/*.txt, for what no pass can do (stripped Unity APIs, transpilers)
//   5b. Equality (semantic): game value-type boxes compared by value (comparers, ==)
//   6. Fix (compiler-driven): known .NET-vs-IL2CPP mismatches where the compiler reports them, until none are left
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

if (args[0] == "--members") { Members.Print(args[1], args[2], args[3], args.Skip(4).ToArray()); return; }
var (src, outDir, interop, compat, core) = (args[0], args[1], args[2], args[3], args[4]);
var roots = Namespaces.PrefixedRoots(interop);
var globals = Namespaces.GlobalTypes(interop);
Console.WriteLine($"prefixed namespace roots: {string.Join(", ", roots.OrderBy(r => r))}");

// Internet rooms (upstream's COOP_EPIC) when convert.sh found the Epic SDK and keys (epic_private, never committed).
var opts = new CSharpParseOptions(LanguageVersion.Latest,
    preprocessorSymbols: Environment.GetEnvironmentVariable("COOP_EPIC") == "1" ? new[] { "COOP_EPIC" } : Array.Empty<string>());
Console.WriteLine(opts.PreprocessorSymbolNames.Any() ? "  internet rooms: on (Epic)" : "  internet rooms: off (no Epic SDK or keys)");
var paths = Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal).ToList();
var original = paths.ToDictionary(p => p, File.ReadAllText);

// pass 1
var trees = paths.Select(p => {
    SyntaxNode root = CSharpSyntaxTree.ParseText(original[p], opts, p).GetRoot();
    if (Fixtures.Is(p)) root = new Fixtures.Rewriter().Visit(root);
    root = new Namespaces.Rewriter(roots, globals).Visit(root);
    root = Namespaces.AddGlobalUsing((Microsoft.CodeAnalysis.CSharp.Syntax.CompilationUnitSyntax)root);
    return CSharpSyntaxTree.ParseText(root.ToFullString(), opts, p);
}).ToList();

// pass 2 needs types: compile against the wrappers, BepInEx, the BCL and the compat layer
var refs = Directory.GetFiles(interop, "*.dll").Concat(Directory.GetFiles(core, "*.dll"))
    .Concat(Directory.GetFiles(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "*.dll"))
    .Concat(args.Skip(5))
    .Where(f => { try { System.Reflection.AssemblyName.GetAssemblyName(f); return true; } catch { return false; } })
    .GroupBy(f => Path.GetFileName(f)).Select(g => g.First())
    .Select(f => (MetadataReference)MetadataReference.CreateFromFile(f)).ToList();
var compatTrees = Directory.GetFiles(compat, "*.cs").Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), opts, f));
var copts = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true);
List<SyntaxTree> Semantic(List<SyntaxTree> ts, Func<SemanticModel, CSharpSyntaxRewriter> make) {
    var comp = CSharpCompilation.Create("probe", ts.Concat(compatTrees), refs, copts);
    return ts.Select(t => CSharpSyntaxTree.ParseText(new InterpolationColons().Visit(make(comp.GetSemanticModel(t)).Visit(t.GetRoot()))!.ToFullString(), opts, t.FilePath)).ToList();
}
trees = Semantic(trees, m => new Fields.Rewriter(m));
Console.WriteLine($"  fields: {Fields.Lookups} lookups, {Fields.Refs} refs, {Fields.Uses} ref uses, {Fields.Traverses} traverses, {Fields.Injected} patch parameters");
foreach (var sk in Fields.Skipped) Console.WriteLine("    left: " + sk);
trees = Semantic(trees, m => new Saves.Rewriter(m));
Console.WriteLine($"  saves: {Saves.Json} JSON calls, {Saves.Components} save components, {Saves.Lookups} lookups");
trees = Semantic(trees, m => new Injected.Rewriter(m));
trees = Semantic(trees, m => new Async.Rewriter(m));
trees = Semantic(trees, m => new Overrides.Rewriter(m));
trees = Edits.Apply(trees, Path.Combine(compat, "..", "edits"), src, opts);
trees = Semantic(trees, m => new Signatures.Rewriter(m));
trees = Semantic(trees, m => new Injected.Hider(m));
Console.WriteLine($"  injected: {Injected.Hidden} members hidden from IL2CPP");
Console.WriteLine($"  signatures: {Signatures.Fixed} game overloads named by their IL2CPP types, {Signatures.Ambiguous} ambiguous");
foreach (var note in Overrides.Notes.Distinct()) Console.WriteLine("  " + note);
Fix.LoadMembers(Path.Combine(compat, "..", "members.txt"));
trees = Semantic(trees, m => new Equality.Rewriter(m));
Console.WriteLine($"  equality: {Equality.Fixed} spots, {Equality.Lists} list lookups");
trees = Semantic(trees, m => new Downcasts.Rewriter(m));
Console.WriteLine($"  downcasts: {Downcasts.Fixed} through IL2CPP, {Downcasts.Rewriter.Collections} reflected collections as IL2CPP ones");
foreach (var left in Downcasts.Left.Distinct()) Console.WriteLine("    left: " + left);
Console.WriteLine($"  overloads: {Downcasts.Pinned} AccessTools.Method lookups pinned to the real overload");
foreach (var kv in Downcasts.StructCalls.OrderByDescending(k => k.Value)) Console.WriteLine($"    struct generic left: {kv.Key} x{kv.Value}");
trees = Semantic(trees, m => new Crypto.Rewriter(m));
Console.WriteLine($"  crypto: {Crypto.Fixed} references to managed implementations");
trees = Semantic(trees, m => new UnityMath.Rewriter(m));
Console.WriteLine($"  unity math: {UnityMath.Total} calls in plain C# (" + string.Join(", ", UnityMath.Counts.OrderByDescending(k => k.Value).Take(12).Select(k => $"{k.Key} {k.Value}")) + ")");
trees = Semantic(trees, m => new Keep.Rewriter(m));
Console.WriteLine($"  keep: {Keep.Total} assets made by the mod kept until it destroys them");
trees = Fix.Run(trees, ts => CSharpCompilation.Create("probe", ts.Concat(compatTrees), refs, copts), opts);
Console.WriteLine("  fixes: " + string.Join(", ", Fix.Applied.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value}")));
if (Fix.Missing.Count > 0) Console.WriteLine("  members not in members.txt: " + string.Join(", ", Fix.Missing));

if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
int changed = 0;
foreach (var t in trees) {
    var result = new InterpolationColons().Visit(t.GetRoot())!.ToFullString();
    var dst = Path.Combine(outDir, Path.GetRelativePath(src, t.FilePath));
    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
    File.WriteAllText(dst, result);
    if (result != original[t.FilePath]) changed++;
}
File.WriteAllText(Path.Combine(outDir, "CoopInterfaces.Generated.cs"), Injected.GeneratedFile());
File.WriteAllText(Path.Combine(outDir, "CoopRefDelegates.Generated.cs"), Fix.RefDelegateFile());
Console.WriteLine($"{trees.Count} files, {changed} changed, {Injected.Interfaces.Count} classes with game interfaces -> {outDir}");
