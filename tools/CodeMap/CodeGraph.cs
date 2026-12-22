using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal record SourceFile(string Path, string Project, int Lines)
{
    public HashSet<string> Tests { get; } = [];
}

internal record Method(int File, string Name, int Line, int Branches, string Access, bool Reviewable)
{
    public bool Referenced { get; set; }
    public HashSet<string> Tests { get; } = [];
}

internal sealed class CodeGraph
{
    public List<SourceFile> Files { get; } = [];
    public List<Method> Methods { get; } = [];
    public HashSet<(int From, int To)> FileEdges { get; } = [];
    public HashSet<(int From, int To)> MethodEdges { get; } = [];
    readonly Dictionary<string, int> _files = new();
    readonly Dictionary<(string Path, int Offset), int> _methods = new();

    public void Analyze(CSharpCompilation project)
    {
        var sources = project.SyntaxTrees.Where(t => t.FilePath.StartsWith("scripts/") ||
            t.FilePath.StartsWith("tests/") && !t.FilePath.Contains("/obj/")).OrderBy(t => t.FilePath, StringComparer.Ordinal);
        foreach (var tree in sources.Where(t => t.FilePath.StartsWith("scripts/")))
            Register(project.GetSemanticModel(tree));
        foreach (var tree in sources)
            Link(project.GetSemanticModel(tree));
    }

    void Register(SemanticModel model)
    {
        var tree = model.SyntaxTree;
        int file = Files.Count;
        _files.Add(tree.FilePath, file);
        Files.Add(new SourceFile(tree.FilePath, model.Compilation.AssemblyName!, File.ReadLines(tree.FilePath).Count()));
        foreach (var node in tree.GetRoot().DescendantNodes().OfType<BaseMethodDeclarationSyntax>())
        {
            if (node.Body == null && node.ExpressionBody == null) continue;
            var method = model.GetDeclaredSymbol(node)!;
            _methods.Add((tree.FilePath, method.Locations[0].SourceSpan.Start), Methods.Count);
            var signature = method.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat);
            Methods.Add(new Method(file, signature, node.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                Branches(node), method.DeclaredAccessibility.ToString(), CanReview(method)));
        }
    }

    static bool CanReview(IMethodSymbol method)
    {
        if (method.MethodKind != MethodKind.Ordinary || method.IsOverride || method.IsVirtual ||
            method.IsAbstract || method.Name is "GetEnumerator" or "Deconstruct" ||
            method.GetAttributes().Length != 0) return false;
        var type = method.ContainingType;
        return !type.AllInterfaces.SelectMany(i => i.GetMembers(method.Name))
            .Any(m => SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(m), method));
    }

    void Link(SemanticModel model)
    {
        var path = model.SyntaxTree.FilePath;
        bool production = _files.TryGetValue(path, out int file);
        foreach (var node in model.SyntaxTree.GetRoot().DescendantNodes())
        {
            if (node is not (SimpleNameSyntax or BaseObjectCreationExpressionSyntax or
                ConstructorInitializerSyntax or ElementAccessExpressionSyntax)) continue;
            var symbol = model.GetSymbolInfo(node).Symbol;
            if (symbol is null or ILocalSymbol or IParameterSymbol or INamespaceSymbol or ITypeParameterSymbol) continue;
            if (symbol is IMethodSymbol { ReducedFrom: { } original }) symbol = original;
            var location = symbol.OriginalDefinition.Locations.FirstOrDefault(l => l.IsInSource);
            if (location?.SourceTree is not { } tree || !_files.TryGetValue(tree.FilePath, out int target)) continue;
            if (!production) Files[target].Tests.Add(path);
            else if (file != target) FileEdges.Add((file, target));

            if (!_methods.TryGetValue((tree.FilePath, location.SourceSpan.Start), out int callee)) continue;
            if (!production)
            {
                Methods[callee].Tests.Add(path);
                continue;
            }
            // 属性、字段初始值也能引用方法，但没有可记录的外层方法。
            Methods[callee].Referenced = true;
            if (node.FirstAncestorOrSelf<BaseMethodDeclarationSyntax>() is { } caller &&
                model.GetDeclaredSymbol(caller) is { } owner &&
                _methods.TryGetValue((path, owner.Locations[0].SourceSpan.Start), out int from))
                MethodEdges.Add((from, callee));
        }
    }

    static int Branches(SyntaxNode method) => 1 + method.DescendantNodes().Count(node =>
        node is IfStatementSyntax or ConditionalExpressionSyntax or WhileStatementSyntax or DoStatementSyntax or
            ForStatementSyntax or CommonForEachStatementSyntax or CatchClauseSyntax or CaseSwitchLabelSyntax or
            CasePatternSwitchLabelSyntax or SwitchExpressionArmSyntax or WhenClauseSyntax ||
        node.Kind() is SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression or
            SyntaxKind.CoalesceExpression or SyntaxKind.CoalesceAssignmentExpression);
}
