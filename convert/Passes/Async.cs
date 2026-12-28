// Pass 3 (semantic): Unity Awaitables (see compat/CoopAsync.cs).
//   async Awaitable[<T>] M(..) { body }  ->  Awaitable[<T>] M(..) { return CoopAsync.Run[<T>](async () => { body }); }
//   await <Awaitable expr>               ->  await CoopAsync.Wait(<expr>)
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

static class Async {
    static bool IsAwaitable(ITypeSymbol t) => t is INamedTypeSymbol n && n.Name == "Awaitable" &&
        n.ContainingNamespace?.ToDisplayString() == "UnityEngine";

    public sealed class Rewriter(SemanticModel model) : CSharpSyntaxRewriter {
        public override SyntaxNode VisitAwaitExpression(AwaitExpressionSyntax node) {
            var t = model.GetTypeInfo(node.Expression).Type;
            var n = (AwaitExpressionSyntax)base.VisitAwaitExpression(node);
            if (t == null || !IsAwaitable(t)) return n;
            return n.WithExpression(ParseExpression($"CoopAsync.Wait({n.Expression.WithoutTrivia().ToFullString()})")
                .WithTriviaFrom(n.Expression));
        }
        public override SyntaxNode VisitMethodDeclaration(MethodDeclarationSyntax node) {
            var isAsync = node.Modifiers.Any(SyntaxKind.AsyncKeyword);
            var ret = isAsync ? model.GetTypeInfo(node.ReturnType).Type : null;
            var n = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node);
            if (ret == null || !IsAwaitable(ret)) return n;
            var generic = ret is INamedTypeSymbol { IsGenericType: true } g ? $"<{n.ReturnType.ToString()[(n.ReturnType.ToString().IndexOf('<') + 1)..^1]}>" : "";
            string inner = n.Body != null ? n.Body.ToFullString().Trim() : $"{{ {(generic != "" ? "return " : "")}{n.ExpressionBody!.Expression.ToFullString()}; }}";
            var body = (BlockSyntax)ParseStatement($"{{ return CoopAsync.Run{generic}(async () => {inner}); }}");
            var mods = TokenList(n.Modifiers.Where(m => !m.IsKind(SyntaxKind.AsyncKeyword)));
            return n.WithModifiers(mods).WithExpressionBody(null).WithSemicolonToken(default)
                .WithBody(body.WithLeadingTrivia(ElasticCarriageReturnLineFeed).WithTrailingTrivia(n.GetTrailingTrivia()));
        }
        public override SyntaxNode VisitLocalFunctionStatement(LocalFunctionStatementSyntax node) {
            var isAsync = node.Modifiers.Any(SyntaxKind.AsyncKeyword);
            var ret = isAsync ? model.GetTypeInfo(node.ReturnType).Type : null;
            var n = (LocalFunctionStatementSyntax)base.VisitLocalFunctionStatement(node);
            if (ret == null || !IsAwaitable(ret)) return n;
            var generic = ret is INamedTypeSymbol { IsGenericType: true } ? $"<{n.ReturnType.ToString()[(n.ReturnType.ToString().IndexOf('<') + 1)..^1]}>" : "";
            string inner = n.Body != null ? n.Body.ToFullString().Trim() : $"{{ {(generic != "" ? "return " : "")}{n.ExpressionBody!.Expression.ToFullString()}; }}";
            var body = (BlockSyntax)ParseStatement($"{{ return CoopAsync.Run{generic}(async () => {inner}); }}");
            return n.WithModifiers(TokenList(n.Modifiers.Where(m => !m.IsKind(SyntaxKind.AsyncKeyword))))
                .WithExpressionBody(null).WithSemicolonToken(default).WithBody(body);
        }
    }
}
