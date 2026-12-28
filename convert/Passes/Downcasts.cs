// Pass 8 (semantic): downcasts between IL2CPP wrapper types. They compile, but a wrapper object is made for the
// static type the game returned (go.transform gives a Transform wrapper even for a RectTransform), so a C# cast,
// `as`, `is` or OfType to a derived wrapper fails at runtime. They go through CoopCast, which asks IL2CPP:
//   (T)x            -> global::CoopCast.To<T>(x)
//   x as T          -> global::CoopCast.As<T>(x)
//   x is T          -> global::CoopCast.As<T>(x) != null
//   x is T t        -> global::CoopCast.As<T>(x) is T t
//   xs.OfType<T>()  -> global::CoopCast.OfType<T>(xs)
// Type patterns in switch statements/expressions are listed (not rewritten).
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

static class Downcasts {
    public static int Fixed, Pinned;
    public static readonly List<string> Left = new();
    public static readonly Dictionary<string, int> StructCalls = new();
    static bool IsStructBox(ITypeSymbol t) {
        if (t == null || t.IsValueType) return false;
        for (var b = t.BaseType; b != null; b = b.BaseType) if (b.ToDisplayString() == "Il2CppSystem.ValueType") return true;
        return false;
    }

    static bool IsIl2CppClass(ITypeSymbol t) {
        if (t is not INamedTypeSymbol { TypeKind: TypeKind.Class } n) return false;
        if (n.TypeKind == TypeKind.Delegate) return false;
        for (var b = n.BaseType; b != null; b = b.BaseType) {
            var s = b.ToDisplayString();
            if (s is "Il2CppSystem.Delegate" or "Il2CppSystem.MulticastDelegate") return false;
            if (s == "Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase") return true;
        }
        return false;
    }
    static bool Derives(ITypeSymbol t, ITypeSymbol from) {
        for (var b = t.BaseType; b != null; b = b.BaseType) if (SymbolEqualityComparer.Default.Equals(b, from)) return true;
        return false;
    }
    // a cast from `from` to `to` that has to ask IL2CPP
    static bool Needs(ITypeSymbol from, ITypeSymbol to) {
        if (from == null || to == null || !IsIl2CppClass(to)) return false;
        if (SymbolEqualityComparer.Default.Equals(from, to) || Derives(from, to)) return false; // same or upcast
        if (from.SpecialType == SpecialType.System_Object) return true;
        if (from.ToDisplayString() == "Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase") return true;
        return IsIl2CppClass(from) && Derives(to, from);
    }
    static string Q(ITypeSymbol t) => t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    static string Where(SyntaxNode n) {
        var l = n.GetLocation().GetLineSpan();
        return $"{Path.GetFileName(l.Path)}:{l.StartLinePosition.Line + 1}";
    }

    public sealed class Rewriter(SemanticModel model) : CSharpSyntaxRewriter {
        ITypeSymbol From(ExpressionSyntax e) => model.GetTypeInfo(e).Type;
        ITypeSymbol TypeOf(TypeSyntax t) => model.GetTypeInfo(t).Type;

        // (List<T>)field.GetValue(o): the game's field holds an IL2CPP collection; the cast names that type instead,
        // so the mod works on the game's own (live) collection.
        public static int Collections;
        string IlCollection(TypeSyntax type, ExpressionSyntax value) {
            if (TypeOf(type) is not INamedTypeSymbol { IsGenericType: true } t || t.ContainingNamespace?.ToDisplayString() != "System.Collections.Generic") return null;
            if (t.Name is not ("List" or "Dictionary" or "HashSet" or "Queue" or "Stack" or "LinkedList")) return null;
            var v = value is ParenthesizedExpressionSyntax pe ? pe.Expression : value;
            if (v is not InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetValue" } } call) return null;
            if (model.GetSymbolInfo(call).Symbol is not IMethodSymbol { ContainingType: var ct } || ct.ToDisplayString() is not ("System.Reflection.FieldInfo" or "System.Reflection.PropertyInfo")) return null;
            Collections++;
            return "global::Il2CppSystem.Collections.Generic." + t.Name + "<" + string.Join(", ", t.TypeArguments.Select(Q)) + ">";
        }

        // CoopFieldRef<GameType, List<X>>: the game's field is an IL2CPP List<X>
        public override SyntaxNode VisitGenericName(GenericNameSyntax node) {
            var n = (GenericNameSyntax)base.VisitGenericName(node);
            if (node.Identifier.ValueText != "CoopFieldRef" || node.TypeArgumentList.Arguments.Count != 2) return n;
            if (!IsIl2CppClass(TypeOf(node.TypeArgumentList.Arguments[0]))) return n;
            if (TypeOf(node.TypeArgumentList.Arguments[1]) is not INamedTypeSymbol { IsGenericType: true } f || f.ContainingNamespace?.ToDisplayString() != "System.Collections.Generic") return n;
            if (f.Name is not ("List" or "Dictionary" or "HashSet" or "Queue" or "Stack" or "LinkedList")) return n;
            Collections++;
            var il = ParseTypeName("global::Il2CppSystem.Collections.Generic." + f.Name + "<" + string.Join(", ", f.TypeArguments.Select(Q)) + ">");
            return n.WithTypeArgumentList(n.TypeArgumentList.WithArguments(n.TypeArgumentList.Arguments.Replace(n.TypeArgumentList.Arguments[1], il)));
        }

        public override SyntaxNode VisitCastExpression(CastExpressionSyntax node) {
            if (IlCollection(node.Type, node.Expression) is { } il) {
                var inner = (ExpressionSyntax)Visit(node.Expression);
                return ParseExpression($"(({il}){inner.ToFullString().Trim()})").WithTriviaFrom(node);
            }
            var n = (CastExpressionSyntax)base.VisitCastExpression(node);
            var to = TypeOf(node.Type);
            if (!Needs(From(node.Expression), to)) return n;
            Fixed++;
            return ParseExpression($"global::CoopCast.To<{Q(to)}>({n.Expression.ToFullString().Trim()})").WithTriviaFrom(n);
        }

        public override SyntaxNode VisitBinaryExpression(BinaryExpressionSyntax node) {
            var n = (BinaryExpressionSyntax)base.VisitBinaryExpression(node);
            if (node.Kind() is not (SyntaxKind.AsExpression or SyntaxKind.IsExpression) || node.Right is not TypeSyntax ts) return n;
            if (node.IsKind(SyntaxKind.AsExpression) && IlCollection(ts, node.Left) is { } il)
                return ParseExpression($"({n.Left.ToFullString().Trim()} as {il})").WithTriviaFrom(n);
            var to = TypeOf(ts);
            if (!Needs(From(node.Left), to)) return n;
            Fixed++;
            var call = $"global::CoopCast.As<{Q(to)}>({n.Left.ToFullString().Trim()})";
            return ParseExpression(node.IsKind(SyntaxKind.AsExpression) ? call : $"({call} != null)").WithTriviaFrom(n);
        }

        public override SyntaxNode VisitIsPatternExpression(IsPatternExpressionSyntax node) {
            var n = (IsPatternExpressionSyntax)base.VisitIsPatternExpression(node);
            TypeSyntax ts = node.Pattern switch {
                DeclarationPatternSyntax d => d.Type,
                TypePatternSyntax t => t.Type,
                RecursivePatternSyntax { Type: { } rt } => rt,
                _ => null };
            if (ts == null && node.Pattern is UnaryPatternSyntax { Pattern: var inner } && inner is TypePatternSyntax or DeclarationPatternSyntax)
                ts = inner is TypePatternSyntax tp ? tp.Type : ((DeclarationPatternSyntax)inner).Type;   // is not T (t)
            if (ts == null) return n;
            var to = TypeOf(ts);
            if (!Needs(From(node.Expression), to)) return n;
            Fixed++;
            return n.WithExpression(ParseExpression($"global::CoopCast.As<{Q(to)}>({n.Expression.ToFullString().Trim()})")
                .WithTrailingTrivia(Space));
        }

        // new Wrapper(n) where n is a number that C# turned into the (IntPtr pointer) constructor: the number is taken as
        // an object address. Fixed when the type also has a (long) constructor (IL2CPP arrays), listed otherwise.
        public override SyntaxNode VisitObjectCreationExpression(ObjectCreationExpressionSyntax node) {
            var n = (ObjectCreationExpressionSyntax)base.VisitObjectCreationExpression(node);
            if (model.GetSymbolInfo(node).Symbol is not IMethodSymbol { Parameters.Length: 1 } ctor || !IsIl2CppClass(ctor.ContainingType)) return n;
            if (ctor.Parameters[0].Type.SpecialType != SpecialType.System_IntPtr) return n;
            var arg = node.ArgumentList!.Arguments[0].Expression;
            var at = model.GetTypeInfo(arg).Type;
            if (at == null || at.SpecialType == SpecialType.System_IntPtr) return n;
            var numeric = ctor.ContainingType.InstanceConstructors
                .Where(c => c.Parameters.Length == 1 && c.Parameters[0].Type.SpecialType is SpecialType.System_Int64 or SpecialType.System_Int32
                    or SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_UInt32 or SpecialType.System_UInt64)
                .Select(c => c.Parameters[0].Type).ToList();
            if (numeric.Count == 1) {
                Fixed++;
                return n.WithArgumentList(ArgumentList(SingletonSeparatedList(Argument(ParseExpression($"({numeric[0].ToDisplayString()})({n.ArgumentList!.Arguments[0].Expression.ToFullString().Trim()})")))));
            }
            Left.Add($"number as pointer: {Where(node)}");
            return n;
        }

        void NoteStruct(SyntaxNode node, ISymbol sym) {
            if (sym is not (IMethodSymbol or IPropertySymbol) || sym.ContainingType is not { IsGenericType: true } ct) return;
            if (ct.ContainingNamespace?.ToDisplayString() is not ("Il2CppSystem.Collections.Generic")) return;
            var arg = ct.TypeArguments.FirstOrDefault(IsStructBox) ?? ct.ContainingType?.TypeArguments.FirstOrDefault(IsStructBox);
            if (arg == null) return;
            var k = $"{ct.Name}<{string.Join(",", ct.TypeArguments.Select(a => a.Name))}>.{sym.Name}";
            StructCalls[k] = StructCalls.GetValueOrDefault(k) + 1;
        }
        // a member of an IL2CPP generic collection of game structs -> (collection kind, member name)
        (string kind, string member)? StructMember(ISymbol sym) {
            if (sym is not (IMethodSymbol or IPropertySymbol) || sym.ContainingType is not { IsGenericType: true } ct) return null;
            if (ct.ContainingNamespace?.ToDisplayString() != "Il2CppSystem.Collections.Generic") return null;
            if (!ct.TypeArguments.Any(IsStructBox)) return null;
            return (ct.Name, sym.Name);
        }
        static string T(SyntaxNode e) => e.ToFullString().Trim();

        // AccessTools.Method(typeof(GameType), "name") where the name has overloads: Il2CppInterop adds a `params T[]`
        // convenience overload next to a method taking an IL2CPP array, and Mono aborts while AccessTools sorts the
        // ambiguity out. The call gets the parameter types of the one real overload.
        SyntaxNode Overload(InvocationExpressionSyntax node, ISymbol sym) {
            if (sym is not IMethodSymbol { Name: "Method" } m || m.ContainingType?.ToDisplayString() != "HarmonyLib.AccessTools") return null;
            if (node.ArgumentList.Arguments.Count != 2) return null;
            if (node.ArgumentList.Arguments[0].Expression is not TypeOfExpressionSyntax tof) return null;
            if (model.GetTypeInfo(tof.Type).Type is not INamedTypeSymbol type || !IsGame(type)) return null;
            if (model.GetConstantValue(node.ArgumentList.Arguments[1].Expression) is not { HasValue: true, Value: string name }) return null;
            var all = new List<IMethodSymbol>();
            for (var t = type; t != null && all.Count == 0; t = t.BaseType)   // the first type declaring it, as AccessTools looks
                all.AddRange(t.GetMembers(name).OfType<IMethodSymbol>().Where(x => x.MethodKind == MethodKind.Ordinary));
            if (all.Count < 2) return null;
            var real = all.Where(x => !x.Parameters.Any(q => q.IsParams)).ToList();
            if (real.Count != 1) { Left.Add($"{type.Name}.{name}: {all.Count} overloads, AccessTools.Method left by name"); return null; }
            var types = string.Join(", ", real[0].Parameters.Select(q => $"typeof({q.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})"));
            Pinned++;
            var args = node.ArgumentList.Arguments.Select(a => ((ArgumentSyntax)Visit(a)).ToFullString().Trim());
            return ParseExpression($"global::CoopIl2Cpp.Overload({string.Join(", ", args)}, new global::System.Type[] {{ {types} }})").WithTriviaFrom(node);
        }
        static bool IsGame(INamedTypeSymbol t) {
            for (var b = t; b != null; b = b.BaseType) if (b.ToDisplayString() == "Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase") return true;
            return false;
        }

        public override SyntaxNode VisitAssignmentExpression(AssignmentExpressionSyntax node) {
            // d[k] = v
            if (node.IsKind(SyntaxKind.SimpleAssignmentExpression) && node.Left is ElementAccessExpressionSyntax ea &&
                StructMember(model.GetSymbolInfo(ea).Symbol) is ("Dictionary", _)) {
                var recv = (ExpressionSyntax)Visit(ea.Expression);
                var key = (ExpressionSyntax)Visit(ea.ArgumentList.Arguments[0].Expression);
                var value = (ExpressionSyntax)Visit(node.Right);
                Fixed++;
                return ParseExpression($"global::CoopIl2Cpp.DictSet({T(recv)}, {T(key)}, {T(value)})").WithTriviaFrom(node);
            }
            return base.VisitAssignmentExpression(node);
        }
        public override SyntaxNode VisitElementAccessExpression(ElementAccessExpressionSyntax node) {
            var sym = model.GetSymbolInfo(node).Symbol;
            var n = (ElementAccessExpressionSyntax)base.VisitElementAccessExpression(node);
            if (StructMember(sym) is not { } m || n.ArgumentList.Arguments.Count != 1) return n;
            var helper = m.kind switch { "Dictionary" => "DictGet", "List" => "Item", _ => null };
            if (helper == null) { NoteStruct(node, sym); return n; }
            Fixed++;
            return ParseExpression($"global::CoopIl2Cpp.{helper}({T(n.Expression)}, {T(n.ArgumentList.Arguments[0].Expression)})").WithTriviaFrom(n);
        }
        public override SyntaxNode VisitForEachStatement(ForEachStatementSyntax node) {
            var info = model.GetForEachStatementInfo(node);
            var n = (ForEachStatementSyntax)base.VisitForEachStatement(node);
            if (info.GetEnumeratorMethod == null || StructMember(info.GetEnumeratorMethod) is not { } m) return n;
            if (m.kind is not ("Dictionary" or "List" or "HashSet" or "KeyCollection" or "ValueCollection")) { NoteStruct(node, info.GetEnumeratorMethod); return n; }
            Fixed++;
            return n.WithExpression(ParseExpression($"global::CoopIl2Cpp.Managed({T(n.Expression)})"));
        }
        public override SyntaxNode VisitInvocationExpression(InvocationExpressionSyntax node) {
            var si = model.GetSymbolInfo(node);
            var sym0 = si.Symbol ?? (si.CandidateSymbols.Length > 0 && si.CandidateSymbols.All(c => c.Name == si.CandidateSymbols[0].Name && SymbolEqualityComparer.Default.Equals(c.ContainingType, si.CandidateSymbols[0].ContainingType)) ? si.CandidateSymbols[0] : null);
            if (StructMember(sym0) is { } sm && node.Expression is MemberAccessExpressionSyntax sma) {
                var helper = (sm.kind, sm.member, node.ArgumentList.Arguments.Count) switch {
                    ("Dictionary", "Remove", 1) => "DictRemove", ("Dictionary", "Add", 2) => "DictAdd",
                    ("Dictionary", "ContainsKey", 1) => "DictContains", ("Dictionary", "TryGetValue", 2) => "DictTryGet",
                    ("HashSet", "Add", 1) => "SetAdd", ("HashSet", "Remove", 1) => "SetRemove", ("HashSet", "Contains", 1) => "SetContains",
                    ("List", "Add", 1) => "ListAdd",
                    (_, "Clear" or "get_Count" or "Count", 0) => "",
                    _ => null };
                if (helper == "") return base.VisitInvocationExpression(node);
                if (helper != null) {
                    var recv = (ExpressionSyntax)Visit(sma.Expression);
                    var args = node.ArgumentList.Arguments.Select(a => (ArgumentSyntax)Visit(a)).Select(a => a.ToFullString().Trim());
                    Fixed++;
                    return ParseExpression($"global::CoopIl2Cpp.{helper}({T(recv)}, {string.Join(", ", args)})").WithTriviaFrom(node);
                }
                NoteStruct(node, sym0);
            }
            if (Overload(node, sym0) is { } pinned) return pinned;
            var n = (InvocationExpressionSyntax)base.VisitInvocationExpression(node);
            if (model.GetSymbolInfo(node).Symbol is not IMethodSymbol { Name: "OfType" } m || m.ContainingType?.ToDisplayString() != "System.Linq.Enumerable") return n;
            var to = m.TypeArguments[0];
            if (!IsIl2CppClass(to)) return n;
            string src;
            if (node.Expression is MemberAccessExpressionSyntax && n.Expression is MemberAccessExpressionSyntax ma) src = ma.Expression.ToFullString().Trim();
            else if (n.ArgumentList.Arguments.Count == 1) src = n.ArgumentList.Arguments[0].ToFullString().Trim();
            else return n;
            Fixed++;
            return ParseExpression($"global::CoopCast.OfType<{Q(to)}>({src})").WithTriviaFrom(n);
        }

        // switch on a wrapper with type patterns: switch on the object's own wrapper (CoopIl2Cpp.Typed) instead
        bool Typed(IEnumerable<PatternSyntax> patterns, ExpressionSyntax subject) {
            var from = From(subject);
            if (!IsIl2CppClass(from)) return false;
            bool any = false;
            foreach (var p in patterns) {
                TypeSyntax ts = p switch { DeclarationPatternSyntax d => d.Type, TypePatternSyntax t => t.Type, RecursivePatternSyntax { Type: { } rt } => rt, _ => null };
                if (ts != null && Needs(from, TypeOf(ts))) any = true;
            }
            return any;
        }
        static string Wrap(ExpressionSyntax e) => $"global::CoopIl2Cpp.Typed({e.ToFullString().Trim()})";
        public override SyntaxNode VisitSwitchStatement(SwitchStatementSyntax node) {
            bool fix = Typed(node.Sections.SelectMany(s => s.Labels).OfType<CasePatternSwitchLabelSyntax>().Select(l => l.Pattern), node.Expression);
            var n = (SwitchStatementSyntax)base.VisitSwitchStatement(node);
            if (!fix) return n;
            Fixed++;
            return n.WithExpression(ParseExpression(Wrap(n.Expression)));
        }
        public override SyntaxNode VisitSwitchExpression(SwitchExpressionSyntax node) {
            bool fix = Typed(node.Arms.Select(a => a.Pattern), node.GoverningExpression);
            var n = (SwitchExpressionSyntax)base.VisitSwitchExpression(node);
            if (!fix) return n;
            Fixed++;
            return n.WithGoverningExpression(ParseExpression("(" + Wrap(n.GoverningExpression) + ")").WithTriviaFrom(n.GoverningExpression));
        }
    }
}
