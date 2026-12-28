// Pass 2 (semantic): RETUBED-Coop's own MonoBehaviours become IL2CPP-injected classes.
//  - constructors: (IntPtr ptr) : base(ptr) for objects IL2CPP makes (AddComponent), and a parameterless one that
//    asks the injector for a new object;
//  - game interfaces: in the wrappers they're classes, so they come off the base list and go to CoopInterfaces
//    (registered with the type); explicit implementations (void IGetHit.Hit) become public methods.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

static class Injected {
    public static readonly List<(string type, List<string> ifaces)> Interfaces = new();

    static bool IsIl2Cpp(ITypeSymbol t) {
        for (var b = t; b != null; b = b.BaseType)
            if (b.Name == "Il2CppObjectBase" && b.ContainingNamespace?.ToDisplayString() == "Il2CppInterop.Runtime.InteropTypes") return true;
        return false;
    }
    // a wrapper class standing for an IL2CPP interface (Il2CppInterop keeps no interface flag; the type is abstract-free,
    // derives straight from Il2CppObjectBase / Il2CppSystem.Object and the game declares it as an interface)
    static bool IsGameType(ITypeSymbol t) => t.ContainingAssembly != null && t.ContainingAssembly.Name.StartsWith("Il2Cpp") ||
        t.ContainingAssembly?.Name.StartsWith("Unity") == true;

    // a game interface: its wrapper derives straight from Il2CppObjectBase (classes derive from Il2CppSystem.Object)
    static bool IsInterface(ITypeSymbol t) => t.TypeKind == TypeKind.Class && IsGameType(t) && t.ToDisplayString() != "Il2CppSystem.Object" &&
        t.BaseType is { Name: "Il2CppObjectBase" } b && b.ContainingNamespace?.ToDisplayString() == "Il2CppInterop.Runtime.InteropTypes";

    public sealed class Rewriter(SemanticModel model) : CSharpSyntaxRewriter {
        public override SyntaxNode VisitClassDeclaration(ClassDeclarationSyntax node) {
            var sym = model.GetDeclaredSymbol(node);
            var n = (ClassDeclarationSyntax)base.VisitClassDeclaration(node);
            if (sym == null || !IsIl2Cpp(sym) || n.BaseList == null) return n;

            // 1. base list: the first entry is the base class; later Il2Cpp classes were interfaces in the game
            var keep = new List<BaseTypeSyntax>(); var moved = new List<string>();
            for (int i = 0; i < node.BaseList.Types.Count; i++) {
                var bt = model.GetTypeInfo(node.BaseList.Types[i].Type).Type;
                if (i > 0 && bt != null && bt.TypeKind == TypeKind.Class && IsGameType(bt)) moved.Add(bt.ToDisplayString());
                // a plain class implementing a game interface (RemoteTarget : IAIWrite): an IL2CPP object of its own
                else if (i == 0 && bt != null && IsInterface(bt)) {
                    moved.Add(bt.ToDisplayString());
                    keep.Add(SimpleBaseType(ParseTypeName("global::Il2CppSystem.Object")).WithTriviaFrom(n.BaseList.Types[i]));
                }
                else keep.Add(n.BaseList.Types[i]);
            }
            if (moved.Count > 0) {
                Interfaces.Add((Meta(sym), moved));
                n = n.WithBaseList(n.BaseList.WithTypes(SeparatedList(keep)));
            }
            // 2. explicit implementations of those -> public methods / properties
            var members = n.Members.Select(m => m switch {
                MethodDeclarationSyntax md when md.ExplicitInterfaceSpecifier != null && moved.Any(x => x.EndsWith(md.ExplicitInterfaceSpecifier.Name.ToString().Split('.').Last())) =>
                    md.WithExplicitInterfaceSpecifier(null).WithModifiers(TokenList(Token(SyntaxKind.PublicKeyword).WithTrailingTrivia(Space)))
                      .WithLeadingTrivia(md.GetLeadingTrivia()),
                PropertyDeclarationSyntax pd when pd.ExplicitInterfaceSpecifier != null && moved.Any(x => x.EndsWith(pd.ExplicitInterfaceSpecifier.Name.ToString().Split('.').Last())) =>
                    pd.WithExplicitInterfaceSpecifier(null).WithModifiers(TokenList(Token(SyntaxKind.PublicKeyword).WithTrailingTrivia(Space)))
                      .WithLeadingTrivia(pd.GetLeadingTrivia()),
                _ => m }).ToList();
            n = n.WithMembers(List(members));

            // 3. constructors (skip static classes / ones that already have the IntPtr one)
            if (sym.IsStatic || sym.IsAbstract && false) return n;
            var name = node.Identifier.ValueText;
            bool hasPtr = node.Members.OfType<ConstructorDeclarationSyntax>().Any(c => c.ParameterList.Parameters.Count == 1 &&
                c.ParameterList.Parameters[0].Type?.ToString() is "IntPtr" or "System.IntPtr");
            var ctorless = node.Members.OfType<ConstructorDeclarationSyntax>().FirstOrDefault(c => c.ParameterList.Parameters.Count == 0 && !c.Modifiers.Any(SyntaxKind.StaticKeyword));
            if (hasPtr) return n;
            foreach (var pc in n.Members.OfType<ConstructorDeclarationSyntax>().Where(c => c.ParameterList.Parameters.Count > 0 && c.Initializer == null &&
                         !c.Modifiers.Any(SyntaxKind.StaticKeyword)).ToList()) {
                var cur = n.Members.OfType<ConstructorDeclarationSyntax>().First(c => c.ParameterList.ToString() == pc.ParameterList.ToString() && c.Initializer == null);
                var body = cur.Body?.Statements.ToFullString() ?? $"{cur.ExpressionBody!.Expression};";
                var repl = ParseMemberDeclaration($"{cur.Modifiers.ToFullString()}{name}{cur.ParameterList} : base(Il2CppInterop.Runtime.Injection.ClassInjector.DerivedConstructorPointer<{self0(node)}>()) {{ Il2CppInterop.Runtime.Injection.ClassInjector.DerivedConstructorBody(this); global::CoopIl2Cpp.BaseConstructor(this); {body} }}\n")!;
                n = n.ReplaceNode(cur, repl.WithTriviaFrom(cur));
            }
            var self = node.TypeParameterList == null ? name : name + node.TypeParameterList.ToString();
            var add = new List<MemberDeclarationSyntax> {
                ParseMemberDeclaration($"public {name}(System.IntPtr ptr) : base(ptr) {{ }}\n")!,
            };
            if (ctorless != null) {
                // keep its body, chained to the injector
                var c = n.Members.OfType<ConstructorDeclarationSyntax>().First(c => c.ParameterList.Parameters.Count == 0 && !c.Modifiers.Any(SyntaxKind.StaticKeyword));
                var body = c.Body?.Statements.ToFullString() ?? $"{c.ExpressionBody!.Expression};";
                var repl = ParseMemberDeclaration($"public {name}() : base(Il2CppInterop.Runtime.Injection.ClassInjector.DerivedConstructorPointer<{self}>()) {{ Il2CppInterop.Runtime.Injection.ClassInjector.DerivedConstructorBody(this); global::CoopIl2Cpp.BaseConstructor(this); {body} }}\n")!;
                n = n.ReplaceNode(c, repl.WithTriviaFrom(c));
            } else if (!sym.IsAbstract) {
                add.Add(ParseMemberDeclaration($"public {name}() : base(Il2CppInterop.Runtime.Injection.ClassInjector.DerivedConstructorPointer<{self}>()) {{ Il2CppInterop.Runtime.Injection.ClassInjector.DerivedConstructorBody(this); global::CoopIl2Cpp.BaseConstructor(this); }}\n")!);
            } else {
                add.Add(ParseMemberDeclaration($"protected {name}() : base(Il2CppInterop.Runtime.Injection.ClassInjector.DerivedConstructorPointer<{self}>()) {{ Il2CppInterop.Runtime.Injection.ClassInjector.DerivedConstructorBody(this); global::CoopIl2Cpp.BaseConstructor(this); }}\n")!);
            }
            return n.WithMembers(n.Members.InsertRange(0, add.Select(a => a.WithLeadingTrivia(ElasticCarriageReturnLineFeed))));
        }
    }

    // runs after the edits (they match on member lines)
    public sealed class Hider(SemanticModel model) : CSharpSyntaxRewriter {
        public override SyntaxNode VisitClassDeclaration(ClassDeclarationSyntax node) {
            var sym = model.GetDeclaredSymbol(node);
            var n = (ClassDeclarationSyntax)base.VisitClassDeclaration(node);
            return sym != null && IsIl2Cpp(sym) && !sym.IsStatic ? Hide(n, sym, model) : n;
        }
    }

    // Unity calls these by name on an injected MonoBehaviour
    static readonly HashSet<string> Messages = new() {
        "Awake", "Start", "Update", "LateUpdate", "FixedUpdate", "OnEnable", "OnDisable", "OnDestroy", "OnGUI", "Reset", "OnValidate",
        "OnCollisionEnter", "OnCollisionStay", "OnCollisionExit", "OnTriggerEnter", "OnTriggerStay", "OnTriggerExit",
        "OnApplicationQuit", "OnApplicationPause", "OnApplicationFocus", "OnRenderObject", "OnWillRenderObject", "OnPreRender",
        "OnPostRender", "OnPreCull", "OnBecameVisible", "OnBecameInvisible", "OnDrawGizmos", "OnDrawGizmosSelected",
        "OnAnimatorMove", "OnAnimatorIK", "OnTransformParentChanged", "OnTransformChildrenChanged", "OnJointBreak",
        "OnParticleCollision", "OnControllerColliderHit", "OnRectTransformDimensionsChange", "OnCanvasGroupChanged" };
    static readonly AttributeListSyntax HideAttr = AttributeList(SingletonSeparatedList(Attribute(ParseName("global::Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp"))));
    public static int Hidden;

    // Every method / property IL2CPP doesn't need to see is hidden from the injector: it would otherwise build a native
    // invoker for each (and fails on some, e.g. ref struct parameters). Kept: Unity messages, overrides of the game's
    // virtuals, and members of game interfaces the class implements.
    static ClassDeclarationSyntax Hide(ClassDeclarationSyntax n, INamedTypeSymbol sym, SemanticModel model) {
        var iface = new HashSet<string>();
        foreach (var t in sym.Interfaces.Concat(Bases(sym, model))) foreach (var m in t.GetMembers()) iface.Add(m.Name);
        // and the game interfaces already moved off the base list (to CoopInterfaces): IL2CPP calls those members
        var meta = Meta(sym);
        foreach (var (type, moved) in Interfaces)
            if (type == meta)
                foreach (var name in moved)
                    if (model.Compilation.GetTypeByMetadataName(name) is { } t) foreach (var m in t.GetMembers()) iface.Add(m.Name);
                    else Console.WriteLine($"    hider: interface {name} of {meta} not found");
        bool keep(SyntaxTokenList mods, string name, SyntaxList<AttributeListSyntax> attrs) =>
            mods.Any(SyntaxKind.OverrideKeyword) || Messages.Contains(name) || iface.Contains(name) ||
            attrs.SelectMany(a => a.Attributes).Any(a => a.Name.ToString().Contains("HideFromIl2Cpp"));
        var members = n.Members.Select(m => {
            switch (m) {
                case MethodDeclarationSyntax md when md.ExplicitInterfaceSpecifier == null && !keep(md.Modifiers, md.Identifier.ValueText, md.AttributeLists):
                    Hidden++; return md.WithoutLeadingTrivia().WithAttributeLists(md.AttributeLists.Insert(0, HideAttr.WithTrailingTrivia(Space))).WithLeadingTrivia(md.GetLeadingTrivia());
                case PropertyDeclarationSyntax pd when pd.ExplicitInterfaceSpecifier == null && !keep(pd.Modifiers, pd.Identifier.ValueText, pd.AttributeLists):
                    Hidden++; return pd.WithoutLeadingTrivia().WithAttributeLists(pd.AttributeLists.Insert(0, HideAttr.WithTrailingTrivia(Space))).WithLeadingTrivia(pd.GetLeadingTrivia());
                default: return m;
            }
        }).ToList();
        return n.WithMembers(List(members));
    }
    // game interfaces named in the base lists (the wrappers make them classes, so Roslyn doesn't list them as interfaces)
    static IEnumerable<ITypeSymbol> Bases(INamedTypeSymbol sym, SemanticModel model) {
        foreach (var r in sym.DeclaringSyntaxReferences)
            if (r.GetSyntax() is ClassDeclarationSyntax { BaseList: { } bl })
                foreach (var bt in bl.Types) {
                    var model2 = model.Compilation.ContainsSyntaxTree(r.SyntaxTree) ? model.Compilation.GetSemanticModel(r.SyntaxTree) : null;
                    if (model2?.GetTypeInfo(bt.Type).Type is { } t && IsInterface(t)) yield return t;
                }
    }

    // the runtime name (Outer+Inner), so private nested classes can be named
    static string Meta(INamedTypeSymbol s) => s.ContainingType != null ? Meta(s.ContainingType) + "+" + s.MetadataName :
        (s.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() + "." : "") + s.MetadataName;
    static string self0(ClassDeclarationSyntax node) => node.TypeParameterList == null ? node.Identifier.ValueText : node.Identifier.ValueText + node.TypeParameterList;

    public static string GeneratedFile() {
        var sb = new System.Text.StringBuilder("// Written by the converter (Passes/Injected.cs): game interfaces per injected class.\n" +
            "using System;\nusing System.Collections.Generic;\n\npublic static partial class CoopInterfaces\n{\n" +
            "    static partial void Fill(Dictionary<Type, Type[]> map)\n    {\n");
        foreach (var (t, i) in Interfaces.OrderBy(x => x.type, StringComparer.Ordinal))
            sb.Append($"        map[typeof(CoopInterfaces).Assembly.GetType(\"{t}\", true)] = new Type[] {{ {string.Join(", ", i.Select(x => $"typeof(global::{x})"))} }};\n");
        return sb.Append("    }\n}\n").ToString();
    }
}
