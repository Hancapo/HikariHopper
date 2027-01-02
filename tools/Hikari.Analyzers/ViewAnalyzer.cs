using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Hikari.Analyzers;

/// <summary>
/// Says where a view, in C# or XAML, leaves the UI library: a control of Avalonia's that the library has its own for, or a
/// colour, a font, a corner or a button's height written in place of the theme's. What comes from data isn't a literal, and
/// what is drawn for a reason of its own says it where it's excepted.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ViewAnalyzer : DiagnosticAnalyzer
{
    private static readonly Regex Ours = new(@"\bHK\d{3}\b"), Reasoned = new(@"//\s*\w+\s+\w+");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => Rules.All;

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxTreeAction(CheckReasons);
        context.RegisterCompilationStartAction(start =>
        {
            // Without the library there's nothing to use instead.
            if (start.Compilation.GetTypeByMetadataName("Hikari.Theme") is not { } theme)
                return;
            var tokens = new ThemeTokens(theme);
            start.RegisterOperationAction(operation => CheckCreation(operation, tokens, theme), OperationKind.ObjectCreation);
            start.RegisterOperationAction(operation => CheckCall(operation, tokens, theme), OperationKind.Invocation);
            start.RegisterOperationAction(CheckNamedColour, OperationKind.PropertyReference);
            start.RegisterOperationAction(operation => CheckAssignment(operation, tokens, theme), OperationKind.SimpleAssignment, OperationKind.DeconstructionAssignment);
            start.RegisterSymbolAction(CheckBase, SymbolKind.NamedType);
            start.RegisterAdditionalFileAction(file =>
            {
                if (file.AdditionalFile.Path.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase) && file.AdditionalFile.GetText(file.CancellationToken) is { } text)
                    Xaml.Check(file.AdditionalFile.Path, text, tokens, file.ReportDiagnostic);
            });
        });
    }

    private static void CheckReasons(SyntaxTreeAnalysisContext context)
    {
        foreach (SyntaxTrivia trivia in context.Tree.GetRoot(context.CancellationToken).DescendantTrivia(descendIntoTrivia: false))
            if (trivia.IsKind(SyntaxKind.PragmaWarningDirectiveTrivia) && trivia.GetStructure() is PragmaWarningDirectiveTriviaSyntax pragma
                && pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword) && Ours.IsMatch(pragma.ErrorCodes.ToString()) && !Reasoned.IsMatch(pragma.ToFullString()))
                context.ReportDiagnostic(Diagnostic.Create(Rules.Reason, pragma.GetLocation(), "An exception to the UI's rules says why, in a comment on its line: #pragma warning disable HK002 // why"));
    }

    private static void CheckCreation(OperationAnalysisContext context, ThemeTokens tokens, INamedTypeSymbol theme)
    {
        var made = (IObjectCreationOperation)context.Operation;
        if (made.Type is not { } type)
            return;
        if (IsReplaced(type))
            Report(context, Rules.Control, Rules.NotControl(type.Name));
        else if (Is(type, "Avalonia.Media", "FontFamily"))
            Report(context, Rules.Font, Rules.NotFont(made.Syntax.ToString()));
        else if (Is(type, "Avalonia.Media", "Color") && made.Arguments.Length > 0 && made.Arguments.All(argument => argument.Value.ConstantValue.HasValue))
            Report(context, Rules.Colour, Rules.NotColour(made.Syntax.ToString()));
        else if (Is(type, "Avalonia", "CornerRadius"))
            foreach (IArgumentOperation argument in made.Arguments)
                if (Literal(argument.Value, theme) is { } radius && radius != 0)
                {
                    Report(context, Rules.Corner, Rules.NotCorner(radius, tokens.Corners));
                    return;
                }
    }

    // A colour made of constants, as one made of data isn't a literal; and a size given to what writes text.
    private static void CheckCall(OperationAnalysisContext context, ThemeTokens tokens, INamedTypeSymbol theme)
    {
        var call = (IInvocationOperation)context.Operation;
        IMethodSymbol method = call.TargetMethod;
        if (method.IsStatic && method.ContainingNamespace?.ToDisplayString() is "Avalonia.Media" or "Avalonia.Media.Immutable"
            && (method.ContainingType.Name is "Color" or "Brush" or "SolidColorBrush" && method.Name == "Parse" || method.ContainingType.Name == "Color" && method.Name.StartsWith("From", StringComparison.Ordinal))
            && call.Arguments.Length > 0 && call.Arguments.All(argument => argument.Value.ConstantValue.HasValue))
            Report(context, Rules.Colour, Rules.NotColour(call.Syntax.ToString()));
        if (method.ContainingNamespace?.ToDisplayString() == "Hikari" && method.Parameters.Any(each => Is(each.Type, "Avalonia.Media", "FontFamily")))
            foreach (IArgumentOperation argument in call.Arguments)
                if (argument is { ArgumentKind: ArgumentKind.Explicit, Parameter.Name: "size" } && Literal(argument.Value, theme) is { } size)
                    context.ReportDiagnostic(Diagnostic.Create(Rules.Font, argument.Syntax.GetLocation(), Rules.NotSize(size, tokens.FontSizes)));
    }

    private static void CheckNamedColour(OperationAnalysisContext context)
    {
        IPropertySymbol property = ((IPropertyReferenceOperation)context.Operation).Property;
        if (property is { IsStatic: true, Name: not "Transparent" } && (Is(property.ContainingType, "Avalonia.Media", "Brushes") || Is(property.ContainingType, "Avalonia.Media", "Colors")))
            Report(context, Rules.Colour, Rules.NotColour(property.ContainingType.Name + "." + property.Name));
    }

    private static void CheckAssignment(OperationAnalysisContext context, ThemeTokens tokens, INamedTypeSymbol theme)
    {
        var assigned = (IAssignmentOperation)context.Operation;
        Check(assigned.Target, assigned.Value);

        void Check(IOperation target, IOperation value)
        {
            while (value is IConversionOperation conversion)
                value = conversion.Operand;
            if (target is ITupleOperation targets && value is ITupleOperation values)
            {
                for (int i = 0; i < Math.Min(targets.Elements.Length, values.Elements.Length); i++)
                    Check(targets.Elements[i], values.Elements[i]);
                return;
            }
            if (target is not IPropertyReferenceOperation { Property: { } property } reference)
                return;
            bool size = property.Name == "FontSize" && property.ContainingNamespace.ToDisplayString().StartsWith("Avalonia", StringComparison.Ordinal);
            bool height = property.Name == "Height" && Inherits(reference.Instance?.Type, "ChromeToolButton");
            if (!size && !height || Literal(value, theme) is not { } written || height && written == 0)
                return;
            (DiagnosticDescriptor rule, string says) = size ? (Rules.Font, Rules.NotSize(written, tokens.FontSizes)) : (Rules.ButtonHeight, Rules.NotHeight(written, tokens.Heights));
            context.ReportDiagnostic(Diagnostic.Create(rule, value.Syntax.GetLocation(), says));
        }
    }

    private static void CheckBase(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.BaseType is { } under && IsReplaced(under) && type.Locations.FirstOrDefault(each => each.IsInSource) is { } place)
            context.ReportDiagnostic(Diagnostic.Create(Rules.Control, place, Rules.NotControl(under.Name)));
    }

    // A number written here, or named here, rather than in the theme.
    private static double? Literal(IOperation value, INamedTypeSymbol theme)
    {
        while (value is IConversionOperation conversion)
            value = conversion.Operand;
        if (value.ConstantValue is not { HasValue: true, Value: { } constant } || value.DescendantsAndSelf().OfType<IFieldReferenceOperation>().Any(field => OfTheme(field.Field, theme)))
            return null;
        return constant switch { double number => double.IsNaN(number) ? null : number, int number => number, float number => number, _ => null };
    }

    // The theme's own, or a name given here to one of the theme's.
    private static bool OfTheme(IFieldSymbol field, INamedTypeSymbol theme)
    {
        if (SymbolEqualityComparer.Default.Equals(field.ContainingType, theme))
            return true;
        return field.IsConst && field.DeclaringSyntaxReferences.Select(each => each.GetSyntax()).OfType<VariableDeclaratorSyntax>()
            .Any(declared => declared.Initializer?.Value.DescendantNodesAndSelf().OfType<MemberAccessExpressionSyntax>().Any(access => access.Expression.ToString() is "Hikari.Theme" or "Theme" or "T") == true);
    }

    private static bool IsReplaced(ITypeSymbol type) => Rules.Instead.ContainsKey(type.Name) && type.ContainingNamespace?.ToDisplayString() is "Avalonia.Controls" or "Avalonia.Controls.Primitives";

    private static bool Is(ITypeSymbol type, string space, string name) => type.Name == name && type.ContainingNamespace?.ToDisplayString() == space;

    private static bool Inherits(ITypeSymbol? type, string name)
    {
        for (; type is not null; type = type.BaseType)
            if (Is(type, "Hikari", name))
                return true;
        return false;
    }

    private static void Report(OperationAnalysisContext context, DiagnosticDescriptor rule, string says) =>
        context.ReportDiagnostic(Diagnostic.Create(rule, context.Operation.Syntax.GetLocation(), says));
}
