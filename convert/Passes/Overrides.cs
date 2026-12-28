// Pass 4 (semantic): overrides of game members.
//  - parameter types: the wrappers use Il2CppSystem types (IProgress<float>, CancellationToken ...) where the PC game
//    used .NET ones; an override with no base method takes the parameter types of the one game method of that name
//    and parameter count.
//  - access: an override must keep the wrapper's access (the wrappers make protected members public).
// Attributes the wrappers don't treat as attributes ([DefaultExecutionOrder]) are dropped.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

static class Overrides {
    public static readonly List<string> Notes = new();

    static SyntaxTokenList Access(SyntaxTokenList mods, Accessibility a) {
        var rest = mods.Where(m => !m.IsKind(SyntaxKind.PublicKeyword) && !m.IsKind(SyntaxKind.ProtectedKeyword) &&
                                   !m.IsKind(SyntaxKind.InternalKeyword) && !m.IsKind(SyntaxKind.PrivateKeyword)).ToList();
        var kw = a switch {
            Accessibility.Public => new[] { SyntaxKind.PublicKeyword },
            Accessibility.Protected => new[] { SyntaxKind.ProtectedKeyword },
            Accessibility.ProtectedOrInternal => new[] { SyntaxKind.ProtectedKeyword, SyntaxKind.InternalKeyword },
            _ => new[] { SyntaxKind.InternalKeyword } };
        var lead = mods.Count > 0 ? mods[0].LeadingTrivia : default;
        var toks = kw.Select(k => Token(k).WithTrailingTrivia(Space)).Concat(rest).ToList();
        toks[0] = toks[0].WithLeadingTrivia(lead);
        return TokenList(toks);
    }

    public sealed class Rewriter(SemanticModel model) : CSharpSyntaxRewriter {
        public override SyntaxNode VisitPropertyDeclaration(PropertyDeclarationSyntax node) {
            var sym = model.GetDeclaredSymbol(node);
            var n = (PropertyDeclarationSyntax)base.VisitPropertyDeclaration(node);
            if (sym?.OverriddenProperty is { } b && b.DeclaredAccessibility != sym.DeclaredAccessibility)
                n = n.WithModifiers(Access(n.Modifiers, b.DeclaredAccessibility));
            return n;
        }
        public override SyntaxNode VisitMethodDeclaration(MethodDeclarationSyntax node) {
            var sym = model.GetDeclaredSymbol(node);
            var n = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node);
            if (sym == null || !sym.IsOverride) return n;
            var b = sym.OverriddenMethod;
            if (b == null) {
                var cands = new List<IMethodSymbol>();
                for (var t = sym.ContainingType.BaseType; t != null && cands.Count == 0; t = t.BaseType)
                    cands.AddRange(t.GetMembers(sym.Name).OfType<IMethodSymbol>()
                        .Where(m => (m.IsVirtual || m.IsAbstract || m.IsOverride) && m.Parameters.Length == sym.Parameters.Length));
                if (cands.Count != 1) { Notes.Add($"{sym}: no single base method to override ({cands.Count})"); return n; }
                b = cands[0];
                var ps = n.ParameterList.Parameters.Select((p, i) => p.WithType(ParseTypeName(
                    b.Parameters[i].Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)).WithTrailingTrivia(Space))).ToList();
                n = n.WithParameterList(n.ParameterList.WithParameters(SeparatedList(ps)));
                Notes.Add($"{sym.ContainingType.Name}.{sym.Name}: parameters from {b.ContainingType.Name}");
            }
            if (b.DeclaredAccessibility != sym.DeclaredAccessibility) n = n.WithModifiers(Access(n.Modifiers, b.DeclaredAccessibility));
            return n;
        }
        public override SyntaxNode VisitAttributeList(AttributeListSyntax node) {
            var keep = node.Attributes.Where(a => {
                var t = model.GetTypeInfo(a).Type ?? model.GetSymbolInfo(a).CandidateSymbols.FirstOrDefault()?.ContainingType;
                if (t == null) return true;
                for (var x = t; x != null; x = x.BaseType) if (x.ToDisplayString() == "System.Attribute") return true;
                Notes.Add($"dropped [{a}] (not an attribute in the wrappers)");
                return false;
            }).ToList();
            if (keep.Count == node.Attributes.Count) return base.VisitAttributeList(node);
            return keep.Count == 0 ? null : node.WithAttributes(SeparatedList(keep));
        }
    }
}
