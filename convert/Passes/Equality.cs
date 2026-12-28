// Pass 7 (semantic): game value types (ExternalReference ...). In the wrappers they're boxes, a new one at every
// read, so .NET's default equality (by reference) never matches two of them. Where the mod relies on it:
//   new Dictionary<K,V>() / HashSet<K> / ConcurrentDictionary  ->  with CoopIl2Cpp.ValueEquality<K>.Instance
//   ToDictionary / ToHashSet / Distinct / GroupBy over such keys   ->  the same comparer
//   a == b, a != b                                               ->  CoopIl2Cpp.Same(a, b)
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

static class Equality {
    public static int Fixed;
    static bool IsBox(ITypeSymbol t) {
        if (t == null || t.IsValueType) return false;
        for (var b = t.BaseType; b != null; b = b.BaseType) if (b.ToDisplayString() == "Il2CppSystem.ValueType") return true;
        return false;
    }
    // a game object's wrapper (not a struct box): wrappers are made per read, so .NET's reference equality fails
    static bool IsRef(ITypeSymbol t) {
        if (t == null || t.IsValueType || t.TypeKind == TypeKind.TypeParameter || IsBox(t)) return false;
        for (var b = t; b != null; b = b.BaseType) if (b.ToDisplayString() == "Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase") return true;
        return false;
    }
    static bool IsUnity(ITypeSymbol t) {
        for (var b = t; b != null; b = b.BaseType) if (b.ToDisplayString() == "UnityEngine.Object") return true;
        return false;
    }
    static string Cmp(ITypeSymbol k) => IsBox(k)
        ? $"global::CoopIl2Cpp.ValueEquality<{k.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}>.Instance"
        : $"global::CoopIl2Cpp.Identity<{k.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}>.Instance";
    static bool Keyed(ITypeSymbol k) => IsBox(k) || IsRef(k);
    public static int Lists;

    public sealed class Rewriter(SemanticModel model) : CSharpSyntaxRewriter {
        SyntaxNode Creation(BaseObjectCreationExpressionSyntax node, BaseObjectCreationExpressionSyntax n) {
            if (model.GetTypeInfo(node).Type is not INamedTypeSymbol t || t.ContainingNamespace?.ToDisplayString() is not ("System.Collections.Generic" or "System.Collections.Concurrent")) return n;
            if (t.Name is not ("Dictionary" or "HashSet" or "ConcurrentDictionary" or "SortedDictionary") || t.TypeArguments.Length == 0 || !Keyed(t.TypeArguments[0])) return n;
            var args = n.ArgumentList?.Arguments ?? default;
            if (args.Any(a => model.GetTypeInfo(a.Expression).Type?.AllInterfaces.Any(i => i.Name == "IEqualityComparer") == true)) return n;
            if (t.Name == "ConcurrentDictionary" && args.Count == 1 && model.GetTypeInfo(node.ArgumentList!.Arguments[0].Expression).Type?.SpecialType == SpecialType.System_Int32) return n; // no (int, comparer)
            Fixed++;
            var list = (n.ArgumentList ?? ArgumentList()).AddArguments(Argument(ParseExpression(Cmp(t.TypeArguments[0]))));
            return n.WithArgumentList(list);
        }
        public override SyntaxNode VisitObjectCreationExpression(ObjectCreationExpressionSyntax node) =>
            Creation(node, (ObjectCreationExpressionSyntax)base.VisitObjectCreationExpression(node));
        public override SyntaxNode VisitImplicitObjectCreationExpression(ImplicitObjectCreationExpressionSyntax node) =>
            Creation(node, (ImplicitObjectCreationExpressionSyntax)base.VisitImplicitObjectCreationExpression(node));

        public override SyntaxNode VisitInvocationExpression(InvocationExpressionSyntax node) {
            var n = (InvocationExpressionSyntax)base.VisitInvocationExpression(node);
            if (model.GetSymbolInfo(node).Symbol is IMethodSymbol lm && lm.ContainingType is { Name: "List", IsGenericType: true } lt &&
                lt.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic" && lm.Name is "Contains" or "IndexOf" or "Remove" &&
                lm.Parameters.Length == 1 && Keyed(lt.TypeArguments[0]) && n.Expression is MemberAccessExpressionSyntax lma) {
                Lists++;
                return ParseExpression($"global::CoopIl2Cpp.List{lm.Name}({lma.Expression.WithoutTrivia()}, {n.ArgumentList.Arguments[0].WithoutTrivia()})").WithTriviaFrom(n);
            }
            // ReferenceEquals(a, b) on two game objects: their wrappers are made per read, so it's false for the same
            // object; the native pointers say it (Unity objects too: their == is Unity's, ReferenceEquals is not)
            if (model.GetSymbolInfo(node).Symbol is IMethodSymbol re && re.Name == "ReferenceEquals" && re.ContainingType?.SpecialType == SpecialType.System_Object &&
                node.ArgumentList.Arguments.Count == 2 && IsRef(model.GetTypeInfo(node.ArgumentList.Arguments[0].Expression).Type) &&
                IsRef(model.GetTypeInfo(node.ArgumentList.Arguments[1].Expression).Type)) {
                Fixed++;
                return ParseExpression($"global::CoopIl2Cpp.SameObject({n.ArgumentList.Arguments[0].WithoutTrivia()}, {n.ArgumentList.Arguments[1].WithoutTrivia()})").WithTriviaFrom(n);
            }
            if (model.GetSymbolInfo(node).Symbol is not IMethodSymbol m || m.ContainingType?.ToDisplayString() != "System.Linq.Enumerable") return n;
            ITypeSymbol key = m.Name switch {
                "ToDictionary" or "GroupBy" or "ToLookup" when m.TypeArguments.Length >= 2 => m.TypeArguments[1],
                "ToHashSet" or "Distinct" or "Contains" or "Union" or "Intersect" or "Except" => m.TypeArguments[0],
                _ => null };
            if (key == null || !Keyed(key)) return n;
            if (m.Parameters.Any(p => p.Type.Name == "IEqualityComparer")) return n;
            Fixed++;
            return n.WithArgumentList(n.ArgumentList.AddArguments(Argument(ParseExpression(Cmp(key)))));
        }

        public override SyntaxNode VisitBinaryExpression(BinaryExpressionSyntax node) {
            var n = (BinaryExpressionSyntax)base.VisitBinaryExpression(node);
            if (!node.IsKind(SyntaxKind.EqualsExpression) && !node.IsKind(SyntaxKind.NotEqualsExpression)) return n;
            bool ln = node.Left.IsKind(SyntaxKind.NullLiteralExpression), rn = node.Right.IsKind(SyntaxKind.NullLiteralExpression);
            if (ln || rn) {
                // a struct compared with null (always false on .NET: the operator is lifted): the box's own operator
                // would be called with null and throw, so compare the reference
                if (ln == rn || !IsBox(model.GetTypeInfo(ln ? node.Right : node.Left).Type)) return n;
                Fixed++;
                var side = ln ? n.Right : n.Left;
                return ParseExpression($"((object)({side.WithoutTrivia()}) {(node.IsKind(SyntaxKind.EqualsExpression) ? "==" : "!=")} null)").WithTriviaFrom(n);
            }
            var lt = model.GetTypeInfo(node.Left).Type; var rt = model.GetTypeInfo(node.Right).Type;
            if (IsRef(lt) && IsRef(rt) && !IsUnity(lt) && !IsUnity(rt) && model.GetSymbolInfo(node).Symbol is not IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator }) {
                Fixed++;
                var sameObj = $"global::CoopIl2Cpp.SameObject({n.Left.WithoutTrivia()}, {n.Right.WithoutTrivia()})";
                return ParseExpression(node.IsKind(SyntaxKind.EqualsExpression) ? sameObj : "!" + sameObj).WithTriviaFrom(n);
            }
            if (!IsBox(lt) || !IsBox(rt)) return n;
            Fixed++;
            var same = $"global::CoopIl2Cpp.Same({n.Left.WithoutTrivia()}, {n.Right.WithoutTrivia()})";
            return ParseExpression(node.IsKind(SyntaxKind.EqualsExpression) ? same : "!" + same).WithTriviaFrom(n);
        }
    }
}
