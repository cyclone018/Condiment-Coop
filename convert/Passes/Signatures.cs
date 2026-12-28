// Pass (semantic): parameter-type lists that name a game method's overload, written with .NET types.
//   AccessTools.Method(typeof(EventTracker), "IsEventValid", new[] { typeof(List<EventFilter>), typeof(object[]) ... })
//   [HarmonyPatch(typeof(X), "M", typeof(object))]
// On IL2CPP the overload takes Il2CppSystem.Collections.Generic.List<EventFilter>, Il2CppReferenceArray<Il2CppSystem.Object>,
// Il2CppSystem.Object ..., so the lookup would find nothing. Each typeof becomes the overload's own parameter type,
// when exactly one overload of that name and length corresponds.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

static class Signatures {
    public static int Fixed, Ambiguous;
    static readonly SymbolDisplayFormat FQ = SymbolDisplayFormat.FullyQualifiedFormat;

    static bool IsIl2Cpp(ITypeSymbol t) {
        for (var b = t; b != null; b = b.BaseType)
            if (b.Name == "Il2CppObjectBase" && b.ContainingNamespace?.ToDisplayString() == "Il2CppInterop.Runtime.InteropTypes") return true;
        return false;
    }
    // does the .NET type the mod wrote stand for this IL2CPP parameter type?
    static bool Same(ITypeSymbol m, ITypeSymbol il) {
        if (m == null || il == null) return false;
        if (SymbolEqualityComparer.Default.Equals(m, il)) return true;
        if (m.SpecialType == SpecialType.System_Object) return il.ToDisplayString() == "Il2CppSystem.Object";
        if (m is IArrayTypeSymbol ma) {
            if (il is not INamedTypeSymbol { Name: "Il2CppReferenceArray" or "Il2CppStructArray" or "Il2CppStringArray" } ia) return false;
            if (ia.Name == "Il2CppStringArray") return ma.ElementType.SpecialType == SpecialType.System_String;
            return Same(ma.ElementType, ia.TypeArguments[0]);
        }
        if (m is INamedTypeSymbol mn && il is INamedTypeSymbol iln) {
            if (mn.Name != iln.Name || mn.Arity != iln.Arity) return false;
            var mns = mn.ContainingNamespace?.ToDisplayString() ?? ""; var ins = iln.ContainingNamespace?.ToDisplayString() ?? "";
            if (ins != "Il2Cpp" + mns && ins != mns) return false;
            for (int i = 0; i < mn.Arity; i++) if (!Same(mn.TypeArguments[i], iln.TypeArguments[i])) return false;
            return true;
        }
        return false;
    }

    public sealed class Rewriter(SemanticModel model) : CSharpSyntaxRewriter {
        public override SyntaxNode VisitInvocationExpression(InvocationExpressionSyntax node) {
            var n = (InvocationExpressionSyntax)base.VisitInvocationExpression(node);
            if (node.Expression is not MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Method" or "DeclaredMethod" } ma ||
                ma.Expression.ToString() is not ("AccessTools" or "HarmonyLib.AccessTools" or "global::HarmonyLib.AccessTools")) return n;
            var a = node.ArgumentList.Arguments;
            if (a.Count < 3) return n;
            return Fix(node, n, a[0].Expression, a[1].Expression, new[] { a[2].Expression }, (nn, list) => nn.WithArgumentList(nn.ArgumentList.WithArguments(
                nn.ArgumentList.Arguments.Replace(nn.ArgumentList.Arguments[2], nn.ArgumentList.Arguments[2].WithExpression(list[0])))));
        }
        public override SyntaxNode VisitAttribute(AttributeSyntax node) {
            var n = (AttributeSyntax)base.VisitAttribute(node);
            if (node.Name.ToString() is not ("HarmonyPatch" or "HarmonyLib.HarmonyPatch") || node.ArgumentList is not { Arguments.Count: >= 3 } al) return n;
            var rest = al.Arguments.Skip(2).Select(x => x.Expression).ToArray();
            return Fix(node, n, al.Arguments[0].Expression, al.Arguments[1].Expression, rest, (nn, list) => {
                var args = nn.ArgumentList!.Arguments;
                for (int i = 0; i < list.Length; i++) args = args.Replace(args[i + 2], args[i + 2].WithExpression(list[i]));
                return nn.WithArgumentList(nn.ArgumentList.WithArguments(args));
            });
        }

        // the typeof() elements of the type list(s), in order
        List<(ExpressionSyntax at, ITypeSymbol type, bool byRef)> Types(ExpressionSyntax[] lists) {
            var r = new List<(ExpressionSyntax, ITypeSymbol, bool)>();
            IEnumerable<ExpressionSyntax> elems = lists.Length == 1 ? lists[0] switch {
                ArrayCreationExpressionSyntax ac => ac.Initializer?.Expressions ?? default,
                ImplicitArrayCreationExpressionSyntax ic => ic.Initializer.Expressions,
                CollectionExpressionSyntax ce => ce.Elements.OfType<ExpressionElementSyntax>().Select(e => e.Expression),
                TypeOfExpressionSyntax t => new[] { (ExpressionSyntax)t },
                _ => null } : lists;
            if (elems == null) return null;
            foreach (var e in elems) {
                if (e is TypeOfExpressionSyntax to) r.Add((e, model.GetTypeInfo(to.Type).Type, false));
                else if (e is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "MakeByRefType", Expression: TypeOfExpressionSyntax rt } })
                    r.Add((e, model.GetTypeInfo(rt.Type).Type, true));
                else return null;
            }
            return r;
        }

        T Fix<T>(T orig, T n, ExpressionSyntax typeArg, ExpressionSyntax nameArg, ExpressionSyntax[] lists, Func<T, ExpressionSyntax[], T> with) where T : SyntaxNode {
            if (typeArg is not TypeOfExpressionSyntax tt || model.GetTypeInfo(tt.Type).Type is not INamedTypeSymbol owner || !IsIl2Cpp(owner)) return n;
            if (model.GetConstantValue(nameArg) is not { HasValue: true, Value: string name }) return n;
            var types = Types(lists); if (types == null || types.Count == 0) return n;
            var cands = new List<IMethodSymbol>();
            for (var b = owner; b != null; b = b.BaseType)
                cands.AddRange(b.GetMembers(name).OfType<IMethodSymbol>().Where(m => m.Parameters.Length == types.Count));
            if (cands.Any(m => m.Parameters.Select((p, i) => SymbolEqualityComparer.Default.Equals(p.Type, types[i].type)).All(x => x))) return n;
            var fits = cands.Where(m => m.Parameters.Select((p, i) => Same(types[i].type, p.Type)).All(x => x)).ToList();
            if (fits.Count != 1) { if (fits.Count > 1) Ambiguous++; return n; }
            var list = new ExpressionSyntax[lists.Length];
            if (lists.Length == 1 && lists[0] is not TypeOfExpressionSyntax) {
                var arr = lists[0];
                // rebuild the list's elements
                var newElems = types.Select((t, i) => (ExpressionSyntax)(t.byRef ? ParseExpression($"typeof({fits[0].Parameters[i].Type.ToDisplayString(FQ)}).MakeByRefType()")
                                                                                   : ParseExpression($"typeof({fits[0].Parameters[i].Type.ToDisplayString(FQ)})"))).ToList();
                list[0] = ParseExpression($"new global::System.Type[] {{ {string.Join(", ", newElems)} }}").WithTriviaFrom(arr);
            } else {
                for (int i = 0; i < lists.Length; i++)
                    list[i] = ParseExpression(types[i].byRef ? $"typeof({fits[0].Parameters[i].Type.ToDisplayString(FQ)}).MakeByRefType()" : $"typeof({fits[0].Parameters[i].Type.ToDisplayString(FQ)})").WithTriviaFrom(lists[i]);
            }
            Fixed++;
            return with(n, list);
        }
    }
}
