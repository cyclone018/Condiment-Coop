// Pass 1: game namespaces. The Quest's wrappers put most game code under "Il2Cpp" + its namespace
// (Footlong.Content -> Il2CppFootlong.Content), but not System.* or Unity's own (UnityEngine, Unity.*).
// Which roots are prefixed is read from the wrappers, not hard-coded.
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

static class Namespaces {
    // Roots that mean regular .NET libraries in the mod's code (the BCL, the Newtonsoft.Json it ships): the
    // wrappers have IL2CPP copies of these too, which the mod never means.
    static readonly HashSet<string> Managed = new() { "System", "Microsoft", "Mono", "MS", "Internal", "Interop", "JetBrains", "Newtonsoft" };

    public static HashSet<string> PrefixedRoots(string interopDir) {
        var count = new Dictionary<string, int>();
        foreach (var f in Directory.GetFiles(interopDir, "*.dll")) {
            using var pe = new PEReader(File.OpenRead(f));
            if (!pe.HasMetadata) continue;
            var md = pe.GetMetadataReader();
            foreach (var h in md.TypeDefinitions) {
                var ns = md.GetString(md.GetTypeDefinition(h).Namespace);
                if (ns.Length == 0) continue;
                var r = ns.Split('.')[0];
                count[r] = count.GetValueOrDefault(r) + 1;
            }
        }
        // root R is prefixed when Il2CppR has more types than R itself (a few stray unprefixed types exist)
        return count.Keys.Where(k => k.StartsWith("Il2Cpp") && k.Length > 6)
            .Select(k => k.Substring(6))
            .Where(r => !Managed.Contains(r) && !r.StartsWith("Unity") && count[("Il2Cpp" + r)] > count.GetValueOrDefault(r))
            .ToHashSet();
    }

    // Game types in the global namespace: the wrappers put them in namespace "Il2Cpp".
    public static HashSet<string> GlobalTypes(string interopDir) {
        var set = new HashSet<string>();
        foreach (var f in Directory.GetFiles(interopDir, "*.dll")) {
            using var pe = new PEReader(File.OpenRead(f));
            if (!pe.HasMetadata) continue;
            var md = pe.GetMetadataReader();
            foreach (var h in md.TypeDefinitions) {
                var t = md.GetTypeDefinition(h);
                if (t.GetDeclaringType().IsNil && md.GetString(t.Namespace) == "Il2Cpp") set.Add(md.GetString(t.Name).Split('`')[0]);
            }
        }
        return set;
    }

    /// Adds "using Il2Cpp;" (global game types) after the last using of the file.
    public static CompilationUnitSyntax AddGlobalUsing(CompilationUnitSyntax cu) {
        if (cu.Usings.Any(u => u.Name?.ToString() == "Il2Cpp")) return cu;
        return cu.AddUsings(SyntaxFactory.UsingDirective(SyntaxFactory.IdentifierName("Il2Cpp"))
            .WithUsingKeyword(SyntaxFactory.Token(SyntaxKind.UsingKeyword).WithTrailingTrivia(SyntaxFactory.Space))
            .WithTrailingTrivia(SyntaxFactory.ElasticCarriageReturnLineFeed));
    }

    public sealed class Rewriter(HashSet<string> roots, HashSet<string> globals) : CSharpSyntaxRewriter {
        // the leftmost identifier of a dotted name, if it names a prefixed root
        SyntaxNode Fix(SyntaxNode n) {
            var left = n;
            while (true) {
                if (left is QualifiedNameSyntax q) left = q.Left;
                else if (left is MemberAccessExpressionSyntax m) left = m.Expression;
                else if (left is AliasQualifiedNameSyntax a) left = a.Name;
                else break;
            }
            if (left is IdentifierNameSyntax id && roots.Contains(id.Identifier.ValueText) && IsNamespaceUse(id))
                return n.ReplaceNode(id, id.WithIdentifier(SyntaxFactory.Identifier(id.Identifier.LeadingTrivia,
                    "Il2Cpp" + id.Identifier.ValueText, id.Identifier.TrailingTrivia)));
            return n;
        }
        // dotted (Footlong.X), or the whole name in a using directive
        static bool IsNamespaceUse(IdentifierNameSyntax id) =>
            id.Parent is QualifiedNameSyntax or MemberAccessExpressionSyntax or AliasQualifiedNameSyntax or UsingDirectiveSyntax;

        public override SyntaxNode VisitUsingDirective(UsingDirectiveSyntax node) {
            var n = (UsingDirectiveSyntax)base.VisitUsingDirective(node);
            if (n.Name == null) return n;
            n = n.WithName((NameSyntax)Fix(n.Name));
            // using A = WorkOrderManager.X;  aliases don't see "using Il2Cpp;", so qualify global game types
            if (n.Alias != null) {
                NameSyntax left = n.Name;
                while (left is QualifiedNameSyntax q) left = q.Left;
                if (left is IdentifierNameSyntax id && globals.Contains(id.Identifier.ValueText))
                    n = n.WithName(n.Name.ReplaceNode(id, SyntaxFactory.QualifiedName(SyntaxFactory.IdentifierName("Il2Cpp"), id)));
            }
            return n;
        }
        public override SyntaxNode VisitQualifiedName(QualifiedNameSyntax node) {
            if (node.Parent is QualifiedNameSyntax || node.Parent is UsingDirectiveSyntax) return base.VisitQualifiedName(node);
            return Fix(base.VisitQualifiedName(node));
        }
        public override SyntaxNode VisitMemberAccessExpression(MemberAccessExpressionSyntax node) {
            if (node.Parent is MemberAccessExpressionSyntax p && p.Expression == node) return base.VisitMemberAccessExpression(node);
            return Fix(base.VisitMemberAccessExpression(node));
        }
        // Game types looked up by name: GetType("Footlong.AI.X") / TypeByName("Footlong.AI.X") -> "Il2CppFootlong.AI.X".
        public override SyntaxNode VisitLiteralExpression(LiteralExpressionSyntax node) {
            if (!node.IsKind(SyntaxKind.StringLiteralExpression)) return node;
            var text = node.Token.ValueText;
            int dot = text.IndexOf('.');
            if (dot <= 0 || text.Contains(' ') || !roots.Contains(text.Substring(0, dot))) return node;
            if (node.Parent is not ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax call } }) return node;
            var method = call.Expression switch { MemberAccessExpressionSyntax m => m.Name.Identifier.ValueText, IdentifierNameSyntax i => i.Identifier.ValueText, _ => "" };
            if (method is not ("GetType" or "TypeByName")) return node;
            return SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal("Il2Cpp" + text)).WithTriviaFrom(node);
        }
        // global::Audio -> global::Il2Cpp.Audio ; global::Footlong.X -> global::Il2CppFootlong.X
        public override SyntaxNode VisitAliasQualifiedName(AliasQualifiedNameSyntax node) {
            var n = (AliasQualifiedNameSyntax)base.VisitAliasQualifiedName(node);
            if (n.Alias.Identifier.ValueText != "global") return n;
            var name = n.Name.Identifier.ValueText;
            if (roots.Contains(name)) return n.WithName(n.Name.WithIdentifier(SyntaxFactory.Identifier("Il2Cpp" + name)));
            if (globals.Contains(name))
                return SyntaxFactory.QualifiedName(n.WithName(SyntaxFactory.IdentifierName("Il2Cpp")), n.Name).WithTriviaFrom(n);
            return n;
        }
    }
}
