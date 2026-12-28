// Pass (semantic): Unity's vector math in plain C#. The wrappers send every Vector3 operator, Mathf call, Quaternion
// product and Matrix4x4 method into the game through il2cpp_runtime_invoke, a few microseconds each: code that walks a
// mesh (the name tag fits itself to the head) froze the game for seconds. Where compat/CoopMath has a method named
// <Type>_<member> with the same parameter types (an instance's own value first), the call goes there instead:
//   a - b, -a, a == b, a += b        ->  CoopMath.Vector3_op_Subtraction(a, b) ...
//   Mathf.Clamp(x, 0, 1)             ->  CoopMath.Mathf_Clamp(x, 0, 1)
//   v.magnitude, Vector3.zero        ->  CoopMath.Vector3_get_magnitude(v), CoopMath.Vector3_get_zero()
//   m.MultiplyPoint3x4(p)            ->  CoopMath.Matrix4x4_MultiplyPoint3x4(m, p)
//   new Vector3(x, y, z)             ->  CoopMath.Vector3_ctor(x, y, z)
//   (Vector3)v4                      ->  CoopMath.Vector4_op_Implicit_Vector3(v4)
// Anything CoopMath lacks still goes to the game.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

static class UnityMath {
    public static readonly Dictionary<string, int> Counts = new();
    public static int Total;
    static readonly HashSet<string> Types = ["UnityEngine.Mathf", "UnityEngine.Vector2", "UnityEngine.Vector3", "UnityEngine.Vector4",
        "UnityEngine.Quaternion", "UnityEngine.Matrix4x4"];

    public sealed class Rewriter(SemanticModel model) : CSharpSyntaxRewriter {
        readonly INamedTypeSymbol math = model.Compilation.GetTypeByMetadataName("CoopMath");

        static bool Ours(ISymbol s) => s?.ContainingType != null && Types.Contains(s.ContainingType.ToDisplayString());

        // The CoopMath method for this member and these parameter types, or null.
        string Target(string name, ITypeSymbol returns, params ITypeSymbol[] parameters) {
            if (math == null) return null;
            foreach (var m in math.GetMembers(name).OfType<IMethodSymbol>())
                if (m.DeclaredAccessibility == Accessibility.Public && m.Parameters.Length == parameters.Length &&
                    SymbolEqualityComparer.Default.Equals(m.ReturnType, returns) &&
                    m.Parameters.Select(p => p.Type).SequenceEqual(parameters, SymbolEqualityComparer.Default)) {
                    Counts[name] = Counts.TryGetValue(name, out int c) ? c + 1 : 1;
                    Total++;
                    return "global::CoopMath." + name;
                }
            return null;
        }
        static string Short(ISymbol s) => s.ContainingType.Name;
        // v != null on a Vector3? is the lifted operator: leave it
        bool Lifted(params ExpressionSyntax[] operands) => operands.Any(e => e.IsKind(SyntaxKind.NullLiteralExpression) ||
            model.GetTypeInfo(e).Type is not { } t || t.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T);
        static ExpressionSyntax Call(string target, params ExpressionSyntax[] args) =>
            InvocationExpression(ParseExpression(target), ArgumentList(SeparatedList(args.Select(a => Argument(a.WithoutTrivia())))));

        // operators
        public override SyntaxNode VisitBinaryExpression(BinaryExpressionSyntax node) {
            var n = (BinaryExpressionSyntax)base.VisitBinaryExpression(node);
            if (model.GetSymbolInfo(node).Symbol is not IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator } op || !Ours(op) || Lifted(node.Left, node.Right)) return n;
            var t = Target($"{Short(op)}_{op.Name}", op.ReturnType, op.Parameters[0].Type, op.Parameters[1].Type);
            return t == null ? n : Call(t, n.Left, n.Right).WithTriviaFrom(n);
        }
        public override SyntaxNode VisitPrefixUnaryExpression(PrefixUnaryExpressionSyntax node) {
            var n = (PrefixUnaryExpressionSyntax)base.VisitPrefixUnaryExpression(node);
            if (model.GetSymbolInfo(node).Symbol is not IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator } op || !Ours(op) || Lifted(node.Operand)) return n;
            var t = Target($"{Short(op)}_{op.Name}", op.ReturnType, op.Parameters[0].Type);
            return t == null ? n : Call(t, n.Operand).WithTriviaFrom(n);
        }
        // a += b where reading a twice is harmless
        static bool Plain(ExpressionSyntax e) => e switch {
            IdentifierNameSyntax or ThisExpressionSyntax => true,
            MemberAccessExpressionSyntax ma => Plain(ma.Expression),
            ElementAccessExpressionSyntax ea => Plain(ea.Expression) && ea.ArgumentList.Arguments.All(a => a.Expression is IdentifierNameSyntax or LiteralExpressionSyntax),
            _ => false };
        public override SyntaxNode VisitAssignmentExpression(AssignmentExpressionSyntax node) {
            var n = (AssignmentExpressionSyntax)base.VisitAssignmentExpression(node);
            if (node.IsKind(SyntaxKind.SimpleAssignmentExpression) || !Plain(node.Left)) return n;
            if (model.GetSymbolInfo(node).Symbol is not IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator } op || !Ours(op) || Lifted(node.Left, node.Right)) return n;
            var t = Target($"{Short(op)}_{op.Name}", op.ReturnType, op.Parameters[0].Type, op.Parameters[1].Type);
            if (t == null) return n;
            return AssignmentExpression(SyntaxKind.SimpleAssignmentExpression, n.Left, Call(t, n.Left, n.Right)).WithTriviaFrom(n);
        }
        // (Vector3)v4
        public override SyntaxNode VisitCastExpression(CastExpressionSyntax node) {
            var n = (CastExpressionSyntax)base.VisitCastExpression(node);
            if (model.GetSymbolInfo(node).Symbol is not IMethodSymbol { MethodKind: MethodKind.Conversion } op || !Ours(op) || Lifted(node.Expression)) return n;
            var t = Target($"{Short(op)}_{op.Name}_{op.ReturnType.Name}", op.ReturnType, op.Parameters[0].Type);
            return t == null ? n : Call(t, n.Expression).WithTriviaFrom(n);
        }

        // Mathf.Clamp(...), Vector3.Dot(...), m.MultiplyPoint3x4(p)
        public override SyntaxNode VisitInvocationExpression(InvocationExpressionSyntax node) {
            var n = (InvocationExpressionSyntax)base.VisitInvocationExpression(node);
            if (model.GetSymbolInfo(node).Symbol is not IMethodSymbol m || !Ours(m) || m.MethodKind != MethodKind.Ordinary) return n;
            var args = node.ArgumentList.Arguments;
            if (args.Count != m.Parameters.Length || args.Any(a => a.NameColon != null || !a.RefKindKeyword.IsKind(SyntaxKind.None)) ||
                m.Parameters.Any(p => p.RefKind != RefKind.None || p.IsParams)) return n;
            var types = m.Parameters.Select(p => p.Type).ToList();
            var values = n.ArgumentList.Arguments.Select(a => a.Expression).ToList();
            if (!m.IsStatic) {
                if (n.Expression is not MemberAccessExpressionSyntax ma) return n;
                types.Insert(0, m.ContainingType);
                values.Insert(0, ma.Expression);
            }
            var t = Target($"{Short(m)}_{m.Name}", m.ReturnType, types.ToArray());
            return t == null ? n : Call(t, values.ToArray()).WithTriviaFrom(n);
        }

        // v.magnitude, Vector3.zero: reads only
        static bool Written(SyntaxNode node) => node.Parent switch {
            AssignmentExpressionSyntax a => a.Left == node,
            PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax => true,
            ArgumentSyntax arg => !arg.RefKindKeyword.IsKind(SyntaxKind.None),
            _ => false };
        SyntaxNode Property(ExpressionSyntax node, ExpressionSyntax n, ExpressionSyntax owner) {
            if (Written(node) || model.GetSymbolInfo(node).Symbol is not IPropertySymbol { GetMethod: not null, Parameters.Length: 0 } p || !Ours(p)) return n;
            if (p.IsStatic) {
                var t = Target($"{Short(p)}_get_{p.Name}", p.Type);
                return t == null ? n : Call(t).WithTriviaFrom(n);
            }
            if (owner == null) return n;
            var ti = Target($"{Short(p)}_get_{p.Name}", p.Type, p.ContainingType);
            return ti == null ? n : Call(ti, owner).WithTriviaFrom(n);
        }
        public override SyntaxNode VisitMemberAccessExpression(MemberAccessExpressionSyntax node) {
            var n = (MemberAccessExpressionSyntax)base.VisitMemberAccessExpression(node);
            // the method group of an invocation is handled there
            if (node.Parent is InvocationExpressionSyntax inv && inv.Expression == node) return n;
            return Property(node, n, n.Expression);
        }

        // (a, v.magnitude) names its item "magnitude": the call that replaces it has to say so
        public override SyntaxNode VisitArgument(ArgumentSyntax node) {
            var n = (ArgumentSyntax)base.VisitArgument(node);
            if (node.Parent is TupleExpressionSyntax && node.NameColon == null && node.Expression is MemberAccessExpressionSyntax ma &&
                n.Expression is InvocationExpressionSyntax && node.Expression is not InvocationExpressionSyntax)
                return n.WithNameColon(NameColon(IdentifierName(ma.Name.Identifier.Text)));
            return n;
        }
        public override SyntaxNode VisitAnonymousObjectMemberDeclarator(AnonymousObjectMemberDeclaratorSyntax node) {
            var n = (AnonymousObjectMemberDeclaratorSyntax)base.VisitAnonymousObjectMemberDeclarator(node);
            if (node.NameEquals == null && node.Expression is MemberAccessExpressionSyntax ma && n.Expression is InvocationExpressionSyntax)
                return n.WithNameEquals(NameEquals(IdentifierName(ma.Name.Identifier.Text)));
            return n;
        }

        // new Vector3(x, y, z)
        public override SyntaxNode VisitObjectCreationExpression(ObjectCreationExpressionSyntax node) {
            var n = (ObjectCreationExpressionSyntax)base.VisitObjectCreationExpression(node);
            return Creation(node, n, n.ArgumentList, n.Initializer);
        }
        public override SyntaxNode VisitImplicitObjectCreationExpression(ImplicitObjectCreationExpressionSyntax node) {
            var n = (ImplicitObjectCreationExpressionSyntax)base.VisitImplicitObjectCreationExpression(node);
            return Creation(node, n, n.ArgumentList, n.Initializer);
        }
        SyntaxNode Creation(ExpressionSyntax node, ExpressionSyntax n, ArgumentListSyntax list, InitializerExpressionSyntax init) {
            if (init != null || list == null || list.Arguments.Count == 0) return n;
            if (model.GetSymbolInfo(node).Symbol is not IMethodSymbol { MethodKind: MethodKind.Constructor } c || !Ours(c)) return n;
            if (list.Arguments.Count != c.Parameters.Length || list.Arguments.Any(a => a.NameColon != null)) return n;
            var t = Target($"{Short(c)}_ctor", c.ContainingType, c.Parameters.Select(p => p.Type).ToArray());
            return t == null ? n : Call(t, list.Arguments.Select(a => a.Expression).ToArray()).WithTriviaFrom(n);
        }
    }
}
