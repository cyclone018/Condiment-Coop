// Pass 6: driven by the compiler. Compile, read each error, and where it's one of the known .NET-vs-IL2CPP
// mismatches, rewrite the expression it points at with the bridge from compat/Il2CppBridge.cs. Repeat until a
// round fixes nothing (fixing one spot often exposes the next).
//   System.Type -> Il2CppSystem.Type                Il2CppType.From(x)
//   .NET sequence -> IL2CPP List/IEnumerable/...    CoopIl2Cpp.ToIl2CppList(x) ...
//   IL2CPP collection -> .NET (LINQ, foreach, List) CoopIl2Cpp.Managed(x) / ToManagedList(x)
//   method group / lambda -> IL2CPP delegate        CoopDelegates.Of<D>((Action<..>)x)   (also += / -=)
//   IL2CPP class -> another (a game interface)      x.Cast<T>()  /  `is T t` -> x.TryCast<T>() is T t
//   StartCoroutine(IEnumerator)                     CoroutineCompat.StartCoroutine(this, x)
//   using (IL2CPP disposable)                       using (CoopIl2Cpp.Disposer(x))
//   constants the wrappers lack (Mathf.PI ...)      from coop_port/members.txt
//   optional parameters the wrappers made required  defaults from coop_port/members.txt
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

static class Fix {
    static readonly SymbolDisplayFormat FQ = SymbolDisplayFormat.FullyQualifiedFormat;
    static string Q(ITypeSymbol t) => t.ToDisplayString(FQ);

    // members.txt:  Type.Member = expression        (missing static members)
    //               Type.Method(param) = default    (defaults the wrappers dropped)
    static Dictionary<string, string> members = new(), defaults = new();
    public static void LoadMembers(string path) {
        if (!File.Exists(path)) return;
        foreach (var raw in File.ReadAllLines(path)) {
            var l = raw.Trim();
            if (l.Length == 0 || l.StartsWith('#')) continue;
            int eq = l.IndexOf(" = ", StringComparison.Ordinal);
            if (eq < 0) continue;
            var k = l[..eq].Trim(); var v = l[(eq + 3)..].Trim();
            (k.Contains('(') ? defaults : members)[k] = v;
        }
    }

    public static readonly Dictionary<string, int> Applied = new();
    static void Count(string rule) => Applied[rule] = Applied.GetValueOrDefault(rule) + 1;

    public static List<SyntaxTree> Run(List<SyntaxTree> trees, Func<List<SyntaxTree>, CSharpCompilation> compile, CSharpParseOptions opts, int rounds = 10) {
        for (int round = 1; round <= rounds; round++) {
            var comp = compile(trees);
            var ours = trees.ToHashSet();
            var diags = comp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error && d.Location.SourceTree != null && ours.Contains(d.Location.SourceTree)).ToList();
            int fixedNow = 0;
            var next = new List<SyntaxTree>();
            foreach (var t in trees) {
                var model = comp.GetSemanticModel(t);
                var root = t.GetRoot();
                var edits = new List<(SyntaxNode node, SyntaxNode with)>();
                foreach (var d in diags.Where(d => d.Location.SourceTree == t)) {
                    try {
                        var e = Rule(d, root, model);
                        if (e is { } x && !edits.Any(o => o.node.Span.OverlapsWith(x.node.Span) || o.node.Span.Contains(x.node.Span) || x.node.Span.Contains(o.node.Span)))
                            edits.Add(x);
                    } catch (Exception ex) { Console.WriteLine($"  fix rule failed at {d.Location.GetLineSpan()}: {ex.Message}"); }
                }
                if (edits.Count > 0) {
                    var map = edits.ToDictionary(e => e.node, e => e.with);
                    root = root.ReplaceNodes(map.Keys, (o, _) => map[o].WithTriviaFrom(o));
                    fixedNow += edits.Count;
                    next.Add(CSharpSyntaxTree.ParseText(new InterpolationColons().Visit(root)!.ToFullString(), opts, t.FilePath));
                } else next.Add(t);
            }
            Console.WriteLine($"  fix round {round}: {diags.Count} errors, {fixedNow} fixed");
            trees = next;
            if (fixedNow == 0) break;
        }
        return trees;
    }

    static bool IsIl2Cpp(ITypeSymbol t) {
        for (var b = t; b != null; b = b.BaseType)
            if (b.Name == "Il2CppObjectBase" && b.ContainingNamespace?.ToDisplayString() == "Il2CppInterop.Runtime.InteropTypes") return true;
        return false;
    }
    static bool InNs(ITypeSymbol t, string ns) => t?.ContainingNamespace?.ToDisplayString() == ns;
    static bool IsIl2CppCollection(ITypeSymbol t) => t != null && (InNs(t, "Il2CppSystem.Collections.Generic") || InNs(t, "Il2CppSystem.Collections.ObjectModel") ||
        InNs(t, "Il2CppInterop.Runtime.InteropTypes.Arrays") ||
        t.ContainingType != null && InNs(t.ContainingType, "Il2CppSystem.Collections.Generic"));
    static bool IsIl2CppDelegate(ITypeSymbol t) {
        for (var b = t?.BaseType; b != null; b = b.BaseType) if (b.ToDisplayString() == "Il2CppSystem.MulticastDelegate") return true;
        return false;
    }
    /// System.Action<..> / System.Func<..> with an IL2CPP delegate's Invoke signature
    static string ManagedDelegate(INamedTypeSymbol il) {
        var inv = il.GetMembers("Invoke").OfType<IMethodSymbol>().FirstOrDefault();
        if (inv == null) return null;
        if (inv.Parameters.Any(p => p.RefKind != RefKind.None)) return RefDelegate(inv);
        var ps = inv.Parameters.Select(p => Q(p.Type)).ToList();
        if (inv.ReturnsVoid) return ps.Count == 0 ? "global::System.Action" : $"global::System.Action<{string.Join(", ", ps)}>";
        ps.Add(Q(inv.ReturnType));
        return $"global::System.Func<{string.Join(", ", ps)}>";
    }
    // delegates with ref / out parameters have no System.Action form: one is declared per signature
    public static readonly SortedDictionary<string, string> RefDelegates = new(StringComparer.Ordinal);
    static string RefDelegate(IMethodSymbol inv) {
        string Mod(IParameterSymbol p) => p.RefKind switch { RefKind.Ref => "ref ", RefKind.Out => "out ", RefKind.In => "in ", _ => "" };
        var sig = $"{(inv.ReturnsVoid ? "void" : Q(inv.ReturnType))} ({string.Join(", ", inv.Parameters.Select((p, i) => $"{Mod(p)}{Q(p.Type)} a{i}"))})";
        if (!RefDelegates.TryGetValue(sig, out var name)) RefDelegates[sig] = name = "CoopRefDelegate" + RefDelegates.Count;
        return "global::" + name;
    }
    public static string RefDelegateFile() => "// Written by the converter (Passes/Fix.cs): .NET forms of IL2CPP delegates with ref / out parameters.\n" +
        string.Concat(RefDelegates.Select(k => { int sp = k.Key.IndexOf(' '); return $"public delegate {k.Key[..sp]} {k.Value}{k.Key[(sp + 1)..]};\n"; }));

    static ExpressionSyntax E(string s) => ParseExpression(s);
    static string Txt(SyntaxNode n) => n.WithoutTrivia().ToFullString();

    // the expression a diagnostic points at (innermost expression covering the span)
    static ExpressionSyntax At(SyntaxNode root, Diagnostic d) {
        var n = root.FindNode(d.Location.SourceSpan, getInnermostNodeForTie: true);
        if (n is ArgumentSyntax a) return a.Expression;
        while (n != null && n is not ExpressionSyntax) n = n.Parent;
        return n as ExpressionSyntax;
    }

    static (SyntaxNode node, SyntaxNode with)? Rule(Diagnostic d, SyntaxNode root, SemanticModel model) {
        if (d.Id is "CS1501" or "CS0411" or "CS7036" or "CS1503" or "CS1061" or "CS1929" && Call(d, root, model) is { } call) return call;
        if (d.Id is "CS0149" or "CS1955" && Invoke(d, root, model) is { } invk) return invk;
        if (d.Id is "CS0117" or "CS1061" && Event(d, root, model) is { } ev) return ev;
        switch (d.Id) {
            case "CS1503": case "CS0029": case "CS0266": case "CS1660": case "CS0428": {
                var x = At(root, d); if (x == null) return null;
                var from = model.GetTypeInfo(x).Type;
                var to = model.GetTypeInfo(x).ConvertedType;
                // the parameter type, for argument errors
                if (x.Parent is ArgumentSyntax arg && arg.Parent is ArgumentListSyntax al && al.Parent is InvocationExpressionSyntax or ObjectCreationExpressionSyntax) {
                    var target = Target(d);
                    if (target != null) to = Resolve(model, x, target) ?? to;
                    // StartCoroutine(IEnumerator) picked the string overload
                    if (al.Parent is InvocationExpressionSyntax inv && Name(inv) == "StartCoroutine" && from?.ToDisplayString() == "System.Collections.IEnumerator") {
                        var recv = inv.Expression is MemberAccessExpressionSyntax ma ? Txt(ma.Expression) : "this";
                        Count("coroutine");
                        return (inv, E($"global::CoroutineCompat.StartCoroutine({recv}, {Txt(x)})"));
                    }
                }
                if ((to == null || to is IErrorTypeSymbol || d.Id == "CS1660") && ParamType(model, x) is { } pt0) to = pt0;
                if ((to == null || to is IErrorTypeSymbol) && Target(d) is { } tg) to = Resolve(model, x, tg) ?? to;
                if (to == null || SymbolEqualityComparer.Default.Equals(from, to) && d.Id != "CS1660" && d.Id != "CS0428") return null;
                var conv = Convert(x, from, to, model);
                return conv == null ? null : (x, conv);
            }
            case "CS0019": {   // a.Ev += Handler   (IL2CPP delegate and a method group / lambda)
                var n = root.FindNode(d.Location.SourceSpan);
                if (n.AncestorsAndSelf().OfType<BinaryExpressionSyntax>().FirstOrDefault() is { } be) {
                    foreach (var side in new[] { be.Left, be.Right }) {
                        var st0 = model.GetTypeInfo(side).Type;
                        // Unity.Collections.FixedString*Bytes compared with a string: its text
                        if ((be.IsKind(SyntaxKind.EqualsExpression) || be.IsKind(SyntaxKind.NotEqualsExpression)) && st0?.Name.StartsWith("FixedString") == true && st0.IsValueType) {
                            Count("fixed string"); return (side, E($"global::CoopUnity.Text({Txt(side)})"));
                        }
                        // BepInEx 6's PluginInfo.Instance (object) tested as a bool
                        if ((be.IsKind(SyntaxKind.LogicalAndExpression) || be.IsKind(SyntaxKind.LogicalOrExpression)) && st0?.SpecialType == SpecialType.System_Object) {
                            Count("alive"); return (side, E($"global::CoopCompat.Alive({Txt(side)})"));
                        }
                    }
                    // il2cppList ?? managedList
                    if (be.IsKind(SyntaxKind.CoalesceExpression) && model.GetTypeInfo(be.Left).Type is { } clt && IsIl2CppCollection(clt) &&
                        model.GetTypeInfo(be.Right).Type is { } crt && !IsIl2CppCollection(crt)) {
                        Count("??");
                        var f = crt.Name == "List" && clt.Name == "List" ? "ToManagedListOrNull" : "ManagedOrNull";
                        return (be.Left, E($"global::CoopIl2Cpp.{f}({Txt(be.Left)})"));
                    }
                    // x.Count where the IL2CPP collection has no Count property (read-only interfaces)
                    foreach (var side in new[] { be.Left, be.Right })
                        if (side is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Count" } cm && model.GetTypeInfo(cm.Expression).Type is { } cct && IsIl2CppCollection(cct)) {
                            Count("Count"); return (side, E($"global::System.Linq.Enumerable.Count(global::CoopIl2Cpp.Managed({Txt(cm.Expression)}))"));
                        }
                }
                var ae = n.AncestorsAndSelf().OfType<AssignmentExpressionSyntax>().FirstOrDefault();
                if (ae == null || !(ae.IsKind(SyntaxKind.AddAssignmentExpression) || ae.IsKind(SyntaxKind.SubtractAssignmentExpression))) return null;
                if (model.GetTypeInfo(ae.Left).Type is not INamedTypeSymbol lt || !IsIl2CppDelegate(lt)) return null;
                if (model.GetTypeInfo(ae.Right).Type is INamedTypeSymbol rt0 && IsIl2CppDelegate(rt0)) {
                    bool plus = ae.IsKind(SyntaxKind.AddAssignmentExpression);
                    // an event: its add_/remove_ method (on the type or a base)
                    if (ae.Left is MemberAccessExpressionSyntax lma && model.GetTypeInfo(lma.Expression).Type is { } et) {
                        var acc = (plus ? "add_" : "remove_") + lma.Name.Identifier.ValueText;
                        for (var b = et; b != null; b = b.BaseType)
                            if (b.GetMembers(acc).OfType<IMethodSymbol>().Any(m => m.Parameters.Length == 1)) {
                                Count("event"); return (ae, E($"{Txt(lma.Expression)}.{acc}({Txt(ae.Right)})"));
                            }
                    }
                    Count("delegate combine");
                    return (ae, E($"{Txt(ae.Left)} = global::Il2CppSystem.Delegate.{(plus ? "Combine" : "Remove")}({Txt(ae.Left)}, {Txt(ae.Right)})?.Cast<{Q(lt)}>()"));
                }
                var md = ManagedDelegate(lt); if (md == null) return null;
                Count("delegate +=");
                return (ae.Right, E($"global::CoopDelegates.Of<{Q(lt)}>(({md})({Txt(ae.Right)}))"));
            }
            case "CS1061": case "CS1929": case "CS0411": case "CS1936": {   // LINQ on an IL2CPP collection
                var n = root.FindNode(d.Location.SourceSpan);
                var ma = n.AncestorsAndSelf().OfType<MemberAccessExpressionSyntax>().FirstOrDefault();
                ExpressionSyntax recv = ma?.Expression;
                if (d.Id == "CS0411" && n.AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstOrDefault() is { } invL) {
                    foreach (var a in invL.ArgumentList.Arguments)
                        if (a.Expression is SimpleLambdaExpressionSyntax { ExpressionBody: { } body } &&
                            model.GetTypeInfo(body).Type is { } bt && IsIl2CppCollection(bt)) {
                            Count("linq lambda"); return (body, E($"global::CoopIl2Cpp.Managed({Txt(body)})"));
                        }
                }
                if (d.Id == "CS0411" && n.AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstOrDefault() is { } inv0) {
                    // Enumerable.Single(list, ...) as a static call: the first argument
                    if (inv0.ArgumentList.Arguments.Count > 0 && model.GetTypeInfo(inv0.ArgumentList.Arguments[0].Expression).Type is { } a0 && IsIl2CppCollection(a0)) {
                        var x0 = inv0.ArgumentList.Arguments[0].Expression;
                        // System.Array.Find / Exists / IndexOf ...: a .NET array
                        if (inv0.Expression is MemberAccessExpressionSyntax { Expression: var ae } && model.GetSymbolInfo(ae).Symbol is INamedTypeSymbol { SpecialType: SpecialType.System_Array }) {
                            Count("array"); return (x0, E($"global::System.Linq.Enumerable.ToArray(global::CoopIl2Cpp.Managed({Txt(x0)}))"));
                        }
                        Count("linq"); return (x0, E($"global::CoopIl2Cpp.Managed({Txt(x0)})"));
                    }
                    recv = (inv0.Expression as MemberAccessExpressionSyntax)?.Expression;
                }
                if (recv == null) return null;
                // list.Cast<T>().Concat(...): the wrapper's own Cast<T> (a pointer cast) took the LINQ call
                if (recv is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name: GenericNameSyntax { Identifier.ValueText: "Cast" or "TryCast" } cg } cma } &&
                    model.GetTypeInfo(cma.Expression).Type is { } ct && IsIl2CppCollection(ct)) {
                    Count("linq cast");
                    return (recv, E($"global::System.Linq.Enumerable.Cast<{cg.TypeArgumentList.Arguments[0]}>(global::CoopIl2Cpp.Managed({Txt(cma.Expression)}))"));
                }
                var rt = model.GetTypeInfo(recv).Type;
                if (rt != null && IsIl2CppCollection(rt)) { Count("linq"); return (recv, E($"global::CoopIl2Cpp.Managed({Txt(recv)})")); }
                if (d.Id == "CS1061" && rt != null) return Member(recv, ma, rt);
                return null;
            }
            case "CS1620": {   // a ref argument that is a property (a game field): through a local
                var n = root.FindNode(d.Location.SourceSpan);
                var arg = n.AncestorsAndSelf().OfType<ArgumentSyntax>().FirstOrDefault();
                var st = arg?.Ancestors().OfType<StatementSyntax>().FirstOrDefault();
                if (arg == null || st == null || st.Parent is not BlockSyntax || arg.RefKindKeyword != default) return null;
                if (model.GetTypeInfo(arg.Expression).Type is not { } at) return null;
                Count("ref temp");
                var tmp = "__ref" + arg.SpanStart;
                var withRef = st.ReplaceNode(arg, Argument(IdentifierName(tmp)).WithRefKindKeyword(Token(SyntaxKind.RefKeyword).WithTrailingTrivia(Space)));
                return (st, Block(ParseStatement($"var {tmp} = {Txt(arg.Expression)};"), withRef.WithoutLeadingTrivia()).WithTriviaFrom(st));
            }
                        case "CS0023": {   // !x where x is an object (BepInEx 6's PluginInfo.Instance)
                var n = root.FindNode(d.Location.SourceSpan);
                var pu = n.AncestorsAndSelf().OfType<PrefixUnaryExpressionSyntax>().FirstOrDefault(u => u.IsKind(SyntaxKind.LogicalNotExpression));
                if (pu == null || model.GetTypeInfo(pu.Operand).Type?.SpecialType != SpecialType.System_Object) return null;
                Count("alive"); return (pu.Operand, E($"global::CoopCompat.Alive({Txt(pu.Operand)})"));
            }
            case "CS0039": {   // x as T between IL2CPP classes (interfaces are classes in the wrappers)
                var n = root.FindNode(d.Location.SourceSpan);
                var be = n.AncestorsAndSelf().OfType<BinaryExpressionSyntax>().FirstOrDefault(b => b.IsKind(SyntaxKind.AsExpression));
                if (be == null || be.Right is not TypeSyntax ty) return null;
                if (!Derives(model.GetTypeInfo(be.Left).Type, "Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase")) return null;
                Count("as"); return (be, E($"({Txt(be.Left)})?.TryCast<{ty}>()"));
            }
            case "CS0200": case "CS0154": {   // a property the wrappers kept without its setter / getter
                var n = root.FindNode(d.Location.SourceSpan);
                var ma = n.AncestorsAndSelf().OfType<MemberAccessExpressionSyntax>().FirstOrDefault();
                if (ma == null) return null;
                var t = model.GetTypeInfo(ma.Expression).Type;
                return t == null ? null : Member(ma.Expression, ma, t);
            }
            case "CS0117": {   // static member the wrappers lack
                var n = root.FindNode(d.Location.SourceSpan);
                var ma = n.AncestorsAndSelf().OfType<MemberAccessExpressionSyntax>().FirstOrDefault();
                if (ma == null) return null;
                var t = model.GetTypeInfo(ma.Expression).Type ?? model.GetSymbolInfo(ma.Expression).Symbol as ITypeSymbol;
                if (t is INamedTypeSymbol nt && nt.Name.StartsWith("IEnumerator") && ma.Name.Identifier.ValueText == "MoveNext") return null; // foreach: CS0202
                return t == null ? null : Member(ma.Expression, ma, t);
            }
            case "CS0202": case "CS1579": {   // foreach over an IL2CPP collection
                var n = root.FindNode(d.Location.SourceSpan);
                var fe = n.AncestorsAndSelf().OfType<CommonForEachStatementSyntax>().FirstOrDefault();
                if (fe == null) return null;
                var t = model.GetTypeInfo(fe.Expression).Type;
                if (t == null || !IsIl2CppCollection(t)) return null;
                Count("foreach");
                return (fe.Expression, E($"global::CoopIl2Cpp.Managed({Txt(fe.Expression)})"));
            }
            case "CS8121": {   // x is GridStorage g   (x's static type an IL2CPP class / interface)
                var n = root.FindNode(d.Location.SourceSpan);
                var isp = n.AncestorsAndSelf().OfType<IsPatternExpressionSyntax>().FirstOrDefault();
                if (isp == null) return null;
                var xt = model.GetTypeInfo(isp.Expression).Type;
                var pt = isp.Pattern switch { DeclarationPatternSyntax dp => model.GetTypeInfo(dp.Type).Type, TypePatternSyntax tp => model.GetTypeInfo(tp.Type).Type,
                    ConstantPatternSyntax cp => model.GetTypeInfo(cp.Expression).Type, RecursivePatternSyntax rp when rp.Type != null => model.GetTypeInfo(rp.Type).Type, _ => null };
                if (xt != null && pt != null && IsIl2Cpp(xt) && (!IsIl2Cpp(pt) || pt.IsValueType)) {
                    Count("is typed"); return (isp.Expression, E($"global::CoopIl2Cpp.Typed({Txt(isp.Expression)})"));
                }
                if (xt == null || pt == null || !IsIl2Cpp(xt) || !IsIl2Cpp(pt)) return null;
                Count("is cast");
                return (isp.Expression, E($"({Txt(isp.Expression)})?.TryCast<{Q(pt)}>()"));
            }
            case "CS0155": {   // catch (EventNotFoundException): IL2CPP exceptions reach .NET as Il2CppException
                var cd = root.FindNode(d.Location.SourceSpan).AncestorsAndSelf().OfType<CatchClauseSyntax>().FirstOrDefault();
                if (cd?.Declaration == null || model.GetTypeInfo(cd.Declaration.Type).Type is not { } xt || !IsIl2Cpp(xt)) return null;
                var v = cd.Declaration.Identifier.ValueText; if (v.Length == 0) v = "__il2cppError";
                var test = $"{v}.Message.Contains(\"{xt.Name}\")";
                if (cd.Filter != null) test = $"({test}) && ({cd.Filter.FilterExpression})";
                Count("catch");
                return (cd, cd.WithDeclaration(CatchDeclaration(ParseTypeName("global::Il2CppInterop.Runtime.Il2CppException").WithTrailingTrivia(Space), Identifier(v)).WithTrailingTrivia(Space))
                              .WithFilter(CatchFilterClause(ParseExpression(test)).WithTrailingTrivia(Space)));
            }
            case "CS0172": case "CS0173": {   // c ? il2cppArray : managedArray
                var ce = root.FindNode(d.Location.SourceSpan).AncestorsAndSelf().OfType<ConditionalExpressionSyntax>().FirstOrDefault();
                if (ce == null) return null;
                foreach (var side in new[] { ce.WhenTrue, ce.WhenFalse })
                    if (model.GetTypeInfo(side).Type is { } st1 && IsIl2CppCollection(st1)) {
                        var other = side == ce.WhenTrue ? ce.WhenFalse : ce.WhenTrue;
                        var ot = model.GetTypeInfo(other).Type;
                        Count("?: managed");
                        var f = ot is IArrayTypeSymbol ? "global::System.Linq.Enumerable.ToArray(global::CoopIl2Cpp.Managed({0}))" :
                                ot?.Name == "Dictionary" ? "global::CoopIl2Cpp.ToManaged({0})" :
                                ot?.Name == "List" ? "global::CoopIl2Cpp.ToManagedList({0})" : "global::CoopIl2Cpp.Managed({0})";
                        return (side, E(string.Format(f, Txt(side))));
                    }
                return null;
            }
            case "CS0123": {   // M(Event, object, object[]) given where the IL2CPP delegate passes (Event, Il2CppSystem.Object, Il2CppReferenceArray<Object>)
                var n = root.FindNode(d.Location.SourceSpan, getInnermostNodeForTie: true);
                IMethodSymbol ms = null; ExpressionSyntax x = null;
                foreach (var e in n.DescendantNodesAndSelf().OfType<ExpressionSyntax>().Where(e => e is IdentifierNameSyntax or MemberAccessExpressionSyntax)) {
                    var si = model.GetSymbolInfo(e);
                    if ((si.Symbol ?? si.CandidateSymbols.FirstOrDefault()) is IMethodSymbol m0 && m0.MethodKind == MethodKind.Ordinary) { ms = m0; x = e; break; }
                }
                if (ms == null || ms.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not MethodDeclarationSyntax decl || decl.SyntaxTree != root.SyntaxTree) return null;
                INamedTypeSymbol dt = model.GetTypeInfo(x).ConvertedType as INamedTypeSymbol;
                if (dt?.DelegateInvokeMethod == null)
                    foreach (var a in x.Ancestors()) {
                        if (a is CastExpressionSyntax cst) { dt = model.GetTypeInfo(cst.Type).Type as INamedTypeSymbol; break; }
                        if (a is ObjectCreationExpressionSyntax oc) { dt = model.GetTypeInfo(oc).Type as INamedTypeSymbol; break; }
                    }
                if (dt?.DelegateInvokeMethod is not { } di || di.Parameters.Length != ms.Parameters.Length) return null;
                var ps = decl.ParameterList.Parameters; var pre = new List<string>(); bool changed = false;
                for (int i = 0; i < ps.Count; i++) {
                    var want = di.Parameters[i].Type; var have = ms.Parameters[i].Type;
                    if (SymbolEqualityComparer.Default.Equals(want, have) || !IsIl2Cpp(want) || IsIl2Cpp(have)) continue;
                    var name = ps[i].Identifier.ValueText;
                    ps = ps.Replace(ps[i], ps[i].WithType(ParseTypeName(Q(want)).WithTrailingTrivia(Space)).WithIdentifier(Identifier(name + "__il2cpp")));
                    pre.Add($"{have.ToDisplayString(FQ)} {name} = ({have.ToDisplayString(FQ)})global::CoopIl2Cpp.Typed({name}__il2cpp);");
                    changed = true;
                }
                if (!changed) return null;
                var body = decl.Body ?? Block(ms.ReturnsVoid ? ExpressionStatement(decl.ExpressionBody!.Expression) : ReturnStatement(decl.ExpressionBody!.Expression));
                body = body.WithStatements(body.Statements.InsertRange(0, pre.Select(p => ParseStatement(p + "\n"))));
                Count("handler params");
                return (decl, decl.WithParameterList(decl.ParameterList.WithParameters(ps)).WithExpressionBody(null).WithSemicolonToken(default).WithBody(body));
            }
            case "CS0030": {   // (IStorage)x between IL2CPP classes
                var ce = Find<CastExpressionSyntax>(root, d);
                if (ce == null) return null;
                var from = model.GetTypeInfo(ce.Expression).Type; var to = model.GetTypeInfo(ce.Type).Type;
                if (from == null || to == null || !IsIl2Cpp(from) || !IsIl2Cpp(to)) return null;
                Count("cast");
                return (ce, E($"({Txt(ce.Expression)}).Cast<{Q(to)}>()"));
            }
            case "CS1674": {   // using (IL2CPP disposable)
                var n = root.FindNode(d.Location.SourceSpan);
                if (n.AncestorsAndSelf().OfType<UsingStatementSyntax>().FirstOrDefault() is { Expression: { } ux }) {
                    Count("using"); return (ux, E($"global::CoopIl2Cpp.Disposer({Txt(ux)})"));
                }
                // using (var h = x) body  ->  using (CoopIl2Cpp.Hold(x, out var h)) body
                if (n.AncestorsAndSelf().OfType<UsingStatementSyntax>().FirstOrDefault() is { Declaration: { Variables.Count: 1 } ud } us && ud.Variables[0].Initializer != null) {
                    var uv = ud.Variables[0];
                    Count("using");
                    return (us, us.WithDeclaration(null).WithExpression(E($"global::CoopIl2Cpp.Hold({Txt(uv.Initializer.Value)}, out var {uv.Identifier.ValueText})")));
                }
                // using var h = x;  ->  using var h__dispose = CoopIl2Cpp.Hold(x, out var h);   (h keeps its scope)
                var ld = n.AncestorsAndSelf().OfType<LocalDeclarationStatementSyntax>().FirstOrDefault(l => l.UsingKeyword != default);
                if (ld == null || ld.Declaration.Variables.Count != 1 || ld.Declaration.Variables[0].Initializer == null) return null;
                var v = ld.Declaration.Variables[0];
                var name = v.Identifier.ValueText;
                Count("using");
                return (ld, ParseStatement($"using var {name}__dispose = global::CoopIl2Cpp.Hold({Txt(v.Initializer.Value)}, out var {name});"));
            }
            case "CS1729": {   // new Sound(ptr): IL2CPP stripped FMOD's handle constructors; the field is still there
                var n = root.FindNode(d.Location.SourceSpan);
                var oc = n.AncestorsAndSelf().OfType<ObjectCreationExpressionSyntax>().FirstOrDefault();
                if (oc?.ArgumentList?.Arguments.Count != 1 || model.GetTypeInfo(oc).Type is not INamedTypeSymbol st) return null;
                if (!st.GetMembers("handle").OfType<IFieldSymbol>().Any()) return null;
                Count("handle ctor");
                return (oc, E($"new {Q(st)} {{ handle = {Txt(oc.ArgumentList.Arguments[0].Expression)} }}"));
            }
            case "CS7036": {   // a parameter that had a default in Unity
                var n = root.FindNode(d.Location.SourceSpan);
                var inv = n.AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstOrDefault();
                if (inv == null) return null;
                var cands = model.GetSymbolInfo(inv).CandidateSymbols.OfType<IMethodSymbol>().ToList();
                foreach (var m in cands.OrderBy(m => m.Parameters.Length)) {
                    int have = inv.ArgumentList.Arguments.Count;
                    if (m.Parameters.Length < have) continue;
                    var extra = new List<string>();
                    foreach (var p in m.Parameters.Skip(have)) {
                        var key = $"{m.ContainingType.ToDisplayString()}.{m.Name}({p.Name})";
                        if (!defaults.TryGetValue(key, out var v)) { extra = null; break; }
                        extra.Add(v);
                    }
                    if (extra == null) continue;
                    Count("default args");
                    var args = inv.ArgumentList.Arguments.Select(a => a.ToFullString()).Concat(extra);
                    return (inv.ArgumentList, ParseArgumentList("(" + string.Join(", ", args) + ")"));
                }
                Console.WriteLine($"  no defaults for {cands.FirstOrDefault()} at {d.Location.GetLineSpan().Path.Split('/').Last()}:{d.Location.GetLineSpan().StartLinePosition.Line + 1}");
                return null;
            }
        }
        return null;
    }

    // a missing member from members.txt
    static (SyntaxNode node, SyntaxNode with)? Member(ExpressionSyntax recv, MemberAccessExpressionSyntax ma, ITypeSymbol t) {
        if (ma == null) return null;
        string name = ma.Name.Identifier.ValueText, first = $"{t.ToDisplayString()}.{name}";
        // the value assigned:  x.P = v   ->  "Type.P set" entry
        if (ma.Parent is AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression } asg && asg.Left == ma) {
            if (Lookup(t, name + " set") is not { } sv) { Missing.Add(first + " set"); return null; }
            Count("member table");
            return (asg, E(sv.Replace("$x", Txt(recv)).Replace("$v", "(" + Txt(asg.Right) + ")")));
        }
        if (Lookup(t, name) is not { } v) { Missing.Add(first); return null; }
        Count("member table");
        if (v.Contains("$args") && ma.Parent is InvocationExpressionSyntax inv && inv.Expression == ma)
            return (inv, E(Args(v, inv).Replace("$x", Txt(recv))));
        return (ma, E(v.Replace("$x", "(" + Txt(recv) + ")")));
    }
    // the entry for a member of t or of a type it derives from
    static string Lookup(ITypeSymbol t, string member) {
        for (var b = t; b != null; b = b.BaseType)
            if (members.TryGetValue($"{b.ToDisplayString()}.{member}", out var v)) return v;
        return null;
    }
    static string Args(string v, InvocationExpressionSyntax inv) {
        var gn = (inv.Expression as MemberAccessExpressionSyntax)?.Name as GenericNameSyntax ?? inv.Expression as GenericNameSyntax;
        if (gn != null) v = v.Replace("$T", string.Join(", ", gn.TypeArgumentList.Arguments.Select(a => a.ToString())));
        var args = string.Join(", ", inv.ArgumentList.Arguments.Select(a => a.ToString()));
        return args.Length == 0 ? v.Replace(", $args", "").Replace("$args", "") : v.Replace("$args", args);
    }

    // "Type.M call" entries: overloads the wrappers dropped (a .NET array where they take an IL2CPP one ...)
    static (SyntaxNode node, SyntaxNode with)? Call(Diagnostic d, SyntaxNode root, SemanticModel model) {
        var n = root.FindNode(d.Location.SourceSpan);
        // constructors: "Type.new call"
        foreach (var oc in n.AncestorsAndSelf().OfType<ObjectCreationExpressionSyntax>()) {
            if (oc.ArgumentList == null || model.GetTypeInfo(oc).Type is not { } ot) continue;
            if (!members.TryGetValue($"{ot.ToDisplayString()}.new call", out var cv)) continue;
            Count("member call");
            return (oc, E(cv.Replace("$args", string.Join(", ", oc.ArgumentList.Arguments.Select(a => a.ToString())))));
        }
        foreach (var inv in n.AncestorsAndSelf().OfType<InvocationExpressionSyntax>()) {
            if (inv.Expression is not MemberAccessExpressionSyntax ma) continue;
            var t = model.GetTypeInfo(ma.Expression).Type ?? model.GetSymbolInfo(ma.Expression).Symbol as ITypeSymbol;
            if (t == null) continue;
            if (Lookup(t, ma.Name.Identifier.ValueText + " call") is not { } v) continue;
            Count("member call");
            return (inv, E(Args(v, inv).Replace("$x", Txt(ma.Expression))));
        }
        return null;
    }

    // f(x) where f is an IL2CPP delegate (a class in the wrappers): f.Invoke(x)
    static (SyntaxNode node, SyntaxNode with)? Invoke(Diagnostic d, SyntaxNode root, SemanticModel model) {
        var n = root.FindNode(d.Location.SourceSpan);
        var inv = n.AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstOrDefault(i => i.Expression.Span.Contains(d.Location.SourceSpan) || d.Location.SourceSpan.Contains(i.Expression.Span));
        if (inv == null) return null;
        var sym = model.GetSymbolInfo(inv.Expression); var ms0 = sym.Symbol ?? sym.CandidateSymbols.FirstOrDefault();
        var t = model.GetTypeInfo(inv.Expression).Type as INamedTypeSymbol ?? (ms0 switch { IFieldSymbol f => f.Type, IPropertySymbol p => p.Type, ILocalSymbol l => l.Type, _ => null }) as INamedTypeSymbol;
        if (t == null || !IsIl2CppDelegate(t)) return null;
        Count("delegate invoke");
        return (inv.Expression, E($"({Txt(inv.Expression)}).Invoke"));
    }

    // Static C# events come out of the wrappers as add_E / remove_E methods only.
    static (SyntaxNode node, SyntaxNode with)? Event(Diagnostic d, SyntaxNode root, SemanticModel model) {
        var n = root.FindNode(d.Location.SourceSpan);
        var ma = n.AncestorsAndSelf().OfType<MemberAccessExpressionSyntax>().FirstOrDefault();
        if (ma?.Parent is not AssignmentExpressionSyntax asg || asg.Left != ma) return null;
        bool add = asg.IsKind(SyntaxKind.AddAssignmentExpression);
        if (!add && !asg.IsKind(SyntaxKind.SubtractAssignmentExpression)) return null;
        var t = model.GetTypeInfo(ma.Expression).Type ?? model.GetSymbolInfo(ma.Expression).Symbol as ITypeSymbol;
        var accessor = (add ? "add_" : "remove_") + ma.Name.Identifier.ValueText;
        if (t?.GetMembers(accessor).OfType<IMethodSymbol>().FirstOrDefault(m => m.Parameters.Length == 1) is not { } m) return null;
        Count("event");
        // the delegate conversion is the next round's CS1503
        return (asg, E($"{Txt(ma.Expression)}.{accessor}({Txt(asg.Right)})"));
    }
    public static readonly SortedSet<string> Missing = new(StringComparer.Ordinal);

    static T Find<T>(SyntaxNode root, Diagnostic d) where T : SyntaxNode {
        var n = root.FindNode(d.Location.SourceSpan, getInnermostNodeForTie: true);
        return n.DescendantNodesAndSelf().OfType<T>().FirstOrDefault(x => x.Span.Contains(d.Location.SourceSpan) || d.Location.SourceSpan.Contains(x.Span))
            ?? n.AncestorsAndSelf().OfType<T>().FirstOrDefault();
    }
    // the parameter type a lambda / method group argument goes to (from the call's candidates)
    static ITypeSymbol ParamType(SemanticModel model, ExpressionSyntax x) {
        if (x.Parent is not ArgumentSyntax arg || arg.Parent is not ArgumentListSyntax al) return null;
        int i = al.Arguments.IndexOf(arg);
        var info = model.GetSymbolInfo(al.Parent);
        foreach (var m in (info.Symbol != null ? new[] { info.Symbol } : info.CandidateSymbols.ToArray()).OfType<IMethodSymbol>())
            if (i < m.Parameters.Length && m.Parameters[i].Type is INamedTypeSymbol t && IsIl2CppDelegate(t)) return t;
        return null;
    }

    static bool Derives(ITypeSymbol t, string baseName) {
        for (var b = t; b != null; b = b.BaseType) if (b.ToDisplayString() == baseName) return true;
        return false;
    }

    static string Name(InvocationExpressionSyntax inv) => inv.Expression switch {
        MemberAccessExpressionSyntax m => m.Name.Identifier.ValueText, IdentifierNameSyntax i => i.Identifier.ValueText, _ => null };

    // "cannot convert from 'A' to 'B'": B
    static string Target(Diagnostic d) {
        var msg = d.GetMessage();
        // "cannot convert from 'A' to 'B'" or "Cannot convert lambda expression to type 'B' because ..."
        int i = msg.LastIndexOf(" to type '", StringComparison.Ordinal);
        if (i >= 0) { var rest = msg[(i + 10)..]; return rest[..rest.IndexOf('\'')]; }
        i = msg.LastIndexOf(" to '", StringComparison.Ordinal);
        return i < 0 ? null : msg[(i + 5)..].TrimEnd('\'', '.').TrimEnd('\'');
    }
    static ITypeSymbol Resolve(SemanticModel model, SyntaxNode at, string display) {
        try {
            var t = model.GetSpeculativeTypeInfo(at.SpanStart, ParseTypeName(display.TrimEnd('?')), SpeculativeBindingOption.BindAsTypeOrNamespace).Type;
            return t is IErrorTypeSymbol ? null : t;
        } catch { return null; }
    }

    static ExpressionSyntax Convert(ExpressionSyntax x, ITypeSymbol from, ITypeSymbol to, SemanticModel model) {
        var s = Txt(x);
        var tn = to.ToDisplayString();
        // delegates
        if (to is INamedTypeSymbol dt && IsIl2CppDelegate(dt) && (from == null || from.TypeKind == TypeKind.Delegate)) {
            var md = ManagedDelegate(dt); if (md == null) return null;
            Count("delegate");
            return E($"global::CoopDelegates.Of<{Q(dt)}>(({md})({s}))");
        }
        if (from == null) return null;
        var fn = from.ToDisplayString();
        if (to is INamedTypeSymbol nl && nl.Name == "Nullable" && InNs(nl, "Il2CppSystem") && SymbolEqualityComparer.Default.Equals(nl.TypeArguments[0], from)) {
            Count("nullable"); return E($"new {Q(nl)}({s})");
        }
        if (from is IArrayTypeSymbol { ElementType: INamedTypeSymbol { IsTupleType: true } } && to is INamedTypeSymbol { Name: "Il2CppReferenceArray" } tra) {
            Count("tuple array"); return E($"global::CoopIl2Cpp.Tuples({s})");
        }
        if (fn == "System.Type" && to is INamedTypeSymbol { Name: "Il2CppReferenceArray" } tya && tya.TypeArguments[0].ToDisplayString() == "Il2CppSystem.Type") {
            Count("type"); return E($"new {Q(tya)}(new global::Il2CppSystem.Type[] {{ global::Il2CppInterop.Runtime.Il2CppType.From({s}) }})");
        }
        if (from is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Object } && to is INamedTypeSymbol { Name: "Il2CppReferenceArray" } oa && oa.TypeArguments[0].ToDisplayString() == "Il2CppSystem.Object") {
            Count("object array"); return E($"global::CoopIl2Cpp.Objects({s})");
        }
        if (from is INamedTypeSymbol fdel && IsIl2CppDelegate(fdel) && to is INamedTypeSymbol { TypeKind: TypeKind.Delegate } mdel) {
            var inv = mdel.DelegateInvokeMethod;
            if (inv != null) {
                var ps = string.Join(", ", inv.Parameters.Select((p, i) => "a" + i));
                Count("delegate to managed");
                return E($"(({Q(mdel)})(({ps}) => ({s})?.Invoke({ps})))");
            }
        }
        if (from.SpecialType == SpecialType.System_String && to.SpecialType == SpecialType.System_Int32 &&
            x.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax pma } } } &&
            model.GetTypeInfo(pma.Expression).Type is { } pt && InNs(pt, "UnityEngine") && pt.Name is "Material" or "MaterialPropertyBlock" or "Shader" or "ComputeShader") {
            Count("property id"); return E($"global::UnityEngine.Shader.PropertyToID({s})");
        }
        if (tn == "System.IDisposable" && Derives(from, "Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase")) {
            Count("disposable"); return E($"global::CoopIl2Cpp.Disposer({s})");
        }
        // list.Cast<T>() meant as LINQ, bound to the wrapper's pointer cast
        if (x is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name: GenericNameSyntax { Identifier.ValueText: "Cast" } cg, Expression: var cx } } &&
            IsIl2CppCollection(model.GetTypeInfo(cx).Type) && to.Name == "IEnumerable") {
            Count("linq cast");
            return E($"global::System.Linq.Enumerable.Cast<{cg.TypeArgumentList.Arguments[0]}>(global::CoopIl2Cpp.Managed({Txt(cx)}))");
        }
        if (fn.StartsWith("System.Globalization.") && to.ToDisplayString() == "Il2CppSystem.IFormatProvider") {
            Count("format provider"); return E("global::Il2CppSystem.Globalization.CultureInfo.InvariantCulture.Cast<global::Il2CppSystem.IFormatProvider>()");
        }
        if (fn == "Il2CppSystem.Random" && to.ToDisplayString() == "System.Random") { Count("random"); return E($"global::CoopIl2Cpp.Random({s})"); }
        // object (BepInEx 6's PluginInfo.Instance ...) where a class is wanted
        if (from.SpecialType == SpecialType.System_Object && to.IsReferenceType && to.TypeKind == TypeKind.Class) {
            Count("as class"); return E($"({s} as {Q(to)})");
        }
        if (from.SpecialType == SpecialType.System_Object && to.SpecialType == SpecialType.System_Boolean) {
            Count("alive"); return E($"global::CoopCompat.Alive({s})");
        }
        if (fn == "System.Type" && tn == "Il2CppSystem.Type") { Count("type"); return E($"global::Il2CppInterop.Runtime.Il2CppType.From({s})"); }
        if (fn == "System.Exception" || from.BaseType?.ToDisplayString() == "System.Exception" && tn == "Il2CppSystem.Exception") { Count("exception"); return E($"global::CoopIl2Cpp.Exception({s})"); }
        if (tn == "Il2CppSystem.Object" && !IsIl2Cpp(from)) { Count("box"); return E($"global::CoopIl2Cpp.Box({s})"); }
        if (tn == "string" && IsIl2Cpp(from) && fn == "Il2CppSystem.String") { Count("string"); return E($"(string)({s})"); }
        // collections
        if (to is INamedTypeSymbol tt && IsIl2CppCollection(tt) && !IsIl2CppCollection(from)) {
            string elem = tt.TypeArguments.Length == 1 ? Q(tt.TypeArguments[0]) : null;
            if (elem == null) return null;
            var fn2 = tt.Name switch { "List" => "ToIl2CppList", "IEnumerable" or "ICollection" or "IList" => "ToIl2CppEnumerable", "IReadOnlyList" or "IReadOnlyCollection" => "ToIl2CppReadOnlyList", "HashSet" => "ToIl2CppHashSet", _ => null };
            if (fn2 == null) return null;
            Count("to il2cpp collection");
            var conv = $"global::CoopIl2Cpp.{fn2}<{elem}>({s})";
            if (tt.Name is "ICollection" or "IList") conv += $".Cast<{Q(tt)}>()";
            return E(conv);
        }
        if (IsIl2CppCollection(from) && IsIl2CppCollection(to) && to is INamedTypeSymbol t2 && t2.Name == "IEnumerable") {
            Count("as il2cpp enumerable"); return E($"({s}).Cast<{Q(to)}>()");
        }
        if (IsIl2CppCollection(from) && !IsIl2CppCollection(to) && to is INamedTypeSymbol mt && mt.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic") {
            Count("to managed collection");
            if (mt.Name == "List" && from.Name == "List") return E($"global::CoopIl2Cpp.ToManagedList({s})");
            if (mt.Name == "List") return E($"global::System.Linq.Enumerable.ToList(global::CoopIl2Cpp.Managed({s}))");
            if (mt.Name == "HashSet") return E($"new {Q(mt)}(global::CoopIl2Cpp.Managed({s}))");
            return E($"global::CoopIl2Cpp.Managed({s})");
        }
        // game interfaces (classes in the wrappers)
        if (IsIl2Cpp(from) && IsIl2Cpp(to) && !IsIl2CppDelegate(to)) { Count("cast"); return E($"({s}).Cast<{Q(to)}>()"); }
        // managed array -> Il2Cpp array
        if (from is IArrayTypeSymbol at && to is INamedTypeSymbol ra && ra.Name is "Il2CppReferenceArray" or "Il2CppStructArray" &&
            SymbolEqualityComparer.Default.Equals(at.ElementType, ra.TypeArguments[0])) { Count("array"); return E($"new {Q(ra)}({s})"); }
        return null;
    }
}
