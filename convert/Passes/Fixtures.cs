// Pass 0 (syntax): RETUBED-Coop's test fixtures (*Trial*.cs). They run only when a PC test rig sets TRIAL_* and
// similar environment variables, which never happens on the Quest. Signatures stay so the rest of the mod compiles;
// bodies become empty (void), `yield break` (iterators) or `return default` (anything else), and field
// initializers become `default`. The patches some fixtures make are made inside those bodies, so none happen.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

static class Fixtures {
    public static bool Is(string path) => Path.GetFileName(path).Contains("Trial", StringComparison.Ordinal);

    public sealed class Rewriter : CSharpSyntaxRewriter {
        static BlockSyntax Body(TypeSyntax ret, ParameterListSyntax ps, bool isAsync) {
            var outs = ps?.Parameters.Where(p => p.Modifiers.Any(SyntaxKind.OutKeyword))
                .Select(p => $"{p.Identifier.ValueText} = default;") ?? Enumerable.Empty<string>();
            var r = ret?.ToString() ?? "void";
            string tail;
            bool iter = r.StartsWith("IEnumerator") || r.StartsWith("IEnumerable") || r.StartsWith("System.Collections.IEnumerator") || r.StartsWith("System.Collections.Generic.IEnumerable");
            if (r == "void") tail = isAsync ? "await System.Threading.Tasks.Task.CompletedTask;" : "";
            else if (iter) tail = "yield break;";
            else if (isAsync && (r == "Task" || r == "Awaitable" || r.EndsWith(".Task"))) tail = "await System.Threading.Tasks.Task.CompletedTask;";
            else if (isAsync) tail = "await System.Threading.Tasks.Task.CompletedTask; return default;";
            else tail = "return default;";
            return (BlockSyntax)ParseStatement("{ " + string.Join(" ", outs) + " " + tail + " }");
        }
        public override SyntaxNode VisitMethodDeclaration(MethodDeclarationSyntax n) {
            if (n.Body == null && n.ExpressionBody == null) return n;
            var b = Body(n.ReturnType, n.ParameterList, n.Modifiers.Any(SyntaxKind.AsyncKeyword));
            return n.WithBody(b.WithTriviaFrom((SyntaxNode)n.Body ?? n.ExpressionBody)).WithExpressionBody(null).WithSemicolonToken(default);
        }
        public override SyntaxNode VisitConstructorDeclaration(ConstructorDeclarationSyntax n) =>
            n.WithBody(Block()).WithExpressionBody(null).WithSemicolonToken(default).WithInitializer(n.Initializer);
        public override SyntaxNode VisitLocalFunctionStatement(LocalFunctionStatementSyntax n) => n;
        public override SyntaxNode VisitAccessorDeclaration(AccessorDeclarationSyntax n) {
            if (n.Body == null && n.ExpressionBody == null) return n;
            var prop = n.Parent?.Parent as BasePropertyDeclarationSyntax;
            var b = n.IsKind(SyntaxKind.GetAccessorDeclaration) ? Body(prop?.Type, null, false) : Block();
            return n.WithBody(b).WithExpressionBody(null).WithSemicolonToken(default);
        }
        public override SyntaxNode VisitPropertyDeclaration(PropertyDeclarationSyntax n) {
            n = (PropertyDeclarationSyntax)base.VisitPropertyDeclaration(n);
            if (n.ExpressionBody != null)
                return n.WithExpressionBody(ArrowExpressionClause(ParseExpression("default"))).WithInitializer(null);
            return n.Initializer != null ? n.WithInitializer(EqualsValueClause(ParseExpression("default"))) : n;
        }
        public override SyntaxNode VisitVariableDeclarator(VariableDeclaratorSyntax n) {
            if (n.Parent?.Parent is FieldDeclarationSyntax f && !f.Modifiers.Any(SyntaxKind.ConstKeyword) && n.Initializer != null)
                return n.WithInitializer(EqualsValueClause(ParseExpression("default")));
            return n;
        }
    }
}
