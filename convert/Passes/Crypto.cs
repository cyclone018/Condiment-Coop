// Pass 9 (semantic): .NET crypto types -> the managed ones in compat/CoopRsa.cs. On the Quest, .NET's crypto goes to
// native libraries our Mono host can't bind (Android's crypto, OpenSSL's shim). Same algorithms, same bytes.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

static class Crypto {
    public static int Fixed;
    static readonly Dictionary<string, string> Map = new() {
        ["System.Security.Cryptography.SHA256"] = "global::CoopSha256",
        ["System.Security.Cryptography.HMACSHA256"] = "global::CoopHmacSha256",
        ["System.Security.Cryptography.RandomNumberGenerator"] = "global::CoopRandom",
        ["System.Security.Cryptography.Aes"] = "global::CoopAes",
        ["System.Security.Cryptography.ICryptoTransform"] = "global::CoopAesTransform",
        ["System.Security.Cryptography.RSACryptoServiceProvider"] = "global::CoopRsa",
    };
    static string Target(ISymbol s) => s is INamedTypeSymbol t && Map.TryGetValue(t.ToDisplayString(), out var r) ? r : null;

    public sealed class Rewriter(SemanticModel model) : CSharpSyntaxRewriter {
        SyntaxNode Swap(SyntaxNode node, SyntaxNode n) {
            if (Target(model.GetSymbolInfo(node).Symbol) is not { } to) return n;
            Fixed++;
            return (node is TypeSyntax ? ParseTypeName(to) : (SyntaxNode)ParseExpression(to)).WithTriviaFrom(n);
        }
        public override SyntaxNode VisitIdentifierName(IdentifierNameSyntax node) {
            // the right side of A.B is handled with A.B itself
            if (node.Parent is MemberAccessExpressionSyntax ma && ma.Name == node || node.Parent is QualifiedNameSyntax qn && qn.Right == node) return base.VisitIdentifierName(node);
            return Swap(node, base.VisitIdentifierName(node));
        }
        public override SyntaxNode VisitQualifiedName(QualifiedNameSyntax node) =>
            Target(model.GetSymbolInfo(node).Symbol) != null ? Swap(node, node) : base.VisitQualifiedName(node);
        public override SyntaxNode VisitMemberAccessExpression(MemberAccessExpressionSyntax node) =>
            Target(model.GetSymbolInfo(node).Symbol) != null ? Swap(node, node) : base.VisitMemberAccessExpression(node);
    }
}
