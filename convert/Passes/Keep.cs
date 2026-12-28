// Pass (semantic): assets the mod makes stay until the mod destroys them. On the PC (Mono) the game's
// UnloadUnusedAssets, run on every scene change, sees the mod's fields as references; under IL2CPP it can't see the
// mod's .NET objects, so a texture or material held only by the mod was unloaded when a level loaded (a player's own
// shirt went blank after joining). Every new texture, material, mesh, sprite, sound or ScriptableObject the mod makes
// is marked DontUnloadUnusedAsset, the way a Mono static field kept it:
//   new Material(m) { name = "x" }      ->  global::CoopIl2Cpp.Keep(new Material(m) { name = "x" })
//   Sprite.Create(...), Object.Instantiate(material), ScriptableObject.CreateInstance<T>()  likewise
// Upstream destroys what it is done with (Object.Destroy), so nothing more is kept than before.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

static class Keep {
    public static int Total;
    static readonly string[] Assets = ["UnityEngine.Texture", "UnityEngine.Material", "UnityEngine.Mesh", "UnityEngine.Sprite",
        "UnityEngine.AudioClip", "UnityEngine.ScriptableObject"];

    static bool IsAsset(ITypeSymbol t) {
        for (var b = t as INamedTypeSymbol; b != null; b = b.BaseType)
            if (Assets.Contains(b.ToDisplayString())) return true;
        return false;
    }

    public sealed class Rewriter(SemanticModel model) : CSharpSyntaxRewriter {
        ExpressionSyntax Wrap(ExpressionSyntax original, ExpressionSyntax rewritten) {
            if (original.Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax inv } &&
                inv.Expression.ToString().EndsWith("CoopIl2Cpp.Keep")) return rewritten;
            if (model.GetTypeInfo(original).Type is not { } t || !IsAsset(t)) return rewritten;
            Total++;
            return InvocationExpression(ParseExpression("global::CoopIl2Cpp.Keep"),
                ArgumentList(SingletonSeparatedList(Argument(rewritten.WithoutTrivia())))).WithTriviaFrom(rewritten);
        }
        public override SyntaxNode VisitObjectCreationExpression(ObjectCreationExpressionSyntax node) =>
            Wrap(node, (ExpressionSyntax)base.VisitObjectCreationExpression(node));
        public override SyntaxNode VisitImplicitObjectCreationExpression(ImplicitObjectCreationExpressionSyntax node) =>
            Wrap(node, (ExpressionSyntax)base.VisitImplicitObjectCreationExpression(node));
        public override SyntaxNode VisitInvocationExpression(InvocationExpressionSyntax node) {
            var n = (ExpressionSyntax)base.VisitInvocationExpression(node);
            if (model.GetSymbolInfo(node).Symbol is not IMethodSymbol m) return n;
            string owner = m.ContainingType?.ToDisplayString();
            bool makes = (owner == "UnityEngine.Object" && m.Name == "Instantiate") ||
                (owner == "UnityEngine.Sprite" && m.Name == "Create") || (owner == "UnityEngine.AudioClip" && m.Name == "Create") ||
                (owner == "UnityEngine.ScriptableObject" && m.Name == "CreateInstance");
            return makes ? Wrap(node, n) : n;
        }
    }
}
