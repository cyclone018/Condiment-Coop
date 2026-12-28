// Pass 1c (semantic): reflection on the game's fields (see compat/CoopFields.cs). The wrappers make every IL2CPP
// field a property, so:
//   AccessTools.Field / DeclaredField (Type, string), Type.GetField(name, ...)  ->  CoopFields.Field / DeclaredField
//   AccessTools.FieldRefAccess<T,F>(x)      ->  new CoopFieldRef<T,F>(x)     and the type AccessTools.FieldRef<T,F>
//   AccessTools.StaticFieldRefAccess<F>(f)  ->  new CoopStaticFieldRef<F>(f)
//   r(o) / r(o) = v / r(o) op= v / r(o)++   ->  r.Get(o) / r.Set(o, v) / r.Set(o, r.Get(o) op v)
//   traverse.Field(n) / Field<T>(n)         ->  CoopFields.Field(traverse, n) / Field<T>(...)
//   Harmony patch parameters ___f / ____f   ->  __instance.f / __instance._f   (HarmonyX finds them by field)
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

static class Fields {
    public static int Lookups, Refs, Uses, Traverses, Injected;
    public static readonly List<string> Skipped = new();

    static bool IsRefType(ITypeSymbol t, out INamedTypeSymbol d) {
        d = t as INamedTypeSymbol;
        return d != null && d.Name == "FieldRef" && d.ContainingType?.ToDisplayString() == "HarmonyLib.AccessTools";
    }
    static string Q(ITypeSymbol t) => t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    static ExpressionSyntax E(string s) => ParseExpression(s);

    public sealed class Rewriter(SemanticModel model) : CSharpSyntaxRewriter {
        // AccessTools.FieldRef<T,F> as a type
        public override SyntaxNode VisitQualifiedName(QualifiedNameSyntax node) => TypeOf(node) ?? base.VisitQualifiedName(node);
        public override SyntaxNode VisitGenericName(GenericNameSyntax node) => TypeOf(node) ?? base.VisitGenericName(node);
        SyntaxNode TypeOf(TypeSyntax node) {
            if (node.Parent is QualifiedNameSyntax || node.Parent is MemberAccessExpressionSyntax) return null;   // the outer name decides
            if (model.GetSymbolInfo(node).Symbol is not INamedTypeSymbol t || !IsRefType(t, out _)) return null;
            var args = t.TypeArguments;
            Refs++;
            return (args.Length == 2 ? ParseTypeName($"global::CoopFieldRef<{Q(args[0])}, {Q(args[1])}>") : ParseTypeName($"global::CoopStaticFieldRef<{Q(args[0])}>")).WithTriviaFrom(node);
        }

        public override SyntaxNode VisitAssignmentExpression(AssignmentExpressionSyntax node) {
            if (node.Left is InvocationExpressionSyntax inv && RefCall(inv, out var r, out var o)) {
                Uses++;
                var right = (ExpressionSyntax)Visit(node.Right);
                var value = node.IsKind(SyntaxKind.SimpleAssignmentExpression) ? right.ToString()
                    : $"{Get(r, o)} {node.OperatorToken.ValueText.TrimEnd('=')} ({right})";
                return E(Set(r, o, value)).WithTriviaFrom(node);
            }
            return base.VisitAssignmentExpression(node);
        }
        public override SyntaxNode VisitPostfixUnaryExpression(PostfixUnaryExpressionSyntax node) => Step(node, node.Operand, node.OperatorToken) ?? base.VisitPostfixUnaryExpression(node);
        public override SyntaxNode VisitPrefixUnaryExpression(PrefixUnaryExpressionSyntax node) => Step(node, node.Operand, node.OperatorToken) ?? base.VisitPrefixUnaryExpression(node);
        SyntaxNode Step(ExpressionSyntax node, ExpressionSyntax operand, SyntaxToken op) {
            if (op.ValueText is not ("++" or "--") || operand is not InvocationExpressionSyntax inv || !RefCall(inv, out var r, out var o)) return null;
            Uses++;
            return E(Set(r, o, $"{Get(r, o)} {op.ValueText[0]} 1")).WithTriviaFrom(node);
        }

        // r(o): the delegate and its argument, already rewritten
        bool RefCall(InvocationExpressionSyntax inv, out string r, out string o) {
            r = o = null;
            if (!IsRefType(model.GetTypeInfo(inv.Expression).Type, out _)) return false;
            r = Visit(inv.Expression).ToString();
            o = inv.ArgumentList.Arguments.Count == 1 ? Visit(inv.ArgumentList.Arguments[0].Expression).ToString() : null;
            return true;
        }
        static string Get(string r, string o) => o == null ? $"({r}).Get()" : $"({r}).Get({o})";
        static string Set(string r, string o, string v) => o == null ? $"({r}).Set({v})" : $"({r}).Set({o}, {v})";

        public override SyntaxNode VisitInvocationExpression(InvocationExpressionSyntax node) {
            if (node.Parent is RefExpressionSyntax) return base.VisitInvocationExpression(node);   // ref r(o): left for the compiler to point at
            if (RefCall(node, out var r0, out var o0)) { Uses++; return E(Get(r0, o0)).WithTriviaFrom(node); }
            var info = model.GetSymbolInfo(node);
            var m = info.Symbol as IMethodSymbol ?? info.CandidateSymbols.OfType<IMethodSymbol>().FirstOrDefault();
            var n = (InvocationExpressionSyntax)base.VisitInvocationExpression(node);
            if (m == null) return n;
            var owner = m.ContainingType?.ToDisplayString();
            var args = string.Join(", ", n.ArgumentList.Arguments.Select(a => a.ToString()));
            var recv = (n.Expression as MemberAccessExpressionSyntax)?.Expression?.ToString();
            if (owner == "HarmonyLib.AccessTools") {
                if (m.Name is "Field" or "DeclaredField" && m.Parameters.Length == 2 && m.Parameters[0].Type.ToDisplayString() == "System.Type") {
                    Lookups++; return E($"global::CoopFields.{m.Name}({args})").WithTriviaFrom(n);
                }
                if (m.Name == "FieldRefAccess" && m.TypeArguments.Length == 2 && m.Parameters.Length == 1) {
                    Refs++; return E($"new global::CoopFieldRef<{Q(m.TypeArguments[0])}, {Q(m.TypeArguments[1])}>({args})").WithTriviaFrom(n);
                }
                if (m.Name == "StaticFieldRefAccess" && m.TypeArguments.Length == 1 && m.Parameters.Length == 1 && m.Parameters[0].Type.Name == "FieldInfo") {
                    Refs++; return E($"new global::CoopStaticFieldRef<{Q(m.TypeArguments[0])}>({args})").WithTriviaFrom(n);
                }
            }
            if (owner == "System.Type" && m.Name == "GetField" && recv != null && n.ArgumentList.Arguments.Count >= 1) {
                Lookups++; return E($"global::CoopFields.Field({recv}, {n.ArgumentList.Arguments[0]})").WithTriviaFrom(n);
            }
            if (owner == "HarmonyLib.Traverse" && m.Name == "Field" && recv != null && n.ArgumentList.Arguments.Count == 1) {
                Traverses++;
                var targs = m.TypeArguments.Length == 1 ? $"<{Q(m.TypeArguments[0])}>" : "";
                return E($"global::CoopFields.Field{targs}({recv}, {args})").WithTriviaFrom(n);
            }
            return n;
        }

        // Harmony's injected fields
        public override SyntaxNode VisitMethodDeclaration(MethodDeclarationSyntax node) {
            var injected = node.ParameterList.Parameters.Where(p => p.Identifier.ValueText.StartsWith("___")).ToList();
            if (injected.Count == 0) return base.VisitMethodDeclaration(node);
            var self = node.ParameterList.Parameters.FirstOrDefault(p => p.Identifier.ValueText == "__instance");
            var target = self?.Type != null ? model.GetTypeInfo(self.Type).Type : Target(node);
            if (target == null) { Skipped.Add($"{node.SyntaxTree.FilePath}: {node.Identifier} (no patch target)"); return base.VisitMethodDeclaration(node); }

            // each ___f: the member standing for it, static or on __instance
            var map = new Dictionary<string, string>();
            var copies = new List<(string local, string member, ParameterSyntax p)>();   // ref ___f: a local, written back
            foreach (var p in injected) {
                var field = p.Identifier.ValueText[3..];
                var member = Find(target, field);
                if (member == null) { Skipped.Add($"{node.SyntaxTree.FilePath}: {node.Identifier} {p.Identifier} (no {target.Name}.{field})"); return base.VisitMethodDeclaration(node); }
                var access = member.IsStatic ? $"{Q(target)}.{member.Name}" : $"__instance.{member.Name}";
                if (p.Modifiers.Any(SyntaxKind.RefKeyword) || p.Modifiers.Any(SyntaxKind.OutKeyword)) copies.Add((p.Identifier.ValueText, access, p));
                else map[p.Identifier.ValueText] = access;
            }
            var n = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
            n = n.ReplaceNodes(n.DescendantNodes().OfType<IdentifierNameSyntax>().Where(i => map.ContainsKey(i.Identifier.ValueText)),
                (o, _) => E(map[o.Identifier.ValueText]).WithTriviaFrom(o));
            if (copies.Count > 0) {
                // the body works on locals of the same names; the patched object gets them back however the patch ends
                var body = n.Body ?? Block(n.ReturnType is PredefinedTypeSyntax { Keyword.ValueText: "void" }
                    ? ExpressionStatement(n.ExpressionBody!.Expression) : ReturnStatement(n.ExpressionBody!.Expression));
                var open = copies.Select(c => ParseStatement($"var {c.local} = {c.member};\n")).ToArray();
                var back = Block(copies.Select(c => ParseStatement($"{c.member} = {c.local};\n")));
                n = n.WithExpressionBody(null).WithSemicolonToken(default)
                     .WithBody(Block(open.Append(TryStatement(body, default, FinallyClause(back)))));
            }
            var ps = n.ParameterList.Parameters.Where(p => !p.Identifier.ValueText.StartsWith("___")).ToList();
            if (self == null && map.Values.Concat(copies.Select(c => c.member)).Any(v => v.StartsWith("__instance.")))
                ps.Insert(0, Parameter(Identifier("__instance")).WithType(ParseTypeName(Q(target) + " ")));
            Injected += injected.Count;
            return n.WithParameterList(n.ParameterList.WithParameters(SeparatedList(ps)));
        }

        static ISymbol Find(ITypeSymbol t, string field) {
            var mangled = new string(field.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_').ToArray());
            for (var b = t; b != null; b = b.BaseType)
                foreach (var name in new[] { field, mangled })
                    if (b.GetMembers(name).FirstOrDefault(s => s is IPropertySymbol or IFieldSymbol) is { } s) return s;
            return null;
        }

        // the patched type: [HarmonyPatch(typeof(X), ...)] on the method or its class, or TargetMethod's first typeof
        ITypeSymbol Target(MethodDeclarationSyntax m) {
            foreach (var lists in new[] { m.AttributeLists, (m.Parent as TypeDeclarationSyntax)?.AttributeLists ?? default })
                foreach (var a in lists.SelectMany(l => l.Attributes))
                    if (a.Name.ToString().EndsWith("HarmonyPatch") && a.ArgumentList?.Arguments.FirstOrDefault()?.Expression is TypeOfExpressionSyntax to)
                        return model.GetTypeInfo(to.Type).Type;
            var tm = (m.Parent as TypeDeclarationSyntax)?.Members.OfType<MethodDeclarationSyntax>().FirstOrDefault(x => x.Identifier.ValueText is "TargetMethod" or "TargetMethods");
            var first = tm?.DescendantNodes().OfType<TypeOfExpressionSyntax>().FirstOrDefault();
            if (first != null) return model.GetTypeInfo(first.Type).Type;
            return Registered(m);
        }

        // patched by hand: patch.Patch(AccessTools.Method(typeof(X), ...), prefix: new HarmonyMethod(typeof(Us), nameof(M)))
        // or a helper like Hook(typeof(X), "Name", nameof(M)): the statement naming M, its first typeof that isn't ours
        ITypeSymbol Registered(MethodDeclarationSyntax m) {
            var us = model.GetDeclaredSymbol(m)?.ContainingType;
            string name = m.Identifier.ValueText;
            foreach (var tree in model.Compilation.SyntaxTrees) {
                var root = tree.GetRoot();
                var named = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Where(i => i.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" } && i.ArgumentList.Arguments.Count == 1 && i.ArgumentList.Arguments[0].ToString() == name).ToList();
                if (named.Count == 0) continue;
                var sm = model.Compilation.GetSemanticModel(tree);
                foreach (var n in named) {
                    if (us != null && !SymbolEqualityComparer.Default.Equals(sm.GetEnclosingSymbol(n.SpanStart)?.ContainingType, us)) continue;
                    // the smallest enclosing piece (a tuple, a call, then the statement) that names another type
                    foreach (var up in n.Ancestors()) {
                        foreach (var to in up.DescendantNodes().OfType<TypeOfExpressionSyntax>()) {
                            var t = sm.GetTypeInfo(to.Type).Type;
                            if (t != null && !SymbolEqualityComparer.Default.Equals(t, us)) return t;
                        }
                        if (up is StatementSyntax) break;
                    }
                }
            }
            return null;
        }
    }
}

// Last, before the files are written: in $"{x}" a ':' starts the format, so a hole holding global:: (from any
// pass) needs parentheses to read back as the same code.
sealed class InterpolationColons : CSharpSyntaxRewriter {
    public static int Wrapped;
    public override SyntaxNode VisitInterpolation(InterpolationSyntax node) {
        var n = (InterpolationSyntax)base.VisitInterpolation(node)!;
        if (n.Expression is ParenthesizedExpressionSyntax || !n.Expression.DescendantTokens().Any(t => t.IsKind(SyntaxKind.ColonColonToken))) return n;
        Wrapped++;
        return n.WithExpression(ParenthesizedExpression(n.Expression.WithoutTrivia()));
    }
}
