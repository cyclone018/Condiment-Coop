// Pass 1b (semantic): saves and JSON (see compat/CoopJson.cs, compat/CoopSaves.cs).
//  - every Newtonsoft JsonConvert.SerializeObject / DeserializeObject call goes to CoopJson (same API)
//  - the mod's classes deriving from the game's VersionedJsonSaveComponent derive from CoopSaveComponent, and
//    scope.GetOrCreateComponent<T>(ns, name) / GetComponent / TryGetComponent for them go to CoopSaves
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

static class Saves {
    const string GameBase = "Il2CppFootlong.Save.VersionedJsonSaveComponent";
    public static int Json, Components, Lookups;

    static bool DerivesFromGameBase(ITypeSymbol t) {
        for (var b = t?.BaseType; b != null; b = b.BaseType) if (b.ToDisplayString() == GameBase) return true;
        return false;
    }

    public sealed class Rewriter(SemanticModel model) : CSharpSyntaxRewriter {
        public override SyntaxNode VisitClassDeclaration(ClassDeclarationSyntax node) {
            var n = (ClassDeclarationSyntax)base.VisitClassDeclaration(node);
            if (node.BaseList == null || node.BaseList.Types.Count == 0) return n;
            var bt = model.GetTypeInfo(node.BaseList.Types[0].Type).Type;
            if (bt?.ToDisplayString() != GameBase) return n;
            Components++;
            var first = n.BaseList!.Types[0];
            return n.WithBaseList(n.BaseList.WithTypes(n.BaseList.Types.Replace(first,
                SimpleBaseType(ParseTypeName("global::CoopSaveComponent")).WithTriviaFrom(first))));
        }

        public override SyntaxNode VisitInvocationExpression(InvocationExpressionSyntax node) {
            var n = (InvocationExpressionSyntax)base.VisitInvocationExpression(node);
            if (node.Expression is not MemberAccessExpressionSyntax ma) return n;
            var info = model.GetSymbolInfo(node);
            var m = info.Symbol as IMethodSymbol ?? info.CandidateSymbols.OfType<IMethodSymbol>().FirstOrDefault();
            if (m == null) return n;
            var owner = m.ContainingType?.ToDisplayString();
            var nma = (MemberAccessExpressionSyntax)n.Expression;
            if (owner == "Newtonsoft.Json.JsonConvert" && m.Name is "SerializeObject" or "DeserializeObject") {
                Json++;
                return n.WithExpression(nma.WithExpression(ParseExpression("global::CoopJson").WithTriviaFrom(nma.Expression)));
            }
            if (m.Name is "GetOrCreateComponent" or "GetComponent" or "TryGetComponent" && m.TypeArguments.Length == 1 &&
                owner?.StartsWith("Il2CppFootlong.Save.") == true && DerivesFromGameBase(m.TypeArguments[0]) &&
                m.TypeArguments[0].Locations.Any(l => l.IsInSource)) {   // the mod's own, not the game's
                Lookups++;
                var t = nma.Name is GenericNameSyntax g ? g.TypeArgumentList.Arguments[0].ToString() : m.TypeArguments[0].ToDisplayString();
                var call = m.Name switch { "GetOrCreateComponent" => "GetOrCreate", "GetComponent" => "Get", _ => "TryGet" };
                var args = new[] { Argument(nma.Expression.WithoutTrivia()) }.Concat(n.ArgumentList.Arguments);
                return InvocationExpression(ParseExpression($"global::CoopSaves.{call}<{t}>"), ArgumentList(SeparatedList(args))).WithTriviaFrom(n);
            }
            return n;
        }
    }
}
